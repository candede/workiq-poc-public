using Microsoft.Extensions.Options;
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using WorkIqAgentBackend.Options;

namespace WorkIqAgentBackend.Services;

public sealed record SystemInstructionVersion(
    string VersionId,
    string Template,
    DateTimeOffset CreatedAt);

public sealed record SystemInstructionHistoryItem(
    string VersionId,
    DateTimeOffset CreatedAt,
    bool IsActive,
    string Preview);

public interface ISystemInstructionStore
{
    int HistoryLimit { get; }

    Task<SystemInstructionVersion> GetCurrentAsync(string tenantDomain, CancellationToken cancellationToken);

    Task<IReadOnlyList<SystemInstructionHistoryItem>> ListAsync(string tenantDomain, CancellationToken cancellationToken);

    Task<SystemInstructionVersion> GetAsync(string tenantDomain, string versionId, CancellationToken cancellationToken);

    Task<SystemInstructionVersion> SaveAsync(string tenantDomain, string template, CancellationToken cancellationToken);

    Task<SystemInstructionVersion> ActivateAsync(string tenantDomain, string versionId, CancellationToken cancellationToken);
}

public sealed class SystemInstructionValidationException(string message) : Exception(message);

public sealed class SystemInstructionVersionNotFoundException(string versionId)
    : Exception($"System instruction version '{versionId}' was not found.");

public static class SystemInstructionTemplate
{
    public static string Render(string template, TenantContext tenant) => template
        .Replace("{{tenantDomain}}", tenant.Domain, StringComparison.Ordinal)
        .Replace("{{tenantDisplayName}}", tenant.DisplayName, StringComparison.Ordinal);

    public static string BuildPreview(string template)
    {
        const int maxLength = 140;
        var preview = string.Join(' ', template.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return preview.Length <= maxLength ? preview : $"{preview[..(maxLength - 3)]}...";
    }
}

public sealed class FileSystemInstructionStore : ISystemInstructionStore
{
    private const string ActiveVersionFileName = "active-version.txt";
    private const string VersionTimestampFormat = "yyyyMMdd'T'HHmmss.fffffff'Z'";
    private const int VersionTimestampLength = 24;
    private readonly string _seedTemplatePath;
    private readonly string _runtimeDirectory;
    private readonly int _maxTemplateBytes;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<FileSystemInstructionStore> _logger;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _tenantLocks = new(StringComparer.Ordinal);

    private sealed record VersionFile(string VersionId, DateTimeOffset CreatedAt);

    public FileSystemInstructionStore(
        IOptions<SystemInstructionOptions> options,
        IHostEnvironment environment,
        TimeProvider timeProvider,
        ILogger<FileSystemInstructionStore> logger)
        : this(options.Value, environment.ContentRootPath, timeProvider, logger)
    {
    }

