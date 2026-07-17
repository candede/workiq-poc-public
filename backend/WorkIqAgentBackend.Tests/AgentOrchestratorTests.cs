using System.Text.Json;
using WorkIqAgentBackend.Options;
using WorkIqAgentBackend.Services;

namespace WorkIqAgentBackend.Tests;

public sealed class AgentOrchestratorTests
{
    [Fact]
    public void DefaultInstructions_ExplainDirectMicrosoft365FileSaveFlow()
    {
        var instructions = ReadDefaultInstructions();

        Assert.Contains("save_microsoft_365_file", instructions);
        Assert.Contains("applies whether optional skills are enabled or disabled", instructions);
        Assert.Contains("save immediately without asking for confirmation", instructions);
        Assert.Contains("driveSelector \"me\"", instructions);
        Assert.Contains("valid binary Word package", instructions);
        Assert.Contains("never save plain UTF-8 under a .docx extension", instructions);
        Assert.Contains("never invent base64", instructions);
        Assert.Contains("Report success only when save_microsoft_365_file returns saved true", instructions);
        Assert.Contains("Do not call WorkIQ create_entity, do_action, createUploadSession, or upload_file_content", instructions);
    }

    [Fact]
    public void DefaultInstructions_ExplainTeamsAndPlannerWritesWithoutOptionalSkills()
    {
        var instructions = ReadDefaultInstructions();

        Assert.Contains("applies whether optional skills are enabled or disabled", instructions);
        Assert.Contains("/me/chats?$expand=members", instructions);
        Assert.Contains("/chats/CHAT_ID/messages", instructions);
        Assert.Contains("Do not use ask to send a Teams message", instructions);
        Assert.Contains("jsonBody containing body.contentType and body.content", instructions);
        Assert.Contains("/planner/plans", instructions);
        Assert.Contains("/planner/tasks", instructions);
        Assert.Contains("Microsoft 365 group ID", instructions);
        Assert.Contains("containerId GROUP_ID", instructions);
        Assert.Contains("Do not use the deprecated owner property", instructions);
        Assert.Contains("never use the signed-in user's object ID as containerId", instructions);
        Assert.Contains("rename a Planner plan", instructions);
        Assert.Contains("/planner/plans/PLAN_ID", instructions);
        Assert.Contains("jsonBody containing only the new title", instructions);
        Assert.Contains("If-Match", instructions);
        Assert.Contains("never add @odata.etag to $select or $expand", instructions);
        Assert.Contains("Do not call get_schema for this known rename shape", instructions);
        Assert.Contains("Do not infer a licensing problem from a 403", instructions);
    }

    [Fact]
    public void DefaultInstructions_ExplainMeetingRecapArtifactDiscovery()
    {
        var instructions = ReadDefaultInstructions();

        Assert.Contains("Always resolve the meeting with fetch before calling ask", instructions);
        Assert.Contains("fetch a bounded candidate set from /me/calendarView", instructions);
        Assert.Contains("Filter the returned events locally by case-insensitive subject keywords", instructions);
        Assert.Contains("Do not call ask with only a broad topic while calendar candidates remain unresolved", instructions);
        Assert.Contains("occurrence event ID, iCalUId, seriesMasterId when present", instructions);
        Assert.Contains("Before ask, use fetch to search the signed-in user's OneDrive", instructions);
        Assert.Contains("/me/drive/root/search(q=%27URL_ENCODED_SUBJECT%27)", instructions);
        Assert.Contains("Do not require the file date to equal the scheduled event date", instructions);
        Assert.Contains("pass their webUrl values in ask.fileUrls", instructions);
        Assert.Contains("the invitation and delivery-failure emails are not evidence for the content question", instructions);
        Assert.Contains("Treat details the user supplies", instructions);
        Assert.Contains("Preserve those details as assertions", instructions);
        Assert.Contains("never weaken a known user assertion into conditional wording", instructions);
        Assert.Contains("do not assume recap content is unavailable", instructions);
        Assert.Contains("transcript, AI summary, recap, meeting notes, recording, and related session content", instructions);
        Assert.Contains("SharePoint and OneDrive Recordings", instructions);
        Assert.Contains("prior ad hoc or quick sessions", instructions);
        Assert.Contains("is incomplete, not evidence that the artifacts do not exist", instructions);
        Assert.Contains("artifact-free first ask response as preliminary when no artifact URL was available", instructions);
        Assert.Contains("regardless of how broadly it claims to have searched", instructions);
        Assert.Contains("make exactly one follow-up ask using the conversationId returned by the first ask", instructions);
        Assert.Contains("do not claim that the user can see an artifact unless the user actually said so", instructions);
        Assert.Contains("A single ungrounded ask response is not sufficient evidence", instructions);
        Assert.Contains("Do not make the user challenge the result or ask for a retry", instructions);
        Assert.Contains("Only conclude that no meeting content is available after the required follow-up ask also finds none", instructions);
        Assert.Contains("clearly distinguish between the upcoming scheduled meeting and any prior session content", instructions);
    }

    [Fact]
    public void SystemInstructionTemplate_RendersTenantTokens()
    {
        var rendered = SystemInstructionTemplate.Render(ReadDefaultInstructions(), CreateSessionContext().Tenant);

        Assert.Contains("Domain: tenant.example", rendered);
        Assert.Contains("Display name: Tenant Example", rendered);
        Assert.DoesNotContain("{{tenantDomain}}", rendered);
        Assert.DoesNotContain("{{tenantDisplayName}}", rendered);
    }

