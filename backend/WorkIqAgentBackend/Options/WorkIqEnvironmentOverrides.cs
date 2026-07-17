namespace WorkIqAgentBackend.Options;

public static class WorkIqEnvironmentOverrides
{
    public static WorkIqOptions Apply(WorkIqOptions options)
    {
        var unifiedEndpoint = Environment.GetEnvironmentVariable("WORKIQ_MCP_ENDPOINT");
        var unifiedScope = Environment.GetEnvironmentVariable("WORKIQ_SCOPE");

        return new WorkIqOptions
        {
            RedirectUri = options.RedirectUri,
            FrontendRedirectUri = options.FrontendRedirectUri,
            Unified = new UnifiedWorkIqMcpOptions
            {
                ServerName = options.Unified.ServerName,
                Endpoint = string.IsNullOrWhiteSpace(unifiedEndpoint)
                    ? options.Unified.Endpoint
                    : unifiedEndpoint.Trim(),
                Scope = string.IsNullOrWhiteSpace(unifiedScope)
                    ? options.Unified.Scope
                    : unifiedScope.Trim()
            }
        };
    }
}