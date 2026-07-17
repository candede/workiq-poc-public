using Microsoft.Extensions.Logging.Abstractions;
using WorkIqAgentBackend.Options;
using WorkIqAgentBackend.Services;

namespace WorkIqAgentBackend.Tests;

public class FoundryOptionsTests
{
    [Fact]
    public void ApplyEnvironmentOverrides_PrefersFoundryServicePrincipalVariables()
    {
        const string projectEndpointKey = "FOUNDRY__PROJECT_ENDPOINT";
        const string modelKey = "FOUNDRY__MODEL_DEPLOYMENT_NAME";
        const string tenantIdKey = "FOUNDRY__AUTH__TENANT_ID";
        const string clientIdKey = "FOUNDRY__AUTH__CLIENT_ID";
        const string clientSecretKey = "FOUNDRY__AUTH__CLIENT_SECRET";

        var originalProjectEndpoint = Environment.GetEnvironmentVariable(projectEndpointKey);
        var originalModel = Environment.GetEnvironmentVariable(modelKey);
        var originalTenantId = Environment.GetEnvironmentVariable(tenantIdKey);
        var originalClientId = Environment.GetEnvironmentVariable(clientIdKey);
        var originalClientSecret = Environment.GetEnvironmentVariable(clientSecretKey);

        Environment.SetEnvironmentVariable(projectEndpointKey, "https://env.example/api/projects/demo");
        Environment.SetEnvironmentVariable(modelKey, "gpt-5.4");
        Environment.SetEnvironmentVariable(tenantIdKey, "env-tenant-id");
        Environment.SetEnvironmentVariable(clientIdKey, "env-client-id");
        Environment.SetEnvironmentVariable(clientSecretKey, "env-client-secret");

        try
        {
            var updated = FoundryEnvironmentOverrides.Apply(new FoundryOptions
            {
                ProjectEndpoint = "https://config.example/api/projects/demo",
                ModelDeploymentName = "placeholder-model",
                Authentication = new FoundryAuthenticationOptions
                {
                    TenantId = "placeholder-tenant-id",
                    ClientId = "placeholder-client-id",
                    ClientSecret = "placeholder-client-secret"
                }
            });

            Assert.Equal("https://env.example/api/projects/demo", updated.ProjectEndpoint);
            Assert.Equal("gpt-5.4", updated.ModelDeploymentName);
            Assert.Equal("env-tenant-id", updated.Authentication.TenantId);
            Assert.Equal("env-client-id", updated.Authentication.ClientId);
            Assert.Equal("env-client-secret", updated.Authentication.ClientSecret);
        }
        finally
        {
            Environment.SetEnvironmentVariable(projectEndpointKey, originalProjectEndpoint);
            Environment.SetEnvironmentVariable(modelKey, originalModel);
            Environment.SetEnvironmentVariable(tenantIdKey, originalTenantId);
            Environment.SetEnvironmentVariable(clientIdKey, originalClientId);
            Environment.SetEnvironmentVariable(clientSecretKey, originalClientSecret);
        }
    }

    [Fact]
    public void ApplyEnvironmentOverrides_UsesFlatServicePrincipalSecrets_WhenNestedSecretsAreMissing()
    {
        var updated = FoundryEnvironmentOverrides.Apply(new FoundryOptions
        {
            TenantId = "flat-tenant-id",
            ClientId = "flat-client-id",
            ClientSecret = "flat-client-secret"
        });

        Assert.Equal("flat-tenant-id", updated.Authentication.TenantId);
        Assert.Equal("flat-client-id", updated.Authentication.ClientId);
        Assert.Equal("flat-client-secret", updated.Authentication.ClientSecret);
    }

    [Fact]
    public async Task RunAsync_ReportsIncompleteServicePrincipalAsReasoningFailure_WhenClientSecretIsConfigured()
    {
        var orchestrator = new AgentOrchestrator(
            Microsoft.Extensions.Options.Options.Create(new FoundryOptions
            {
                ProjectEndpoint = "https://example.test/api/projects/demo",
                ModelDeploymentName = "gpt-test",
                Authentication = new FoundryAuthenticationOptions
                {
                    ClientSecret = "client-secret"
                }
            }),
            new AgentRuntimeSettingsStore(Microsoft.Extensions.Options.Options.Create(new AgentRuntimeSettingsOptions())),
            new StubSystemInstructionStore(),
            new TestGraphCalendarClient(),
            new TestMicrosoft365FileClient(),
            NullLoggerFactory.Instance,
            NullLogger<AgentOrchestrator>.Instance);

        var session = new AgentSessionContext(
            "session-id",
            "user@tenant.example",
            new TenantContext(
                "tenant.example",
                "Tenant Example",
                "tenant-id",
                "client-id",
                "client-secret",
                new Dictionary<string, WorkIqServerContext>
                {
                    ["mcp_WorkIqUnified"] = new("mcp_WorkIqUnified", "api://workiq/.default", new Uri("https://workiq.example/mcp"))
                }),
            new Dictionary<string, WorkIqToken>
            {
                ["mcp_WorkIqUnified"] = new("access-token", "Bearer", DateTimeOffset.UtcNow.AddMinutes(30))
            },
            DateTimeOffset.UtcNow.AddMinutes(30));

        var exception = await Assert.ThrowsAsync<FoundryReasoningException>(() =>
            orchestrator.RunAsync(session, session.CreateConversation(), "hello", skillsEnabled: true, CancellationToken.None));

        Assert.Equal("Foundry service principal TenantId and ClientId must be configured when ClientSecret is provided.", exception.Message);
    }

    private sealed class TestGraphCalendarClient : IGraphCalendarClient
    {
        public Task<GraphEventAttachmentsResponse> GetEventAttachmentsAsync(
            AgentSessionContext session,
            string eventIdOrAttachmentsUrl,
            CancellationToken cancellationToken) =>
            Task.FromResult(new GraphEventAttachmentsResponse(eventIdOrAttachmentsUrl, [], Truncated: false));
    }

    private sealed class StubSystemInstructionStore : ISystemInstructionStore
    {
        private static readonly SystemInstructionVersion Version = new(
            "20260713T000000.0000000Z-00000000000000000000000000000000",
            "test instructions",
            DateTimeOffset.Parse("2026-07-13T00:00:00Z"));

        public int HistoryLimit => 50;

        public Task<SystemInstructionVersion> GetCurrentAsync(string tenantDomain, CancellationToken cancellationToken) =>
            Task.FromResult(Version);

        public Task<IReadOnlyList<SystemInstructionHistoryItem>> ListAsync(string tenantDomain, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SystemInstructionHistoryItem>>([]);

        public Task<SystemInstructionVersion> GetAsync(string tenantDomain, string versionId, CancellationToken cancellationToken) =>
            Task.FromResult(Version);

        public Task<SystemInstructionVersion> SaveAsync(string tenantDomain, string template, CancellationToken cancellationToken) =>
            Task.FromResult(Version);

        public Task<SystemInstructionVersion> ActivateAsync(string tenantDomain, string versionId, CancellationToken cancellationToken) =>
            Task.FromResult(Version);
    }

    private sealed class TestMicrosoft365FileClient : IMicrosoft365FileClient
    {
        public Task<SaveMicrosoft365FileResult> SaveAsync(
            AgentSessionContext session,
            string driveSelector,
            string folderPath,
            string fileName,
            string content,
            string contentFormat,
            string conflictBehavior,
            CancellationToken cancellationToken) =>
            Task.FromResult(new SaveMicrosoft365FileResult(true, 201, 1, contentFormat, "id", fileName, "webUrl"));
    }
}