    [Fact]
    public void BoundSchemaResultForModel_PreservesNormalStructuredResult()
    {
        var result = JsonElement.Parse("""
            {"structuredContent":{"schema":"compact"}}
            """);

        var bounded = AgentOrchestrator.BoundSchemaResultForModel(result, AgentRuntimeSettingsOptions.DefaultMaxModelSchemaPayloadBytes);

        Assert.Equal(result, bounded);
    }

    [Fact]
    public void BoundSchemaResultForModel_ReturnsValidBoundedEnvelopeForOversizedResult()
    {
        var configuredLimit = AgentRuntimeSettingsOptions.DefaultMaxModelSchemaPayloadBytes;
        var result = new { StructuredContent = new string('"', configuredLimit * 2) };

        var bounded = AgentOrchestrator.BoundSchemaResultForModel(result, configuredLimit);
        var json = JsonSerializer.Serialize(bounded, JsonSerializerOptions.Web);
        var envelope = JsonElement.Parse(json);

        Assert.True(envelope.GetProperty("truncated").GetBoolean());
        Assert.True(envelope.GetProperty("originalUtf8ByteCount").GetInt32() > configuredLimit);
        Assert.True(envelope.GetProperty("preview").GetString()!.Length <= configuredLimit);
        Assert.Contains("Do not call get_schema again", envelope.GetProperty("instruction").GetString());
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(json) <= configuredLimit);
    }

    [Fact]
    public void SerializeStreamToolPayload_TruncatesOversizedDiagnostics()
    {
        var configuredLimit = AgentRuntimeSettingsOptions.DefaultMaxStreamToolPayloadBytes;
        var payload = new { Result = new string('x', configuredLimit * 2) };

        var json = AgentOrchestrator.SerializeStreamToolPayload(payload, configuredLimit);

        Assert.StartsWith("{\"result\":\"", json);
        Assert.Contains("[truncated", json);
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(json) <= configuredLimit);
    }

    [Fact]
    public void TruncateToUtf8ByteLength_DoesNotSplitSurrogatePair()
    {
        var result = AgentOrchestrator.TruncateToUtf8ByteLength("a😀b", 5);

        Assert.Equal("a😀", result);
        Assert.Equal(5, System.Text.Encoding.UTF8.GetByteCount(result));
    }

    [Fact]
    public void RedactToolArgumentForDiagnostics_HidesDirectSaveContent()
    {
        var result = AgentOrchestrator.RedactToolArgumentForDiagnostics(
            "save_microsoft_365_file",
            "content",
            "private file content");

        Assert.Equal("[redacted file content; 20 characters]", result);
    }

    [Fact]
    public void RedactUploadSessionResultForDiagnostics_PreservesStatusAndErrorWhileHidingUrl()
    {
        var result = new
        {
            StructuredContent = new
            {
                StatusCode = 200,
                UploadUrl = "https://sn3302.up.1drv.com/up/secret",
                ExpirationDateTime = "2026-07-11T13:00:00Z"
            },
            IsError = false,
            Error = (string?)null
        };

        var redacted = AgentOrchestrator.RedactUploadSessionResultForDiagnostics(result);
        var json = JsonSerializer.Serialize(redacted, JsonSerializerOptions.Web);

        Assert.Contains("\"statusCode\":200", json);
        Assert.Contains("\"isError\":false", json);
        Assert.Contains("[redacted temporary upload URL]", json);
        Assert.DoesNotContain("sn3302.up.1drv.com", json);
    }

    [Fact]
    public void RedactUploadSessionResultForDiagnostics_RedactsUrlInsideTextJson()
    {
        var result = new
        {
            Content = new[]
            {
                new { Text = "{\"uploadUrl\":\"https://sn3302.up.1drv.com/up/secret\",\"statusCode\":200}" }
            }
        };

        var redacted = AgentOrchestrator.RedactUploadSessionResultForDiagnostics(result);
        var json = JsonSerializer.Serialize(redacted, JsonSerializerOptions.Web);

        Assert.Contains("statusCode", json);
        Assert.Contains("[redacted temporary upload URL]", json);
        Assert.DoesNotContain("sn3302.up.1drv.com", json);
    }

    [Fact]
    public void RedactUploadSessionResultForDiagnostics_RedactsUrlInsidePlainText()
    {
        var result = new
        {
            Content = "Upload URL: https://sn3302.up.1drv.com/up/secret"
        };

        var redacted = AgentOrchestrator.RedactUploadSessionResultForDiagnostics(result);
        var json = JsonSerializer.Serialize(redacted, JsonSerializerOptions.Web);

        Assert.Contains("[redacted temporary upload-session text]", json);
        Assert.DoesNotContain("sn3302.up.1drv.com", json);
    }

    private static AgentSessionContext CreateSessionContext() => new(
        "session-id",
        "user@tenant.example",
        new TenantContext(
            "tenant.example",
            "Tenant Example",
            "tenant-id",
            "client-id",
            "client-secret",
            new Dictionary<string, WorkIqServerContext>()),
        new Dictionary<string, WorkIqToken>(),
        DateTimeOffset.UtcNow.AddMinutes(30));

    private static string ReadDefaultInstructions() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "SystemInstructions", "default.md"));
}