    internal FileSystemInstructionStore(
        SystemInstructionOptions options,
        string contentRootPath,
        TimeProvider timeProvider,
        ILogger<FileSystemInstructionStore> logger)
    {
        if (string.IsNullOrWhiteSpace(options.SeedTemplatePath))
        {
            throw new InvalidOperationException("SystemInstructions:SeedTemplatePath is required.");
        }

        if (string.IsNullOrWhiteSpace(options.RuntimeDirectory))
        {
            throw new InvalidOperationException("SystemInstructions:RuntimeDirectory is required.");
        }

        if (options.HistoryLimit is < 1 or > 50)
        {
            throw new InvalidOperationException("SystemInstructions:HistoryLimit must be between 1 and 50.");
        }

        if (options.MaxTemplateBytes < 1)
        {
            throw new InvalidOperationException("SystemInstructions:MaxTemplateBytes must be greater than zero.");
        }

        HistoryLimit = options.HistoryLimit;
        _maxTemplateBytes = options.MaxTemplateBytes;
        _seedTemplatePath = ResolvePath(contentRootPath, options.SeedTemplatePath);
        _runtimeDirectory = ResolvePath(contentRootPath, options.RuntimeDirectory);
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public int HistoryLimit { get; }

    public Task<SystemInstructionVersion> GetCurrentAsync(string tenantDomain, CancellationToken cancellationToken) =>
        WithTenantLockAsync(tenantDomain, async (tenantDirectory, token) =>
        {
            var activeVersionId = await EnsureInitializedAsync(tenantDomain, tenantDirectory, token);
            return await ReadVersionAsync(tenantDirectory, activeVersionId, token);
        }, cancellationToken);

    public Task<IReadOnlyList<SystemInstructionHistoryItem>> ListAsync(string tenantDomain, CancellationToken cancellationToken) =>
        WithTenantLockAsync<IReadOnlyList<SystemInstructionHistoryItem>>(tenantDomain, async (tenantDirectory, token) =>
        {
            var activeVersionId = await EnsureInitializedAsync(tenantDomain, tenantDirectory, token);
            var items = new List<SystemInstructionHistoryItem>();
            foreach (var version in EnumerateVersions(tenantDirectory))
            {
                var template = await File.ReadAllTextAsync(GetVersionPath(tenantDirectory, version.VersionId), token);
                items.Add(new SystemInstructionHistoryItem(
                    version.VersionId,
                    version.CreatedAt,
                    version.VersionId == activeVersionId,
                    SystemInstructionTemplate.BuildPreview(template)));
            }

            return items;
        }, cancellationToken);

    public Task<SystemInstructionVersion> GetAsync(string tenantDomain, string versionId, CancellationToken cancellationToken) =>
        WithTenantLockAsync(tenantDomain, async (tenantDirectory, token) =>
        {
            await EnsureInitializedAsync(tenantDomain, tenantDirectory, token);
            return await ReadVersionAsync(tenantDirectory, versionId, token);
        }, cancellationToken);

    public Task<SystemInstructionVersion> SaveAsync(string tenantDomain, string template, CancellationToken cancellationToken)
    {
        ValidateTemplate(template);
        return WithTenantLockAsync(tenantDomain, async (tenantDirectory, token) =>
        {
            await EnsureInitializedAsync(tenantDomain, tenantDirectory, token);
            var version = await CreateVersionAsync(tenantDirectory, template, token);
            await WriteActiveVersionAsync(tenantDirectory, version.VersionId, token);
            TryPruneVersions(tenantDirectory, version.VersionId, tenantDomain);
            _logger.LogInformation(
                "Saved system instruction version {VersionId} for tenant domain {TenantDomain}.",
                version.VersionId,
                tenantDomain);
            return version;
        }, cancellationToken);
    }

    public Task<SystemInstructionVersion> ActivateAsync(string tenantDomain, string versionId, CancellationToken cancellationToken) =>
        WithTenantLockAsync(tenantDomain, async (tenantDirectory, token) =>
        {
            await EnsureInitializedAsync(tenantDomain, tenantDirectory, token);
            var version = await ReadVersionAsync(tenantDirectory, versionId, token);
            await WriteActiveVersionAsync(tenantDirectory, version.VersionId, token);
            _logger.LogInformation(
                "Activated system instruction version {VersionId} for tenant domain {TenantDomain}.",
                version.VersionId,
                tenantDomain);
            return version;
        }, cancellationToken);

    private async Task<T> WithTenantLockAsync<T>(
        string tenantDomain,
        Func<string, CancellationToken, Task<T>> action,
        CancellationToken cancellationToken)
    {
        var tenantKey = CreateTenantKey(tenantDomain);
        var tenantLock = _tenantLocks.GetOrAdd(tenantKey, static _ => new SemaphoreSlim(1, 1));
        await tenantLock.WaitAsync(cancellationToken);
        try
        {
            return await action(Path.Combine(_runtimeDirectory, tenantKey), cancellationToken);
        }
        finally
        {
            tenantLock.Release();
        }
    }

    private async Task<string> EnsureInitializedAsync(
        string tenantDomain,
        string tenantDirectory,
        CancellationToken cancellationToken)
    {
        var versionsDirectory = GetVersionsDirectory(tenantDirectory);
        Directory.CreateDirectory(versionsDirectory);

        var activePath = Path.Combine(tenantDirectory, ActiveVersionFileName);
        if (File.Exists(activePath))
        {
            var activeVersionId = (await File.ReadAllTextAsync(activePath, cancellationToken)).Trim();
            if (TryParseVersionId(activeVersionId, out _) && File.Exists(GetVersionPath(tenantDirectory, activeVersionId)))
            {
                return activeVersionId;
            }
        }

        var newest = EnumerateVersions(tenantDirectory).FirstOrDefault();
        if (newest is not null)
        {
            await WriteActiveVersionAsync(tenantDirectory, newest.VersionId, cancellationToken);
            return newest.VersionId;
        }

        if (!File.Exists(_seedTemplatePath))
        {
            throw new FileNotFoundException("The system instruction seed template was not found.", _seedTemplatePath);
        }

        var seedTemplate = await File.ReadAllTextAsync(_seedTemplatePath, cancellationToken);
        ValidateTemplate(seedTemplate);
        var seedVersion = await CreateVersionAsync(tenantDirectory, seedTemplate, cancellationToken);
        await WriteActiveVersionAsync(tenantDirectory, seedVersion.VersionId, cancellationToken);
        _logger.LogInformation(
            "Initialized system instructions for tenant domain {TenantDomain} with version {VersionId}.",
            tenantDomain,
            seedVersion.VersionId);
        return seedVersion.VersionId;
    }

    private async Task<SystemInstructionVersion> CreateVersionAsync(
        string tenantDirectory,
        string template,
        CancellationToken cancellationToken)
    {
        var createdAt = _timeProvider.GetUtcNow();
        var latestCreatedAt = EnumerateVersions(tenantDirectory).FirstOrDefault()?.CreatedAt;
        if (latestCreatedAt is not null && createdAt <= latestCreatedAt)
        {
            createdAt = latestCreatedAt.Value.AddTicks(1);
        }

        var versionId = $"{createdAt.UtcDateTime.ToString(VersionTimestampFormat, CultureInfo.InvariantCulture)}-{Guid.NewGuid():N}";
        var versionPath = GetVersionPath(tenantDirectory, versionId);
        var temporaryPath = Path.Combine(GetVersionsDirectory(tenantDirectory), $".{versionId}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous))
            await using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                await writer.WriteAsync(template.AsMemory(), cancellationToken);
            }

            File.Move(temporaryPath, versionPath);
        }
        finally
        {
            File.Delete(temporaryPath);
        }

        return new SystemInstructionVersion(versionId, template, createdAt);
    }

