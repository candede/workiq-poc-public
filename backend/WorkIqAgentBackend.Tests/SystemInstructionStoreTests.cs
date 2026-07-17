using Microsoft.Extensions.Logging.Abstractions;
using WorkIqAgentBackend.Options;
using WorkIqAgentBackend.Services;

namespace WorkIqAgentBackend.Tests;

public sealed class SystemInstructionStoreTests : IDisposable
{
    private readonly string _rootDirectory = Path.Combine(Path.GetTempPath(), $"workiq-instructions-{Guid.NewGuid():N}");

    [Fact]
    public async Task GetCurrentAsync_SeedsTenantAndRendersKnownTokens()
    {
        var store = CreateStore("Hello {{tenantDisplayName}} at {{tenantDomain}}.");

        var current = await store.GetCurrentAsync("Tenant.Example", CancellationToken.None);
        var rendered = SystemInstructionTemplate.Render(current.Template, CreateTenant());

        Assert.Equal("Hello Tenant Example at tenant.example.", rendered);
        Assert.Single(await store.ListAsync("tenant.example", CancellationToken.None));
    }

    [Fact]
    public async Task SaveAndActivateAsync_PreserveImmutableHistory()
    {
        var store = CreateStore("seed");
        var seed = await store.GetCurrentAsync("tenant.example", CancellationToken.None);
        var saved = await store.SaveAsync("tenant.example", "variant", CancellationToken.None);

        var historyAfterSave = await store.ListAsync("tenant.example", CancellationToken.None);
        Assert.Equal(2, historyAfterSave.Count);
        Assert.Equal(saved.VersionId, Assert.Single(historyAfterSave, item => item.IsActive).VersionId);

        await store.ActivateAsync("tenant.example", seed.VersionId, CancellationToken.None);

        var historyAfterActivation = await store.ListAsync("tenant.example", CancellationToken.None);
        Assert.Equal(2, historyAfterActivation.Count);
        Assert.Equal(seed.VersionId, Assert.Single(historyAfterActivation, item => item.IsActive).VersionId);
        Assert.Equal("variant", (await store.GetAsync("tenant.example", saved.VersionId, CancellationToken.None)).Template);
    }

    [Fact]
    public async Task SaveAsync_CreatesNewVersionWhenTemplateIsUnchanged()
    {
        var store = CreateStore("same");
        var seed = await store.GetCurrentAsync("tenant.example", CancellationToken.None);

        var saved = await store.SaveAsync("tenant.example", "same", CancellationToken.None);

        Assert.NotEqual(seed.VersionId, saved.VersionId);
        Assert.Equal(2, (await store.ListAsync("tenant.example", CancellationToken.None)).Count);
    }

    [Fact]
    public async Task ListAsync_BuildsSingleLineBoundedPreviews()
    {
        var store = CreateStore($"First line\n\n{new string('x', 200)}");

        var item = Assert.Single(await store.ListAsync("tenant.example", CancellationToken.None));

        Assert.Equal(140, item.Preview.Length);
        Assert.StartsWith("First line ", item.Preview);
        Assert.EndsWith("...", item.Preview);
        Assert.DoesNotContain('\n', item.Preview);
    }

    [Fact]
    public async Task ConcurrentSaves_CreateUniqueMonotonicallyOrderedVersions()
    {
        var store = CreateStore("seed");
        await store.GetCurrentAsync("tenant.example", CancellationToken.None);

        var saves = await Task.WhenAll(Enumerable.Range(1, 12).Select(index =>
            store.SaveAsync("tenant.example", $"variant {index}", CancellationToken.None)));
        var history = await store.ListAsync("tenant.example", CancellationToken.None);

        Assert.Equal(12, saves.Select(item => item.VersionId).Distinct().Count());
        Assert.Equal(13, history.Count);
        Assert.True(history.Zip(history.Skip(1), (newer, older) => newer.CreatedAt > older.CreatedAt).All(result => result));
    }

    [Fact]
    public async Task SaveAsync_RetainsNewestConfiguredNumberOfVersions()
    {
        var store = CreateStore("seed", historyLimit: 3);
        await store.GetCurrentAsync("tenant.example", CancellationToken.None);

        for (var index = 1; index <= 4; index++)
        {
            await store.SaveAsync("tenant.example", $"variant {index}", CancellationToken.None);
        }

        var history = await store.ListAsync("tenant.example", CancellationToken.None);
        Assert.Equal(3, history.Count);
        Assert.Equal("variant 4", (await store.GetCurrentAsync("tenant.example", CancellationToken.None)).Template);
        var retainedTemplates = await Task.WhenAll(history.Select(item =>
            store.GetAsync("tenant.example", item.VersionId, CancellationToken.None)));
        Assert.DoesNotContain(retainedTemplates, item => item.Template == "seed");
    }

