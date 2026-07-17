using Microsoft.Extensions.Caching.Memory;
using WorkIqAgentBackend.Options;

namespace WorkIqAgentBackend.Services;

public interface IWorkIqAuthorizationStateStore
{
    string Create(string email, TenantContext tenant);

    PendingWorkIqAuthorization? Consume(string state);
}

public sealed class MemoryWorkIqAuthorizationStateStore(IMemoryCache cache) : IWorkIqAuthorizationStateStore
{
    private static readonly TimeSpan StateDuration = TimeSpan.FromMinutes(10);
    private const string CacheKeyPrefix = "workiq-auth-state:";

    public string Create(string email, TenantContext tenant)
    {
        var state = Guid.NewGuid().ToString("N");
        var pending = new PendingWorkIqAuthorization(email.Trim(), tenant);

        cache.Set(CacheKeyPrefix + state, pending, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = StateDuration
        });

        return state;
    }

    public PendingWorkIqAuthorization? Consume(string state)
    {
        if (string.IsNullOrWhiteSpace(state))
        {
            return null;
        }

        var cacheKey = CacheKeyPrefix + state;
        cache.TryGetValue(cacheKey, out PendingWorkIqAuthorization? pending);
        cache.Remove(cacheKey);

        return pending;
    }
}

public sealed record PendingWorkIqAuthorization(string Email, TenantContext Tenant);
