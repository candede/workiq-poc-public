using Microsoft.Agents.AI;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;
using WorkIqAgentBackend.Contracts;
using WorkIqAgentBackend.Options;

namespace WorkIqAgentBackend.Services;

public interface IAgentSessionStore
{
    Task<AgentSessionContext> CreateAsync(
        string email,
        TenantContext tenant,
        IReadOnlyDictionary<string, WorkIqToken> tokens,
        CancellationToken cancellationToken);

    Task<AgentSessionContext?> GetAsync(string sessionId, CancellationToken cancellationToken);

    Task RemoveAsync(string sessionId, CancellationToken cancellationToken);
}

public sealed class MemoryAgentSessionStore(IMemoryCache cache, IOptions<WorkIqAgentBackend.Options.SessionOptions> options) : IAgentSessionStore
{
    private readonly TimeSpan _duration = TimeSpan.FromMinutes(Math.Max(5, options.Value.DurationMinutes));

    public Task<AgentSessionContext> CreateAsync(
        string email,
        TenantContext tenant,
        IReadOnlyDictionary<string, WorkIqToken> tokens,
        CancellationToken cancellationToken)
    {
        var expiresAt = DateTimeOffset.UtcNow.Add(_duration);
        var session = new AgentSessionContext(
            Guid.NewGuid().ToString("N"),
            email.Trim(),
            tenant,
            tokens,
            expiresAt);

        session.CreateConversation();

        cache.Set(session.SessionId, session, new MemoryCacheEntryOptions
        {
            AbsoluteExpiration = expiresAt
        });

        return Task.FromResult(session);
    }

    public Task<AgentSessionContext?> GetAsync(string sessionId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return Task.FromResult<AgentSessionContext?>(null);
        }

        cache.TryGetValue(sessionId, out AgentSessionContext? session);
        return Task.FromResult(session);
    }

    public Task RemoveAsync(string sessionId, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            cache.Remove(sessionId);
        }

        return Task.CompletedTask;
    }
}

public sealed record AgentSessionContext(
    string SessionId,
    string Email,
    TenantContext Tenant,
    IReadOnlyDictionary<string, WorkIqToken> Tokens,
    DateTimeOffset ExpiresAt)
{
    private readonly ConcurrentDictionary<string, AgentConversationContext> _conversations = new(StringComparer.OrdinalIgnoreCase);

    public AgentConversationContext CreateConversation()
    {
        var now = DateTimeOffset.UtcNow;
        var conversation = new AgentConversationContext(
            Guid.NewGuid().ToString("N"),
            AgentConversationContext.DefaultTitle,
            now,
            now);

        _conversations[conversation.ConversationId] = conversation;
        return conversation;
    }

    public AgentConversationContext? GetConversation(string conversationId)
    {
        if (string.IsNullOrWhiteSpace(conversationId))
        {
            return null;
        }

        _conversations.TryGetValue(conversationId, out var conversation);
        return conversation;
    }

    public bool RemoveConversation(string conversationId) =>
        !string.IsNullOrWhiteSpace(conversationId) &&
        _conversations.TryRemove(conversationId, out _);

    public IReadOnlyList<AgentConversationContext> ListConversations() =>
        _conversations.Values
            .OrderByDescending(conversation => conversation.UpdatedAt)
            .ThenByDescending(conversation => conversation.CreatedAt)
            .ToArray();

    public bool IsMcpServerAvailable() =>
        Tenant.Servers.Count > 0 &&
        Tenant.Servers.Values.All(server => Tokens.ContainsKey(server.ServerName));
}

public sealed class AgentConversationContext(
    string conversationId,
    string title,
    DateTimeOffset createdAt,
    DateTimeOffset updatedAt)
{
    public const string DefaultTitle = "New conversation";

    private readonly object _sync = new();
    private AgentSession? _conversationSession;
    private bool? _skillsEnabled;
    private string _title = title;
    private DateTimeOffset _updatedAt = updatedAt;

    public string ConversationId { get; } = conversationId;

    public DateTimeOffset CreatedAt { get; } = createdAt;

    public string Title
    {
        get
        {
            lock (_sync)
            {
                return _title;
            }
        }
    }

    public DateTimeOffset UpdatedAt
    {
        get
        {
            lock (_sync)
            {
                return _updatedAt;
            }
        }
    }

    public AgentSession? GetConversationSession(bool skillsEnabled)
    {
        lock (_sync)
        {
            if (_skillsEnabled != skillsEnabled)
            {
                _conversationSession = null;
                _skillsEnabled = skillsEnabled;
            }

            return _conversationSession;
        }
    }

    public AgentSession SetConversationSession(AgentSession session, bool skillsEnabled)
    {
        lock (_sync)
        {
            if (_skillsEnabled != skillsEnabled)
            {
                return session;
            }

            _conversationSession ??= session;
            return _conversationSession;
        }
    }

    public void RegisterUserPrompt(string prompt)
    {
        var trimmedPrompt = string.Join(' ', (prompt ?? string.Empty)
            .Split(['\r', '\n', '\t', ' '], StringSplitOptions.RemoveEmptyEntries));

        lock (_sync)
        {
            if (_title == DefaultTitle && !string.IsNullOrWhiteSpace(trimmedPrompt))
            {
                _title = trimmedPrompt.Length <= 48
                    ? trimmedPrompt
                    : $"{trimmedPrompt[..45].TrimEnd()}...";
            }

            _updatedAt = DateTimeOffset.UtcNow;
        }
    }
}
