using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using WorkIqAgentBackend.Options;
using WorkIqAgentBackend.Services;

namespace WorkIqAgentBackend.Tests;

public class GraphCalendarClientTests
{
    [Fact]
    public async Task GetEventAttachmentsAsync_UsesGraphUrlEventIdAndBearerToken()
    {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
            {
              "value": [
                {
                  "@odata.type": "#microsoft.graph.fileAttachment",
                  "id": "attachment-id",
                  "name": "agenda.pdf",
                  "contentType": "application/pdf",
                  "size": 12345,
                  "isInline": false,
                  "lastModifiedDateTime": "2026-06-16T12:00:00Z",
                  "contentBytes": "not-returned-to-agent"
                }
              ]
            }
            """)
        });
        var client = new GraphCalendarClient(new HttpClient(handler), NullLogger<GraphCalendarClient>.Instance);

        var result = await client.GetEventAttachmentsAsync(
            CreateSession(),
            "https://graph.microsoft.com/v1.0/me/events/event-id%3D/attachments",
            CancellationToken.None);

        Assert.Equal("event-id=", result.EventId);
        Assert.False(result.Truncated);
        var attachment = Assert.Single(result.Attachments);
        Assert.Equal("attachment-id", attachment.Id);
        Assert.Equal("agenda.pdf", attachment.Name);
        Assert.Equal("application/pdf", attachment.ContentType);
        Assert.Equal(12345, attachment.Size);
        Assert.False(attachment.IsInline);
        Assert.Equal("#microsoft.graph.fileAttachment", attachment.ODataType);
        Assert.DoesNotContain("contentBytes", System.Text.Json.JsonSerializer.Serialize(result));

        Assert.NotNull(handler.Request);
        Assert.Equal("Bearer", handler.Request.Headers.Authorization?.Scheme);
        Assert.Equal("graph-token", handler.Request.Headers.Authorization?.Parameter);
        Assert.Equal("https", handler.Request.RequestUri?.Scheme);
        Assert.Equal("graph.microsoft.com", handler.Request.RequestUri?.Host);
        Assert.Equal("/v1.0/me/events/event-id%3D/attachments", handler.Request.RequestUri?.AbsolutePath);
        Assert.Contains("$select=id,name,contentType,size,isInline,lastModifiedDateTime", handler.Request.RequestUri?.Query);
    }

    [Fact]
    public async Task GetEventAttachmentsAsync_RejectsNonGraphUrls()
    {
        var client = new GraphCalendarClient(
            new HttpClient(new RecordingHandler(new HttpResponseMessage(HttpStatusCode.OK))),
            NullLogger<GraphCalendarClient>.Instance);

        var exception = await Assert.ThrowsAsync<GraphCalendarException>(() =>
            client.GetEventAttachmentsAsync(CreateSession(), "https://example.com/v1.0/me/events/event-id/attachments", CancellationToken.None));

        Assert.Equal("Only Microsoft Graph event attachments URLs are supported.", exception.Message);
    }

    private static AgentSessionContext CreateSession() =>
        new(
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
                    ["mcp_WorkIqUnified"] = new(
                        "mcp_WorkIqUnified",
                        "api://workiq/.default",
                        new Uri("https://workiq.example/mcp"))
                }),
            new Dictionary<string, WorkIqToken>
            {
                [MsalWorkIqTokenProvider.GraphDelegatedTokenKey] = new("graph-token", "Bearer", DateTimeOffset.UtcNow.AddMinutes(30)),
                ["mcp_WorkIqUnified"] = new("workiq-token", "Bearer", DateTimeOffset.UtcNow.AddMinutes(30))
            },
            DateTimeOffset.UtcNow.AddMinutes(30));

    private sealed class RecordingHandler(HttpResponseMessage response) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(response);
        }
    }
}