namespace WorkIqAgentBackend.Tests;

using WorkIqAgentBackend.Options;
using WorkIqAgentBackend.Services;

public class TenantResolverTests
{
    [Fact]
    public void ApplyEnvironmentOverrides_PrefersFriendlyEnvironmentVariables()
    {
        const string clientIdKey = "WORKIQ__TENANT_ENV_EXAMPLE__CLIENT_ID";
        const string clientSecretKey = "WORKIQ__TENANT_ENV_EXAMPLE__CLIENT_SECRET";
        var originalClientId = Environment.GetEnvironmentVariable(clientIdKey);
        var originalClientSecret = Environment.GetEnvironmentVariable(clientSecretKey);

        Environment.SetEnvironmentVariable(clientIdKey, "env-client-id");
        Environment.SetEnvironmentVariable(clientSecretKey, "env-client-secret");

        try
        {
            var updated = TenantCredentialEnvironmentOverrides.Apply(new Dictionary<string, TenantProfileOptions>
            {
                ["tenant-env.example"] = new()
                {
                    DisplayName = "Tenant Env",
                    TenantId = "tenant-env-id",
                    ClientId = "placeholder-client-id",
                    ClientSecret = "placeholder-client-secret"
                }
            });

            Assert.Equal("env-client-id", updated["tenant-env.example"].ClientId);
            Assert.Equal("env-client-secret", updated["tenant-env.example"].ClientSecret);
        }
        finally
        {
            Environment.SetEnvironmentVariable(clientIdKey, originalClientId);
            Environment.SetEnvironmentVariable(clientSecretKey, originalClientSecret);
        }
    }

    [Fact]
    public void Resolve_ReturnsExpectedTenant_ForKnownDomainRegardlessOfCase()
    {
        var resolver = CreateResolver();

        var tenant = resolver.Resolve("User@TenantA.com");

        Assert.Equal("tenanta.com", tenant.Domain);
        Assert.Equal("Tenant A", tenant.DisplayName);
        Assert.Equal("tenant-a-id", tenant.TenantId);
        var server = Assert.Single(tenant.Servers).Value;
        Assert.Equal("mcp_WorkIqUnified", server.ServerName);
        Assert.Equal("https://workiq.example/mcp", server.Endpoint.ToString());
        Assert.Equal("api://workiq.example/ask", server.Scope);
    }

    [Fact]
    public void ApplyWorkIqEnvironmentOverrides_PrefersFriendlyUnifiedVariables()
    {
        const string endpointKey = "WORKIQ_MCP_ENDPOINT";
        const string scopeKey = "WORKIQ_SCOPE";
        var originalEndpoint = Environment.GetEnvironmentVariable(endpointKey);
        var originalScope = Environment.GetEnvironmentVariable(scopeKey);

        Environment.SetEnvironmentVariable(endpointKey, "https://unified.example/mcp");
        Environment.SetEnvironmentVariable(scopeKey, "unified-scope/Ask");

        try
        {
            var updated = WorkIqEnvironmentOverrides.Apply(new WorkIqOptions());

            Assert.Equal("https://unified.example/mcp", updated.Unified.Endpoint);
            Assert.Equal("unified-scope/Ask", updated.Unified.Scope);
        }
        finally
        {
            Environment.SetEnvironmentVariable(endpointKey, originalEndpoint);
            Environment.SetEnvironmentVariable(scopeKey, originalScope);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    [InlineData("user@")]
    public void Resolve_RejectsInvalidEmail(string email)
    {
        var resolver = CreateResolver();

        var exception = Assert.Throws<TenantResolutionException>(() => resolver.Resolve(email));

        Assert.Equal("invalid_email", exception.Code);
    }

    [Fact]
    public void Resolve_RejectsUnknownTenantWithoutLeakingConfiguredDomains()
    {
        var resolver = CreateResolver();

        var exception = Assert.Throws<TenantResolutionException>(() => resolver.Resolve("user@unknown.example"));

        Assert.Equal("unknown_tenant", exception.Code);
        Assert.DoesNotContain("tenanta.com", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("tenantb.net", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("http://workiq.example/mcp")]
    [InlineData("not-a-uri")]
    [InlineData(null)]
    public void Resolve_RejectsInsecureOrInvalidMcpEndpoint(string? endpoint)
    {
        var resolver = new TenantResolver(
            CreateTenantOptions(),
            new WorkIqOptions
            {
                Unified = new UnifiedWorkIqMcpOptions { Endpoint = endpoint! }
            });

        var exception = Assert.Throws<TenantResolutionException>(() => resolver.Resolve("user@tenanta.com"));

        Assert.Equal("tenant_misconfigured", exception.Code);
    }

    private static TenantResolver CreateResolver() => new(
        CreateTenantOptions(),
        new WorkIqOptions
        {
            Unified = new UnifiedWorkIqMcpOptions
            {
                Endpoint = "https://workiq.example/mcp",
                Scope = "api://workiq.example/ask"
            }
        });

    private static MultiTenantOptions CreateTenantOptions() =>
        new(new Dictionary<string, TenantProfileOptions>
        {
            ["tenantA.com"] = new()
            {
                DisplayName = "Tenant A",
                TenantId = "tenant-a-id",
                ClientId = "client-a",
                ClientSecret = "secret-a"
            },
            ["tenantB.net"] = new()
            {
                DisplayName = "Tenant B",
                TenantId = "tenant-b-id",
                ClientId = "client-b",
                ClientSecret = "secret-b"
            }
        });
}