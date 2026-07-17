namespace WorkIqAgentBackend.Options;

public static class FoundryEnvironmentOverrides
{
    public static FoundryOptions Apply(FoundryOptions options)
    {
        var auth = options.Authentication;

        return new FoundryOptions
        {
            ProjectEndpoint = FirstNonEmpty(
                Environment.GetEnvironmentVariable("FOUNDRY__PROJECT_ENDPOINT"),
                options.ProjectEndpoint),
            ModelDeploymentName = FirstNonEmpty(
                Environment.GetEnvironmentVariable("FOUNDRY__MODEL_DEPLOYMENT_NAME"),
                options.ModelDeploymentName),
            Authentication = new FoundryAuthenticationOptions
            {
                TenantId = FirstNonEmpty(
                    Environment.GetEnvironmentVariable("FOUNDRY__AUTH__TENANT_ID"),
                    FirstNonEmpty(auth.TenantId, options.TenantId)),
                ClientId = FirstNonEmpty(
                    Environment.GetEnvironmentVariable("FOUNDRY__AUTH__CLIENT_ID"),
                    FirstNonEmpty(auth.ClientId, options.ClientId)),
                ClientSecret = FirstNonEmpty(
                    Environment.GetEnvironmentVariable("FOUNDRY__AUTH__CLIENT_SECRET"),
                    FirstNonEmpty(auth.ClientSecret, options.ClientSecret))
            }
        };
    }

    private static string FirstNonEmpty(string? preferredValue, string fallbackValue) =>
        string.IsNullOrWhiteSpace(preferredValue) ? fallbackValue : preferredValue;
}