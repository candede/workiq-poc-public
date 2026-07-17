using System.Text.RegularExpressions;
using WorkIqAgentBackend.Options;

namespace WorkIqAgentBackend.Services;

public interface ITenantResolver
{
    TenantContext Resolve(string email);
}

public sealed class TenantResolver(MultiTenantOptions options, WorkIqOptions workIqOptions) : ITenantResolver
{
    private static readonly Regex EmailPattern = new(
        "^[^@\\s]+@(?<domain>[^@\\s]+\\.[^@\\s]+)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public TenantContext Resolve(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new TenantResolutionException("invalid_email", "Enter a valid email address.", StatusCodes.Status400BadRequest);
        }

        var match = EmailPattern.Match(email.Trim());
        if (!match.Success)
        {
            throw new TenantResolutionException("invalid_email", "Enter a valid email address.", StatusCodes.Status400BadRequest);
        }

        var domain = TenantDomain.Normalize(match.Groups["domain"].Value);
        if (!options.Tenants.TryGetValue(domain, out var profile))
        {
            throw new TenantResolutionException("unknown_tenant", "The email domain is not enabled for this POC.", StatusCodes.Status404NotFound);
        }

        var unifiedOptions = workIqOptions.Unified ?? new UnifiedWorkIqMcpOptions();
        var serverName = unifiedOptions.ServerName?.Trim();
        var scope = unifiedOptions.Scope?.Trim();
        if (string.IsNullOrEmpty(serverName) ||
            string.IsNullOrEmpty(scope) ||
            !Uri.TryCreate(unifiedOptions.Endpoint?.Trim(), UriKind.Absolute, out var unifiedEndpoint) ||
            unifiedEndpoint.Scheme != Uri.UriSchemeHttps)
        {
            throw new TenantResolutionException("tenant_misconfigured", "The selected tenant profile is not ready.", StatusCodes.Status500InternalServerError);
        }

        var servers = new Dictionary<string, WorkIqServerContext>(StringComparer.OrdinalIgnoreCase)
        {
            [serverName] = new(
                serverName,
                scope,
                unifiedEndpoint)
        };

        return new TenantContext(
            domain,
            string.IsNullOrWhiteSpace(profile.DisplayName) ? domain : profile.DisplayName,
            profile.TenantId,
            profile.ClientId,
            profile.ClientSecret,
            servers);
    }
}

public sealed class TenantResolutionException(string code, string message, int statusCode) : Exception(message)
{
    public string Code { get; } = code;

    public int StatusCode { get; } = statusCode;
}
