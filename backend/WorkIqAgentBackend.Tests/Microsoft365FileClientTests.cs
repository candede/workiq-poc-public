using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using WorkIqAgentBackend.Options;
using WorkIqAgentBackend.Services;

namespace WorkIqAgentBackend.Tests;

public sealed class Microsoft365FileClientTests
{
    [Fact]
    public async Task SaveAsync_GeneratesValidDocxAndUploadsWithDelegatedGraphToken()
    {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.Created)
        {
            Content = new StringContent("""
                {"id":"item-id","name":"Top 3 Meetings.docx","webUrl":"https://tenant.sharepoint.com/document.docx"}
                """)
        });
        var client = new Microsoft365FileClient(new HttpClient(handler), NullLogger<Microsoft365FileClient>.Instance);

        var result = await client.SaveAsync(
            CreateSession(),
            "me",
            "Documents",
            "Top 3 Meetings.docx",
            "Top 3 meetings\n\n1. Marketing Sync",
            "docx",
            "rename",
            CancellationToken.None);

        Assert.True(result.Saved);
        Assert.Equal("docx", result.ContentFormat);
        Assert.Equal("Top 3 Meetings.docx", result.Name);
        Assert.Equal("Bearer", handler.Request?.Headers.Authorization?.Scheme);
        Assert.Equal("graph-token", handler.Request?.Headers.Authorization?.Parameter);
        Assert.Equal(
            "https://graph.microsoft.com/v1.0/me/drive/root:/Documents/Top%203%20Meetings.docx:/content?%40microsoft.graph.conflictBehavior=rename",
            handler.Request?.RequestUri?.AbsoluteUri);
        Assert.Equal("application/vnd.openxmlformats-officedocument.wordprocessingml.document", handler.ContentType);

        using var stream = new MemoryStream(handler.Body!);
        using var document = WordprocessingDocument.Open(stream, false);
        Assert.Empty(new OpenXmlValidator().Validate(document));
        var mainPart = Assert.IsType<MainDocumentPart>(document.MainDocumentPart);
        var wordDocument = Assert.IsType<DocumentFormat.OpenXml.Wordprocessing.Document>(mainPart.Document);
        var body = Assert.IsType<DocumentFormat.OpenXml.Wordprocessing.Body>(wordDocument.Body);
        Assert.Contains("Top 3 meetings", body.InnerText);
        Assert.Contains("1. Marketing Sync", body.InnerText);
    }

    [Fact]
    public async Task SaveAsync_UploadsMarkdownAsExactUtf8()
    {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{}")
        });
        var client = new Microsoft365FileClient(new HttpClient(handler), NullLogger<Microsoft365FileClient>.Instance);
        const string content = "# Meetings\n\n- Marketing Sync";

        await client.SaveAsync(
            CreateSession(),
            "drive-id",
            "Shared Documents/Reports",
            "meetings.md",
            content,
            "utf8",
            "replace",
            CancellationToken.None);

        Assert.Equal(content, Encoding.UTF8.GetString(handler.Body!));
        Assert.Equal("text/plain", handler.ContentType);
        Assert.Equal(
            "https://graph.microsoft.com/v1.0/drives/drive-id/root:/Shared%20Documents/Reports/meetings.md:/content?%40microsoft.graph.conflictBehavior=replace",
            handler.Request?.RequestUri?.AbsoluteUri);
    }

    [Fact]
    public async Task SaveAsync_RejectsPlainTextWithDocxExtensionBeforeHttpCall()
    {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.Created));
        var client = new Microsoft365FileClient(new HttpClient(handler), NullLogger<Microsoft365FileClient>.Instance);

        var exception = await Assert.ThrowsAsync<Microsoft365FileException>(() =>
            client.SaveAsync(
                CreateSession(),
                "me",
                "Documents",
                "invalid.docx",
                "plain text",
                "utf8",
                "fail",
                CancellationToken.None));

        Assert.Contains("must use contentFormat 'docx'", exception.Message);
        Assert.Null(handler.Request);
    }

    [Fact]
    public async Task SaveAsync_RejectsEmptyDocxContentBeforeHttpCall()
    {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.Created));
        var client = new Microsoft365FileClient(new HttpClient(handler), NullLogger<Microsoft365FileClient>.Instance);

        var exception = await Assert.ThrowsAsync<Microsoft365FileException>(() =>
            client.SaveAsync(
                CreateSession(),
                "me",
                "Documents",
                "empty.docx",
                "",
                "docx",
                "fail",
                CancellationToken.None));

        Assert.Contains("must not be empty", exception.Message);
        Assert.Null(handler.Request);
    }

    [Fact]
    public async Task SaveAsync_UploadsBase64AsExactBinaryBytes()
    {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.Created)
        {
            Content = new StringContent("{}")
        });
        var client = new Microsoft365FileClient(new HttpClient(handler), NullLogger<Microsoft365FileClient>.Instance);
        byte[] expected = [0x00, 0x01, 0x7F, 0x80, 0xFF];

        var result = await client.SaveAsync(
            CreateSession(),
            "me",
            "Documents",
            "payload.bin",
            Convert.ToBase64String(expected),
            "base64",
            "rename",
            CancellationToken.None);

        Assert.Equal(expected, handler.Body);
        Assert.Equal("application/octet-stream", handler.ContentType);
        Assert.Equal("base64", result.ContentFormat);
        Assert.Equal(expected.Length, result.BytesUploaded);
    }

    [Theory]
    [InlineData("", "utf8", "must not be empty")]
    [InlineData("not valid base64!", "base64", "base64 file content is invalid")]
    public async Task SaveAsync_RejectsInvalidContentBeforeHttpCall(
        string content,
        string contentFormat,
        string expectedMessage)
    {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.Created));
        var client = new Microsoft365FileClient(new HttpClient(handler), NullLogger<Microsoft365FileClient>.Instance);

        var exception = await Assert.ThrowsAsync<Microsoft365FileException>(() =>
            client.SaveAsync(
                CreateSession(),
                "me",
                "Documents",
                "payload.bin",
                content,
                contentFormat,
                "fail",
                CancellationToken.None));

        Assert.Contains(expectedMessage, exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Null(handler.Request);
    }

    [Fact]
    public async Task SaveAsync_RejectsOversizedUtf8ContentBeforeHttpCall()
    {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.Created));
        var client = new Microsoft365FileClient(new HttpClient(handler), NullLogger<Microsoft365FileClient>.Instance);
        var content = new string('é', (Microsoft365FileClient.MaxUploadBytes / 2) + 1);

        var exception = await Assert.ThrowsAsync<Microsoft365FileException>(() =>
            client.SaveAsync(
                CreateSession(),
                "me",
                "Documents",
                "oversized.txt",
                content,
                "utf8",
                "fail",
                CancellationToken.None));

        Assert.Contains("exceeds", exception.Message);
        Assert.Null(handler.Request);
    }

    [Fact]
    public async Task SaveAsync_RejectsOversizedBase64BeforeHttpCall()
    {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.Created));
        var client = new Microsoft365FileClient(new HttpClient(handler), NullLogger<Microsoft365FileClient>.Instance);
        var maximumEncodedCharacters = ((Microsoft365FileClient.MaxUploadBytes + 2) / 3) * 4;
        var content = new string('A', maximumEncodedCharacters + 1);

        var exception = await Assert.ThrowsAsync<Microsoft365FileException>(() =>
            client.SaveAsync(
                CreateSession(),
                "me",
                "Documents",
                "oversized.bin",
                content,
                "base64",
                "fail",
                CancellationToken.None));

        Assert.Contains("exceeds", exception.Message);
        Assert.Null(handler.Request);
    }

    [Fact]
    public async Task SaveAsync_RejectsMissingGraphTokenBeforeHttpCall()
    {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.Created));
        var client = new Microsoft365FileClient(new HttpClient(handler), NullLogger<Microsoft365FileClient>.Instance);

        var exception = await Assert.ThrowsAsync<Microsoft365FileException>(() =>
            client.SaveAsync(
                CreateSession(includeGraphToken: false),
                "me",
                "Documents",
                "meetings.md",
                "content",
                "utf8",
                "fail",
                CancellationToken.None));

        Assert.Contains("Files.ReadWrite token is not available", exception.Message);
        Assert.Null(handler.Request);
    }

    [Fact]
    public async Task SaveAsync_RejectsOversizedGraphResponse()
    {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.Created)
        {
            Content = new ByteArrayContent(new byte[Microsoft365FileClient.MaxResponseBytes + 1])
        });
        var client = new Microsoft365FileClient(new HttpClient(handler), NullLogger<Microsoft365FileClient>.Instance);

        var exception = await Assert.ThrowsAsync<Microsoft365FileException>(() =>
            client.SaveAsync(
                CreateSession(),
                "me",
                "Documents",
                "meetings.md",
                "content",
                "utf8",
                "fail",
                CancellationToken.None));

        Assert.Contains("unexpectedly large", exception.Message);
    }

    [Fact]
    public async Task SaveAsync_ReportsMicrosoftGraphErrorMessage()
    {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            Content = new StringContent("""
                {"error":{"code":"accessDenied","message":"Access denied by tenant policy."}}
                """)
        });
        var client = new Microsoft365FileClient(new HttpClient(handler), NullLogger<Microsoft365FileClient>.Instance);

        var exception = await Assert.ThrowsAsync<Microsoft365FileException>(() =>
            client.SaveAsync(
                CreateSession(),
                "me",
                "Documents",
                "meetings.md",
                "content",
                "utf8",
                "fail",
                CancellationToken.None));

        Assert.Contains("HTTP 403", exception.Message);
        Assert.Contains("Access denied by tenant policy.", exception.Message);
    }

    private static AgentSessionContext CreateSession(bool includeGraphToken = true) =>
        new(
            "session-id",
            "user@tenant.example",
            new TenantContext(
                "tenant.example",
                "Tenant Example",
                "tenant-id",
                "client-id",
                "client-secret",
                new Dictionary<string, WorkIqServerContext>()),
            includeGraphToken
                ? new Dictionary<string, WorkIqToken>
                {
                    [MsalWorkIqTokenProvider.GraphDelegatedTokenKey] = new("graph-token", "Bearer", DateTimeOffset.UtcNow.AddMinutes(30))
                }
                : new Dictionary<string, WorkIqToken>(),
            DateTimeOffset.UtcNow.AddMinutes(30));

    private sealed class RecordingHandler(HttpResponseMessage response) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public byte[]? Body { get; private set; }
        public string? ContentType { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            if (request.Content is not null)
            {
                Body = await request.Content.ReadAsByteArrayAsync(cancellationToken);
                ContentType = request.Content.Headers.ContentType?.MediaType;
            }

            return response;
        }
    }
}