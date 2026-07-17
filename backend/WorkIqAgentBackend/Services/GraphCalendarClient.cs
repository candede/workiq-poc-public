using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WorkIqAgentBackend.Services;

public interface IGraphCalendarClient
{
    Task<GraphEventAttachmentsResponse> GetEventAttachmentsAsync(
        AgentSessionContext session,
        string eventIdOrAttachmentsUrl,
        CancellationToken cancellationToken);
}

public sealed class GraphCalendarClient(
    HttpClient httpClient,
    ILogger<GraphCalendarClient> logger) : IGraphCalendarClient
{
    private const int MaxAttachments = 50;
    private static readonly Regex AttachmentsPathPattern = new(
        "^/v1\\.0/me/events/(?<eventId>.+)/attachments/?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public async Task<GraphEventAttachmentsResponse> GetEventAttachmentsAsync(
        AgentSessionContext session,
        string eventIdOrAttachmentsUrl,
        CancellationToken cancellationToken)
    {
        if (!session.Tokens.TryGetValue(MsalWorkIqTokenProvider.GraphDelegatedTokenKey, out var token))
        {
            throw new GraphCalendarException("Microsoft Graph Calendars.Read delegated token is not available for this session.");
        }

        var eventId = ExtractEventId(eventIdOrAttachmentsUrl);
        var requestUri = BuildAttachmentsUri(eventId);
        var attachments = new List<GraphEventAttachment>();
        Uri? nextPage = requestUri;

        while (nextPage is not null && attachments.Count < MaxAttachments)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, nextPage);
            request.Headers.Authorization = new AuthenticationHeaderValue(token.TokenType, token.AccessToken);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var response = await httpClient.SendAsync(request, cancellationToken);
            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Graph event attachment lookup failed for tenant {TenantDomain}. StatusCode={StatusCode} Body={Body}",
                    session.Tenant.Domain,
                    (int)response.StatusCode,
                    content);
                throw new GraphCalendarException($"Microsoft Graph returned {(int)response.StatusCode} while reading event attachments.");
            }

            using var document = JsonDocument.Parse(content);
            if (document.RootElement.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in value.EnumerateArray())
                {
                    if (attachments.Count >= MaxAttachments)
                    {
                        break;
                    }

                    attachments.Add(ReadAttachment(item));
                }
            }

            nextPage = attachments.Count < MaxAttachments
                && document.RootElement.TryGetProperty("@odata.nextLink", out var nextLink)
                && nextLink.ValueKind == JsonValueKind.String
                && TryCreateSafeGraphPageUri(nextLink.GetString(), out var safeNextPage)
                    ? safeNextPage
                    : null;
        }

        return new GraphEventAttachmentsResponse(eventId, attachments, attachments.Count >= MaxAttachments);
    }

    private static Uri BuildAttachmentsUri(string eventId)
    {
        var builder = new UriBuilder("https", "graph.microsoft.com")
        {
            Path = $"v1.0/me/events/{Uri.EscapeDataString(eventId)}/attachments",
            Query = "$select=id,name,contentType,size,isInline,lastModifiedDateTime&$top=25"
        };

        return builder.Uri;
    }

    private static string ExtractEventId(string eventIdOrAttachmentsUrl)
    {
        if (string.IsNullOrWhiteSpace(eventIdOrAttachmentsUrl))
        {
            throw new GraphCalendarException("Provide a calendar event id or Graph event attachments URL.");
        }

        var value = eventIdOrAttachmentsUrl.Trim();
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(uri.Host, "graph.microsoft.com", StringComparison.OrdinalIgnoreCase))
            {
                throw new GraphCalendarException("Only Microsoft Graph event attachments URLs are supported.");
            }

            var match = AttachmentsPathPattern.Match(uri.AbsolutePath);
            if (!match.Success)
            {
                throw new GraphCalendarException("The Graph URL must target /v1.0/me/events/{event-id}/attachments.");
            }

            value = Uri.UnescapeDataString(match.Groups["eventId"].Value);
        }

        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl))
        {
            throw new GraphCalendarException("The calendar event id is invalid.");
        }

        return value.Trim('/');
    }

    private static bool TryCreateSafeGraphPageUri(string? value, out Uri? uri)
    {
        uri = null;
        return Uri.TryCreate(value, UriKind.Absolute, out uri)
            && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && string.Equals(uri.Host, "graph.microsoft.com", StringComparison.OrdinalIgnoreCase)
            && AttachmentsPathPattern.IsMatch(uri.AbsolutePath);
    }

    private static GraphEventAttachment ReadAttachment(JsonElement item) =>
        new(
            GetString(item, "id"),
            GetString(item, "name"),
            GetString(item, "contentType"),
            GetInt64(item, "size"),
            GetBoolean(item, "isInline"),
            GetString(item, "lastModifiedDateTime"),
            GetString(item, "@odata.type"));

    private static string? GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static long? GetInt64(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.Number && property.TryGetInt64(out var value)
            ? value
            : null;

    private static bool? GetBoolean(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property) && property.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? property.GetBoolean()
            : null;
}

public sealed record GraphEventAttachmentsResponse(
    string EventId,
    IReadOnlyList<GraphEventAttachment> Attachments,
    bool Truncated);

public sealed record GraphEventAttachment(
    string? Id,
    string? Name,
    string? ContentType,
    long? Size,
    bool? IsInline,
    string? LastModifiedDateTime,
    string? ODataType);

public sealed class GraphCalendarException(string message) : Exception(message);