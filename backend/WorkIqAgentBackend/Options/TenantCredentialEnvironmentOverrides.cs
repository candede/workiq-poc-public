using System.Text.RegularExpressions;

namespace WorkIqAgentBackend.Options;

public static partial class TenantCredentialEnvironmentOverrides
{
    public static IDictionary<string, TenantProfileOptions> Apply(IDictionary<string, TenantProfileOptions> tenants)
    {
        var updated = new Dictionary<string, TenantProfileOptions>(StringComparer.OrdinalIgnoreCase);

        foreach (var pair in tenants)
        {
            var profile = pair.Value;
            var domainToken = DomainTokenPattern().Replace(TenantDomain.Normalize(pair.Key), "_").ToUpperInvariant();
            var clientId = FirstNonEmpty(
                Environment.GetEnvironmentVariable($"WORKIQ__{domainToken}__CLIENT_ID"),
                profile.ClientId);
            var clientSecret = FirstNonEmpty(
                Environment.GetEnvironmentVariable($"WORKIQ__{domainToken}__CLIENT_SECRET"),
                profile.ClientSecret);

            updated[pair.Key] = new TenantProfileOptions
            {
                DisplayName = profile.DisplayName,
                TenantId = profile.TenantId,
                ClientId = clientId,
                ClientSecret = clientSecret
            };
        }

        return updated;
    }

    private static string FirstNonEmpty(string? preferredValue, string fallbackValue) =>
        string.IsNullOrWhiteSpace(preferredValue) ? fallbackValue : preferredValue;

    [GeneratedRegex("[^A-Za-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex DomainTokenPattern();
}