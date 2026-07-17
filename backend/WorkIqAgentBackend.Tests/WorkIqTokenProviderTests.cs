using Microsoft.Extensions.Logging.Abstractions;
using WorkIqAgentBackend.Options;
using WorkIqAgentBackend.Services;

namespace WorkIqAgentBackend.Tests;

public class WorkIqTokenProviderTests
{
    [Fact]
    public void CreateAuthorizationUrl_UsesDelegatedBrowserLogin()
    {
        var provider = new MsalWorkIqTokenProvider(
            new WorkIqOptions
            {
                RedirectUri = "http://localhost:5027/api/auth/callback"
            },
            NullLogger<MsalWorkIqTokenProvider>.Instance);

        var tenant = new TenantContext(
            "tenant.example",
            "Tenant Example",
            "tenant-id",
            "client-id",
            "client-secret",
            new Dictionary<string, WorkIqServerContext>
            {
                ["mcp_WorkIqUnified"] = new(
                    "mcp_WorkIqUnified",
                    "api://workiq/.default",
                    new Uri("https://workiq.example/mcp"))
            });

        var authorizationUrl = provider.CreateAuthorizationUrl(tenant, "user@tenant.example", "state-value").AbsoluteUri;

        Assert.StartsWith("https://login.microsoftonline.com/tenant-id/oauth2/v2.0/authorize?", authorizationUrl);
        Assert.Contains("response_type=code", authorizationUrl);
        Assert.Contains("redirect_uri=http%3A%2F%2Flocalhost%3A5027%2Fapi%2Fauth%2Fcallback", authorizationUrl);
        Assert.Contains("scope=openid%20profile%20offline_access%20https%3A%2F%2Fgraph.microsoft.com%2FCalendars.Read%20https%3A%2F%2Fgraph.microsoft.com%2FFiles.ReadWrite", authorizationUrl);
        Assert.Contains("Files.ReadWrite", Uri.UnescapeDataString(authorizationUrl));
        Assert.DoesNotContain("Mail.Send", authorizationUrl, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("state=state-value", authorizationUrl);
        Assert.Contains("login_hint=user%40tenant.example", authorizationUrl);
    }

    [Fact]
    public void CreateAuthorizationUrl_RequiresTenantOAuthSettings()
    {
        var provider = CreateProvider();
        var tenant = new TenantContext(
            "tenant.example",
            "Tenant Example",
            "tenant-id",
            string.Empty,
            "client-secret",
            new Dictionary<string, WorkIqServerContext>
            {
                ["mcp_WorkIqUnified"] = new(
                    "mcp_WorkIqUnified",
                    "api://workiq/.default",
                    new Uri("https://workiq.example/mcp"))
            });

        var exception = Assert.Throws<WorkIqAuthenticationException>(() =>
            provider.CreateAuthorizationUrl(tenant, "user@tenant.example", "state-value"));

        Assert.Equal("The selected tenant profile is missing OAuth settings.", exception.Message);
    }

    private static MsalWorkIqTokenProvider CreateProvider() =>
        new(
            new WorkIqOptions
            {
                RedirectUri = "http://localhost:5027/api/auth/callback"
            },
            NullLogger<MsalWorkIqTokenProvider>.Instance);

    private static TenantContext CreateTenant() =>
        new(
            "tenant.example",
            "Tenant Example",
            "tenant-id",
            "client-id",
            "client-secret",
            new Dictionary<string, WorkIqServerContext>
            {
                ["mcp_WorkIqUnified"] = new(
                    "mcp_WorkIqUnified",
                    "api://workiq/.default",
                    new Uri("https://workiq.example/mcp"))
            });
}
