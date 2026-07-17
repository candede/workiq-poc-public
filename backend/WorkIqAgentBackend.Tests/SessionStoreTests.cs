using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using WorkIqAgentBackend.Options;
using WorkIqAgentBackend.Services;

namespace WorkIqAgentBackend.Tests;

public class SessionStoreTests
{
    [Fact]
    public async Task CreateAsync_CreatesInitialConversation()
    {
        var store = CreateStore();

        var session = await store.CreateAsync(
            "user@tenant.example",
            CreateTenant(),
            CreateTokens(),
            CancellationToken.None);

        var conversations = session.ListConversations();

        Assert.Single(conversations);
        Assert.Equal(AgentConversationContext.DefaultTitle, conversations[0].Title);
    }

    [Fact]
    public async Task ConversationTitle_UpdatesFromFirstPrompt()
    {
        var store = CreateStore();

        var session = await store.CreateAsync(
            "user@tenant.example",
            CreateTenant(),
            CreateTokens(),
            CancellationToken.None);

        var conversation = session.ListConversations().Single();
        conversation.RegisterUserPrompt("   Build a quarterly adoption summary for the sales team.   ");

        Assert.Equal("Build a quarterly adoption summary for the sa...", conversation.Title);
    }

    [Fact]
    public async Task CreateConversation_AddsAnotherConversation()
    {
        var store = CreateStore();

        var session = await store.CreateAsync(
            "user@tenant.example",
            CreateTenant(),
            CreateTokens(),
            CancellationToken.None);

        var initialConversationId = session.ListConversations().Single().ConversationId;
        var nextConversation = session.CreateConversation();

        var conversations = session.ListConversations();

        Assert.Equal(2, conversations.Count);
        Assert.Contains(conversations, conversation => conversation.ConversationId == initialConversationId);
        Assert.Contains(conversations, conversation => conversation.ConversationId == nextConversation.ConversationId);
    }

    [Fact]
    public async Task RemoveConversation_RemovesOnlyRequestedConversation()
    {
        var store = CreateStore();

        var session = await store.CreateAsync(
            "user@tenant.example",
            CreateTenant(),
            CreateTokens(),
            CancellationToken.None);

        var initialConversation = session.ListConversations().Single();
        var retainedConversation = session.CreateConversation();

        Assert.True(session.RemoveConversation(initialConversation.ConversationId));
        Assert.Null(session.GetConversation(initialConversation.ConversationId));
        Assert.Equal(retainedConversation, session.ListConversations().Single());
        Assert.False(session.RemoveConversation(initialConversation.ConversationId));
    }

    [Fact]
    public async Task IsMcpServerAvailable_ReturnsTrueWhenServerTokenExists()
    {
        var store = CreateStore();

        var session = await store.CreateAsync(
            "user@tenant.example",
            CreateTenant(),
            CreateTokens(),
            CancellationToken.None);

        Assert.True(session.IsMcpServerAvailable());
    }

    [Fact]
    public async Task IsMcpServerAvailable_ReturnsFalseWhenServerTokenIsMissing()
    {
        var store = CreateStore();

        var session = await store.CreateAsync(
            "user@tenant.example",
            CreateTenant(),
            new Dictionary<string, WorkIqToken>(),
            CancellationToken.None);

        Assert.False(session.IsMcpServerAvailable());
    }

    [Fact]
    public void ConversationSession_IsReusedWhileSkillsModeIsUnchanged()
    {
        var conversation = new AgentConversationContext(
            "conversation-id",
            AgentConversationContext.DefaultTitle,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);
        var agentSession = new TestAgentSession();

        Assert.Null(conversation.GetConversationSession(skillsEnabled: true));
        conversation.SetConversationSession(agentSession, skillsEnabled: true);

        Assert.Same(agentSession, conversation.GetConversationSession(skillsEnabled: true));
    }

    [Fact]
    public void ConversationSession_IsResetWhenSkillsModeChanges()
    {
        var conversation = new AgentConversationContext(
            "conversation-id",
            AgentConversationContext.DefaultTitle,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

        Assert.Null(conversation.GetConversationSession(skillsEnabled: true));
        conversation.SetConversationSession(new TestAgentSession(), skillsEnabled: true);

        Assert.Null(conversation.GetConversationSession(skillsEnabled: false));
    }

    [Fact]
    public void SetConversationSession_ReturnsExistingSessionForSameSkillsMode()
    {
        var conversation = new AgentConversationContext(
            "conversation-id",
            AgentConversationContext.DefaultTitle,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);
        var firstSession = new TestAgentSession();
        var competingSession = new TestAgentSession();

        Assert.Null(conversation.GetConversationSession(skillsEnabled: true));
        Assert.Same(firstSession, conversation.SetConversationSession(firstSession, skillsEnabled: true));
        Assert.Same(firstSession, conversation.SetConversationSession(competingSession, skillsEnabled: true));
    }

    [Fact]
    public void SetConversationSession_DoesNotCacheSessionForStaleSkillsMode()
    {
        var conversation = new AgentConversationContext(
            "conversation-id",
            AgentConversationContext.DefaultTitle,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);
        var staleSession = new TestAgentSession();

        Assert.Null(conversation.GetConversationSession(skillsEnabled: true));
        Assert.Null(conversation.GetConversationSession(skillsEnabled: false));
        Assert.Same(staleSession, conversation.SetConversationSession(staleSession, skillsEnabled: true));
        Assert.Null(conversation.GetConversationSession(skillsEnabled: false));
    }

    private static MemoryAgentSessionStore CreateStore() =>
        new(
            new MemoryCache(new MemoryCacheOptions()),
            Microsoft.Extensions.Options.Options.Create(
                new SessionOptions { DurationMinutes = 30 }));

    private static TenantContext CreateTenant() =>
        new(
            "tenant.example",
            "Tenant Example",
            "tenant-id",
            "client-id",
            "client-secret",
            new Dictionary<string, WorkIqServerContext>
            {
                ["mcp_WorkIqUnified"] = new("mcp_WorkIqUnified", "api://workiq/.default", new Uri("https://workiq.example/mcp"))
            });

    private static IReadOnlyDictionary<string, WorkIqToken> CreateTokens() =>
        new Dictionary<string, WorkIqToken>
        {
            ["mcp_WorkIqUnified"] = new("access-token", "Bearer", DateTimeOffset.UtcNow.AddMinutes(30))
        };

    private sealed class TestAgentSession : Microsoft.Agents.AI.AgentSession;
}