    [Fact]
    public async Task Histories_AreIsolatedByTenantAndSurviveStoreRestart()
    {
        var firstStore = CreateStore("seed");
        await firstStore.SaveAsync("tenant-a.example", "tenant A", CancellationToken.None);
        await firstStore.SaveAsync("tenant-b.example", "tenant B", CancellationToken.None);

        var restartedStore = CreateStore("changed seed");

        Assert.Equal("tenant A", (await restartedStore.GetCurrentAsync("tenant-a.example", CancellationToken.None)).Template);
        Assert.Equal("tenant B", (await restartedStore.GetCurrentAsync("tenant-b.example", CancellationToken.None)).Template);
    }

    [Fact]
    public async Task SaveAsync_RejectsBlankAndOversizedTemplates()
    {
        var store = CreateStore("seed", maxTemplateBytes: 8);

        await Assert.ThrowsAsync<SystemInstructionValidationException>(() =>
            store.SaveAsync("tenant.example", " ", CancellationToken.None));
        await Assert.ThrowsAsync<SystemInstructionValidationException>(() =>
            store.SaveAsync("tenant.example", "123456789", CancellationToken.None));
    }

    [Fact]
    public async Task GetAsync_RejectsVersionPathTraversal()
    {
        var store = CreateStore("seed");

        await Assert.ThrowsAsync<SystemInstructionVersionNotFoundException>(() =>
            store.GetAsync("tenant.example", "../../default", CancellationToken.None));
    }

    [Fact]
    public async Task ActivateAsync_RejectsNullVersionIdAsNotFound()
    {
        var store = CreateStore("seed");

        await Assert.ThrowsAsync<SystemInstructionVersionNotFoundException>(() =>
            store.ActivateAsync("tenant.example", null!, CancellationToken.None));
    }

    [Fact]
    public void DefaultTemplate_SeparatesAppsAndCompletesMeetingRequestsEndToEnd()
    {
        var template = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory,
            "SystemInstructions",
            "default.md"));

        Assert.Contains("# WorkIQ tool execution", template);
        Assert.Contains("# Teams messaging", template);
        Assert.Contains("# Planner", template);
        Assert.Contains("# Outlook calendar and Teams meetings", template);
        Assert.Contains("# OneDrive and SharePoint files", template);
        Assert.Contains("A topic, project, purpose, or other partial meeting description is sufficient initial search input", template);
        Assert.Contains("Always resolve the meeting with fetch before calling ask", template);
        Assert.Contains("Filter the returned events locally by case-insensitive subject keywords", template);
        Assert.Contains("occurrence event ID, iCalUId, seriesMasterId when present", template);
        Assert.Contains("Before ask, use fetch to search the signed-in user's OneDrive", template);
        Assert.Contains("/me/drive/root/search(q=%27URL_ENCODED_SUBJECT%27)", template);
        Assert.Contains("pass their webUrl values in ask.fileUrls", template);
        Assert.Contains("Do not make the user tell you to check their calendar", template);
        Assert.Contains("is one end-to-end task", template);
        Assert.Contains("Do not stop at calendar metadata", template);
        Assert.Contains("Frame the ask request around the user's original question", template);
        Assert.Contains("make exactly one follow-up ask using the conversationId returned by the first ask", template);
        Assert.Contains("A single ungrounded ask response is not sufficient evidence", template);
        Assert.DoesNotContain("the WorkIQ meeting", template);
        Assert.DoesNotContain("features are missing", template);
    }

    [Theory]
    [InlineData("", "data/system-instructions")]
    [InlineData("SystemInstructions/default.md", " ")]
    public void Constructor_RejectsBlankConfiguredPaths(string seedTemplatePath, string runtimeDirectory)
    {
        var options = new SystemInstructionOptions
        {
            SeedTemplatePath = seedTemplatePath,
            RuntimeDirectory = runtimeDirectory
        };

        Assert.Throws<InvalidOperationException>(() => new FileSystemInstructionStore(
            options,
            _rootDirectory,
            TimeProvider.System,
            NullLogger<FileSystemInstructionStore>.Instance));
    }

    public void Dispose()
    {
        if (Directory.Exists(_rootDirectory))
        {
            Directory.Delete(_rootDirectory, true);
        }
    }

    private FileSystemInstructionStore CreateStore(string seed, int historyLimit = 50, int maxTemplateBytes = 1024)
    {
        Directory.CreateDirectory(Path.Combine(_rootDirectory, "SystemInstructions"));
        File.WriteAllText(Path.Combine(_rootDirectory, "SystemInstructions", "default.md"), seed);
        return new FileSystemInstructionStore(
            new SystemInstructionOptions
            {
                SeedTemplatePath = "SystemInstructions/default.md",
                RuntimeDirectory = "data/system-instructions",
                HistoryLimit = historyLimit,
                MaxTemplateBytes = maxTemplateBytes
            },
            _rootDirectory,
            TimeProvider.System,
            NullLogger<FileSystemInstructionStore>.Instance);
    }

    private static TenantContext CreateTenant() => new(
        "tenant.example",
        "Tenant Example",
        "tenant-id",
        "client-id",
        "client-secret",
        new Dictionary<string, WorkIqServerContext>());
}