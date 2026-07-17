using Microsoft.Identity.Client;
using WorkIqAgentBackend.Options;

namespace WorkIqAgentBackend.Services;

public interface IWorkIqTokenProvider
{
    Uri CreateAuthorizationUrl(TenantContext tenant, string email, string state);

    Task<IReadOnlyDictionary<string, WorkIqToken>> AcquireDelegatedTokensAsync(TenantContext tenant, string authorizationCode, CancellationToken cancellationToken);
}

public sealed class MsalWorkIqTokenProvider(
    WorkIqOptions options,
    ILogger<MsalWorkIqTokenProvider> logger) : IWorkIqTokenProvider
{
    public const string GraphDelegatedTokenKey = "__graph_delegated";

    internal const string GraphCalendarReadScope = "https://graph.microsoft.com/Calendars.Read";
    internal const string GraphFilesReadWriteScope = "https://graph.microsoft.com/Files.ReadWrite";

    internal static readonly string[] GraphScopes = [GraphCalendarReadScope, GraphFilesReadWriteScope];

    private static readonly string[] LoginScopes = ["openid", "profile", "offline_access", .. GraphScopes];

    public Uri CreateAuthorizationUrl(TenantContext tenant, string email, string state)
    {
        if (string.IsNullOrWhiteSpace(tenant.ClientId) || string.IsNullOrWhiteSpace(tenant.ClientSecret) || tenant.Servers.Count == 0)
        {
            throw new WorkIqAuthenticationException("The selected tenant profile is missing OAuth settings.");
        }

        var query = new Dictionary<string, string>
        {
            ["client_id"] = tenant.ClientId,
            ["response_type"] = "code",
            ["redirect_uri"] = options.RedirectUri,
            ["response_mode"] = "query",
            ["scope"] = string.Join(' ', LoginScopes),
            ["state"] = state,
            ["login_hint"] = email.Trim()
        };

        return new Uri($"https://login.microsoftonline.com/{Uri.EscapeDataString(tenant.TenantId)}/oauth2/v2.0/authorize?{BuildQueryString(query)}");
    }

    public async Task<IReadOnlyDictionary<string, WorkIqToken>> AcquireDelegatedTokensAsync(TenantContext tenant, string authorizationCode, CancellationToken cancellationToken)
    {
        ValidateTenantOAuthSettings(tenant);

        try
        {
            var app = CreateConfidentialClient(tenant);

            var authorizationResult = await app.AcquireTokenByAuthorizationCode(LoginScopes, authorizationCode)
                .ExecuteAsync(cancellationToken);

            if (authorizationResult.Account is null)
            {
                throw new WorkIqAuthenticationException("WorkIQ delegated authentication did not return a user account.");
            }

            var tokenByScope = new Dictionary<string, WorkIqToken>(StringComparer.OrdinalIgnoreCase);
            var tokenByServer = new Dictionary<string, WorkIqToken>(StringComparer.OrdinalIgnoreCase);
            var graphToken = new WorkIqToken(authorizationResult.AccessToken, authorizationResult.TokenType, authorizationResult.ExpiresOn);
            foreach (var scope in GraphScopes)
            {
                tokenByScope[scope] = graphToken;
            }

            tokenByServer[GraphDelegatedTokenKey] = graphToken;

            foreach (var server in tenant.Servers.Values)
            {
                if (!tokenByScope.TryGetValue(server.Scope, out var token))
                {
                    try
                    {
                        var result = await app.AcquireTokenSilent([server.Scope], authorizationResult.Account)
                            .ExecuteAsync(cancellationToken);

                        token = new WorkIqToken(result.AccessToken, result.TokenType, result.ExpiresOn);
                        tokenByScope[server.Scope] = token;
                    }
                    catch (MsalException exception)
                    {
                        logger.LogWarning(
                            exception,
                            "WorkIQ token acquisition failed for tenant domain {TenantDomain}, MCP server {ServerName}, scope {Scope}.",
                            tenant.Domain,
                            server.ServerName,
                            server.Scope);
                        continue;
                    }
                }

                tokenByServer[server.ServerName] = token;
            }

            EnsureMcpServerAvailable(tenant, tokenByServer);

            return tokenByServer;
        }
        catch (MsalException exception)
        {
            logger.LogWarning(exception, "WorkIQ token acquisition failed for tenant domain {TenantDomain}.", tenant.Domain);
            throw new WorkIqAuthenticationException("WorkIQ authentication failed for the selected tenant.");
        }
    }

    private IConfidentialClientApplication CreateConfidentialClient(TenantContext tenant) =>
        ConfidentialClientApplicationBuilder
            .Create(tenant.ClientId)
            .WithClientSecret(tenant.ClientSecret)
            .WithAuthority($"https://login.microsoftonline.com/{tenant.TenantId}")
            .WithRedirectUri(options.RedirectUri)
            .Build();

    private static void ValidateTenantOAuthSettings(TenantContext tenant)
    {
        if (string.IsNullOrWhiteSpace(tenant.ClientId) || string.IsNullOrWhiteSpace(tenant.ClientSecret) || tenant.Servers.Count == 0)
        {
            throw new WorkIqAuthenticationException("The selected tenant profile is missing OAuth settings.");
        }
    }

    private static void EnsureMcpServerAvailable(TenantContext tenant, IReadOnlyDictionary<string, WorkIqToken> tokens)
    {
        if (!tenant.Servers.Values.All(server => tokens.ContainsKey(server.ServerName)))
        {
            throw new WorkIqAuthenticationException("WorkIQ authentication succeeded, but the configured MCP server could not acquire delegated WorkIQ permissions.");
        }
    }

    private static string BuildQueryString(IReadOnlyDictionary<string, string> values) =>
        string.Join('&', values.Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
}

public sealed record WorkIqToken(string AccessToken, string TokenType, DateTimeOffset ExpiresAt);

public sealed class WorkIqAuthenticationException(string message) : Exception(message);