    private async Task<SystemInstructionVersion> ReadVersionAsync(
        string tenantDirectory,
        string versionId,
        CancellationToken cancellationToken)
    {
        if (!TryParseVersionId(versionId, out var createdAt))
        {
            throw new SystemInstructionVersionNotFoundException(versionId);
        }

        var versionPath = GetVersionPath(tenantDirectory, versionId);
        if (!File.Exists(versionPath))
        {
            throw new SystemInstructionVersionNotFoundException(versionId);
        }

        var template = await File.ReadAllTextAsync(versionPath, cancellationToken);
        return new SystemInstructionVersion(versionId, template, createdAt);
    }

    private static async Task WriteActiveVersionAsync(
        string tenantDirectory,
        string versionId,
        CancellationToken cancellationToken)
    {
        var activePath = Path.Combine(tenantDirectory, ActiveVersionFileName);
        var temporaryPath = Path.Combine(tenantDirectory, $".{ActiveVersionFileName}.{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(temporaryPath, versionId, new UTF8Encoding(false), cancellationToken);
            File.Move(temporaryPath, activePath, true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    private void PruneVersions(string tenantDirectory, string activeVersionId)
    {
        var versions = EnumerateVersions(tenantDirectory);
        foreach (var version in versions.Skip(HistoryLimit).Where(item => item.VersionId != activeVersionId))
        {
            File.Delete(GetVersionPath(tenantDirectory, version.VersionId));
        }
    }

    private void TryPruneVersions(string tenantDirectory, string activeVersionId, string tenantDomain)
    {
        try
        {
            PruneVersions(tenantDirectory, activeVersionId);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(
                exception,
                "Could not prune old system instruction versions for tenant domain {TenantDomain}.",
                tenantDomain);
        }
    }

    private IReadOnlyList<VersionFile> EnumerateVersions(string tenantDirectory) =>
        Directory.EnumerateFiles(GetVersionsDirectory(tenantDirectory), "*.md", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileNameWithoutExtension)
            .Where(versionId => versionId is not null && TryParseVersionId(versionId, out _))
            .Select(versionId =>
            {
                TryParseVersionId(versionId!, out var createdAt);
                return new VersionFile(versionId!, createdAt);
            })
            .OrderByDescending(item => item.CreatedAt)
            .ThenByDescending(item => item.VersionId, StringComparer.Ordinal)
            .ToArray();

    private void ValidateTemplate(string template)
    {
        if (string.IsNullOrWhiteSpace(template))
        {
            throw new SystemInstructionValidationException("System instructions cannot be empty.");
        }

        if (Encoding.UTF8.GetByteCount(template) > _maxTemplateBytes)
        {
            throw new SystemInstructionValidationException($"System instructions cannot exceed {_maxTemplateBytes} UTF-8 bytes.");
        }
    }

    private static string CreateTenantKey(string tenantDomain)
    {
        var normalizedDomain = TenantDomain.Normalize(tenantDomain);
        if (normalizedDomain.Length == 0)
        {
            throw new SystemInstructionValidationException("A tenant domain is required.");
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedDomain))).ToLowerInvariant();
    }

    private static bool TryParseVersionId(string? versionId, out DateTimeOffset createdAt)
    {
        createdAt = default;
        if (string.IsNullOrEmpty(versionId)
            || versionId.Length != VersionTimestampLength + 1 + 32
            || versionId[VersionTimestampLength] != '-')
        {
            return false;
        }

        if (!DateTimeOffset.TryParseExact(
                versionId[..VersionTimestampLength],
                VersionTimestampFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out createdAt))
        {
            return false;
        }

        return Guid.TryParseExact(versionId[(VersionTimestampLength + 1)..], "N", out _);
    }

    private static string GetVersionsDirectory(string tenantDirectory) => Path.Combine(tenantDirectory, "versions");

    private static string GetVersionPath(string tenantDirectory, string versionId) =>
        Path.Combine(GetVersionsDirectory(tenantDirectory), $"{versionId}.md");

    private static string ResolvePath(string contentRootPath, string configuredPath) =>
        Path.GetFullPath(Path.IsPathRooted(configuredPath) ? configuredPath : Path.Combine(contentRootPath, configuredPath));
}