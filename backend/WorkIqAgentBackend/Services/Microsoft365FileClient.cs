using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace WorkIqAgentBackend.Services;

public interface IMicrosoft365FileClient
{
    Task<SaveMicrosoft365FileResult> SaveAsync(
        AgentSessionContext session,
        string driveSelector,
        string folderPath,
        string fileName,
        string content,
        string contentFormat,
        string conflictBehavior,
        CancellationToken cancellationToken);
}

public sealed class Microsoft365FileClient(
    HttpClient httpClient,
    ILogger<Microsoft365FileClient> logger) : IMicrosoft365FileClient
{
    internal const int MaxUploadBytes = 10 * 1024 * 1024;
    internal const int MaxResponseBytes = 64 * 1024;
    private static readonly HashSet<string> ConflictBehaviors =
        new(StringComparer.OrdinalIgnoreCase) { "fail", "replace", "rename" };

    public async Task<SaveMicrosoft365FileResult> SaveAsync(
        AgentSessionContext session,
        string driveSelector,
        string folderPath,
        string fileName,
        string content,
        string contentFormat,
        string conflictBehavior,
        CancellationToken cancellationToken)
    {
        if (!session.Tokens.TryGetValue(MsalWorkIqTokenProvider.GraphDelegatedTokenKey, out var token))
        {
            throw new Microsoft365FileException("A delegated Microsoft Graph Files.ReadWrite token is not available. Sign in again and grant file access.");
        }

        ValidateDriveSelector(driveSelector);
        var encodedFolderPath = EncodeFolderPath(folderPath);
        ValidateFileName(fileName);
        if (!ConflictBehaviors.Contains(conflictBehavior))
        {
            throw new Microsoft365FileException("conflictBehavior must be 'fail', 'replace', or 'rename'.");
        }

        var payload = CreatePayload(fileName, content, contentFormat);
        ValidatePayloadLength(payload.Bytes.LongLength);

        var drivePath = string.Equals(driveSelector, "me", StringComparison.OrdinalIgnoreCase)
            ? "me/drive"
            : $"drives/{Uri.EscapeDataString(driveSelector)}";
        var itemPath = string.IsNullOrEmpty(encodedFolderPath)
            ? Uri.EscapeDataString(fileName)
            : $"{encodedFolderPath}/{Uri.EscapeDataString(fileName)}";
        var requestUri = new Uri(
            $"https://graph.microsoft.com/v1.0/{drivePath}/root:/{itemPath}:/content?%40microsoft.graph.conflictBehavior={Uri.EscapeDataString(conflictBehavior.ToLowerInvariant())}");
        using var request = new HttpRequestMessage(HttpMethod.Put, requestUri);
        request.Headers.Authorization = new AuthenticationHeaderValue(token.TokenType, token.AccessToken);
        request.Content = new ByteArrayContent(payload.Bytes);
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(payload.ContentType);

        using var response = await httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        var responseBody = await ReadResponseBodyAsync(response.Content, cancellationToken);

        if (response.StatusCode is not HttpStatusCode.OK and not HttpStatusCode.Created)
        {
            logger.LogWarning(
                "Microsoft Graph file save failed for tenant {TenantDomain}. StatusCode={StatusCode}",
                session.Tenant.Domain,
                (int)response.StatusCode);
            throw new Microsoft365FileException(ReadGraphError(response.StatusCode, responseBody));
        }

        var metadata = ReadDriveItemMetadata(responseBody);
        return new SaveMicrosoft365FileResult(
            Saved: true,
            StatusCode: (int)response.StatusCode,
            BytesUploaded: payload.Bytes.LongLength,
            ContentFormat: payload.Format,
            metadata.Id,
            metadata.Name ?? fileName,
            metadata.WebUrl);
    }

    internal static byte[] CreateWordDocument(string content)
    {
        using var stream = new MemoryStream();
        using (var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document, true))
        {
            var mainPart = document.AddMainDocumentPart();
            var body = new Body();
            foreach (var line in NormalizeLineEndings(content).Split('\n'))
            {
                var text = new Text(line) { Space = SpaceProcessingModeValues.Preserve };
                body.Append(new Paragraph(new Run(text)));
            }

            body.Append(new SectionProperties(
                new PageSize { Width = 12240, Height = 15840 },
                new PageMargin
                {
                    Top = 1440,
                    Right = 1440,
                    Bottom = 1440,
                    Left = 1440,
                    Header = 720,
                    Footer = 720,
                    Gutter = 0
                }));
            mainPart.Document = new Document(body);
            mainPart.Document.Save();
        }

        return stream.ToArray();
    }

    private static FilePayload CreatePayload(string fileName, string content, string contentFormat)
    {
        content ??= string.Empty;
        if (string.Equals(contentFormat, "docx", StringComparison.OrdinalIgnoreCase))
        {
            if (!fileName.EndsWith(".docx", StringComparison.OrdinalIgnoreCase))
            {
                throw new Microsoft365FileException("contentFormat 'docx' requires a .docx filename.");
            }

            ValidateTextContent(content);
            return new FilePayload(
                CreateWordDocument(content),
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                "docx");
        }

        if (string.Equals(contentFormat, "utf8", StringComparison.OrdinalIgnoreCase))
        {
            if (fileName.EndsWith(".docx", StringComparison.OrdinalIgnoreCase))
            {
                throw new Microsoft365FileException("A .docx file must use contentFormat 'docx' or contain existing document bytes supplied as base64.");
            }

            ValidateTextContent(content);
            return new FilePayload(Encoding.UTF8.GetBytes(content), "text/plain; charset=utf-8", "utf8");
        }

        if (string.Equals(contentFormat, "base64", StringComparison.OrdinalIgnoreCase))
        {
            ValidateBase64DecodedLength(content);
            try
            {
                return new FilePayload(Convert.FromBase64String(content), "application/octet-stream", "base64");
            }
            catch (FormatException exception)
            {
                throw new Microsoft365FileException("The base64 file content is invalid.", exception);
            }
        }

        throw new Microsoft365FileException("contentFormat must be 'docx', 'utf8', or 'base64'.");
    }

    private static void ValidateTextContent(string content) =>
        ValidatePayloadLength(Encoding.UTF8.GetByteCount(content));

    private static void ValidateBase64DecodedLength(string content)
    {
        var characterCount = 0;
        var previousCharacter = '\0';
        var lastCharacter = '\0';
        var maximumEncodedCharacters = ((MaxUploadBytes + 2L) / 3L) * 4L;

        foreach (var character in content)
        {
            if (char.IsWhiteSpace(character))
            {
                continue;
            }

            characterCount++;
            if (characterCount > maximumEncodedCharacters)
            {
                ThrowContentTooLarge();
            }

            previousCharacter = lastCharacter;
            lastCharacter = character;
        }

        if (characterCount % 4 == 0)
        {
            var paddingCount = lastCharacter == '='
                ? previousCharacter == '=' ? 2 : 1
                : 0;
            ValidatePayloadLength(((long)characterCount / 4 * 3) - paddingCount);
        }
    }

    private static void ValidatePayloadLength(long byteCount)
    {
        if (byteCount == 0)
        {
            throw new Microsoft365FileException("File content must not be empty.");
        }

        if (byteCount > MaxUploadBytes)
        {
            ThrowContentTooLarge();
        }
    }

    private static void ThrowContentTooLarge() =>
        throw new Microsoft365FileException($"File content exceeds the {MaxUploadBytes / (1024 * 1024)} MiB save limit.");

    private static void ValidateDriveSelector(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl) || value.Contains('/'))
        {
            throw new Microsoft365FileException("driveSelector must be 'me' or a valid Microsoft 365 drive ID.");
        }
    }

    private static string EncodeFolderPath(string folderPath)
    {
        if (folderPath is null)
        {
            throw new Microsoft365FileException("folderPath is required. Use an empty string for the drive root.");
        }

        var segments = folderPath
            .Trim()
            .Trim('/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(segment => segment is "." or ".." || segment.Any(char.IsControl) || segment.Contains('\\')))
        {
            throw new Microsoft365FileException("folderPath contains an invalid segment.");
        }

        return string.Join('/', segments.Select(Uri.EscapeDataString));
    }

    private static void ValidateFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)
            || fileName is "." or ".."
            || fileName.Any(char.IsControl)
            || fileName.IndexOfAny(['/', '\\']) >= 0)
        {
            throw new Microsoft365FileException("fileName must be a valid filename without a folder path.");
        }
    }

    private static async Task<string> ReadResponseBodyAsync(HttpContent content, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > MaxResponseBytes)
        {
            throw new Microsoft365FileException("Microsoft Graph returned an unexpectedly large file-save response.");
        }

        try
        {
            await content.LoadIntoBufferAsync(MaxResponseBytes, cancellationToken);
            return await content.ReadAsStringAsync(cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new Microsoft365FileException("Microsoft Graph returned an unexpectedly large file-save response.", exception);
        }
    }

    private static string ReadGraphError(HttpStatusCode statusCode, string responseBody)
    {
        try
        {
            using var document = JsonDocument.Parse(responseBody);
            if (document.RootElement.TryGetProperty("error", out var error)
                && error.TryGetProperty("message", out var message)
                && message.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(message.GetString()))
            {
                return $"Microsoft Graph returned HTTP {(int)statusCode} while saving the file: {message.GetString()}";
            }
        }
        catch (JsonException)
        {
        }

        return $"Microsoft Graph returned HTTP {(int)statusCode} while saving the file.";
    }

    private static DriveItemMetadata ReadDriveItemMetadata(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return new DriveItemMetadata(null, null, null);
        }

        try
        {
            using var document = JsonDocument.Parse(responseBody);
            return new DriveItemMetadata(
                GetString(document.RootElement, "id"),
                GetString(document.RootElement, "name"),
                GetString(document.RootElement, "webUrl"));
        }
        catch (JsonException)
        {
            return new DriveItemMetadata(null, null, null);
        }
    }

    private static string NormalizeLineEndings(string value) =>
        (value ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static string? GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private sealed record FilePayload(byte[] Bytes, string ContentType, string Format);
    private sealed record DriveItemMetadata(string? Id, string? Name, string? WebUrl);
}

public sealed record SaveMicrosoft365FileResult(
    bool Saved,
    int StatusCode,
    long BytesUploaded,
    string ContentFormat,
    string? Id,
    string Name,
    string? WebUrl);

public sealed class Microsoft365FileException : Exception
{
    public Microsoft365FileException(string message) : base(message)
    {
    }

    public Microsoft365FileException(string message, Exception innerException) : base(message, innerException)
    {
    }
}