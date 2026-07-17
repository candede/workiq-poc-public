namespace WorkIqAgentBackend.Options;

public sealed class MultiTenantOptions
{
    public const string SectionName = "MultiTenantConfig";

    public MultiTenantOptions(IDictionary<string, TenantProfileOptions> tenants)
    {
        Tenants = tenants.ToDictionary(
            pair => TenantDomain.Normalize(pair.Key),
            pair => pair.Value,
            StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyDictionary<string, TenantProfileOptions> Tenants { get; }
}

public sealed class TenantProfileOptions
{
    public string DisplayName { get; init; } = string.Empty;

    public string TenantId { get; init; } = string.Empty;

    public string ClientId { get; init; } = string.Empty;

    public string ClientSecret { get; init; } = string.Empty;
}

public sealed class WorkIqOptions
{
    public const string SectionName = "WorkIq";

    public UnifiedWorkIqMcpOptions Unified { get; init; } = new();

    public string RedirectUri { get; init; } = "http://localhost:5027/api/auth/callback";

    public string FrontendRedirectUri { get; init; } = "http://localhost:5173";
}

public sealed class UnifiedWorkIqMcpOptions
{
    public string ServerName { get; init; } = "mcp_WorkIqUnified";

    public string Endpoint { get; init; } = string.Empty;

    public string Scope { get; init; } = string.Empty;
}

public sealed class SessionOptions
{
    public const string SectionName = "Session";

    public int DurationMinutes { get; init; } = 60;
}

public sealed class AgentRuntimeSettingsOptions
{
    public const string SectionName = "AgentRuntime";

    public const int DefaultMaxModelSchemaPayloadBytes = 48 * 1024;
    public const int DefaultMaxStreamToolPayloadBytes = 16 * 1024;
    public const int DefaultStreamBufferCapacity = 32;

    public const int MinModelSchemaPayloadBytes = 4 * 1024;
    public const int MaxModelSchemaPayloadBytesLimit = 1024 * 1024;
    public const int MinStreamToolPayloadBytes = 1024;
    public const int MaxStreamToolPayloadBytesLimit = 256 * 1024;
    public const int MinStreamBufferCapacity = 1;
    public const int MaxStreamBufferCapacity = 256;

    /// <summary>
    /// Maximum UTF-8 size of a get_schema result sent back into the model. This protects the model context from unusually large OpenAPI schemas.
    /// </summary>
    public int MaxModelSchemaPayloadBytes { get; init; } = DefaultMaxModelSchemaPayloadBytes;

    /// <summary>
    /// Maximum UTF-8 size of tool arguments or results sent to the browser for optional diagnostics. The agent keeps the model-facing result separately.
    /// </summary>
    public int MaxStreamToolPayloadBytes { get; init; } = DefaultMaxStreamToolPayloadBytes;

    /// <summary>
    /// Maximum number of pending server-sent events. A bounded channel applies backpressure when the browser cannot consume updates quickly enough.
    /// </summary>
    public int StreamBufferCapacity { get; init; } = DefaultStreamBufferCapacity;
}

public sealed class SystemInstructionOptions
{
    public const string SectionName = "SystemInstructions";

    public string SeedTemplatePath { get; init; } = "SystemInstructions/default.md";

    public string RuntimeDirectory { get; init; } = "data/system-instructions";

    public int HistoryLimit { get; init; } = 50;

    public int MaxTemplateBytes { get; init; } = 128 * 1024;
}

public sealed class FoundryOptions
{
    public const string SectionName = "Foundry";

    public string TenantId { get; init; } = string.Empty;

    public string ClientId { get; init; } = string.Empty;

    public string ClientSecret { get; init; } = string.Empty;

    public string ProjectEndpoint { get; init; } = string.Empty;

    public string ModelDeploymentName { get; init; } = string.Empty;

    public FoundryAuthenticationOptions Authentication { get; init; } = new();
}

public sealed class FoundryAuthenticationOptions
{
    public string TenantId { get; init; } = string.Empty;

    public string ClientId { get; init; } = string.Empty;

    public string ClientSecret { get; init; } = string.Empty;
}

public sealed record TenantContext(
    string Domain,
    string DisplayName,
    string TenantId,
    string ClientId,
    string ClientSecret,
    IReadOnlyDictionary<string, WorkIqServerContext> Servers);

public sealed record WorkIqServerContext(
    string ServerName,
    string Scope,
    Uri Endpoint);

public static class TenantDomain
{
    public static string Normalize(string domain) => domain.Trim().Trim('.').ToLowerInvariant();
}
