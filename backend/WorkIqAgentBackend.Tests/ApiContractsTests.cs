using System.Text.Json;
using WorkIqAgentBackend.Contracts;

namespace WorkIqAgentBackend.Tests;

public class ApiContractsTests
{
    [Fact]
    public void ChatRequest_DefaultsSkillsToEnabledForExistingClients()
    {
        const string json = """
            {
              "sessionId": "session-id",
              "conversationId": "conversation-id",
              "prompt": "hello"
            }
            """;

        var request = JsonSerializer.Deserialize<ChatRequest>(json, JsonSerializerOptions.Web);

        Assert.NotNull(request);
        Assert.True(request.SkillsEnabled);
    }

    [Fact]
    public void AgentInstructionsResponse_UsesWebContractNames()
    {
        var response = new AgentInstructionsResponse(
            "version-id",
            "template",
            "rendered",
            DateTimeOffset.Parse("2026-07-13T12:00:00Z"),
            3,
            50);

        var json = JsonSerializer.Serialize(response, JsonSerializerOptions.Web);

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        Assert.Equal("version-id", root.GetProperty("versionId").GetString());
        Assert.Equal("template", root.GetProperty("template").GetString());
        Assert.Equal("rendered", root.GetProperty("instructions").GetString());
        Assert.Equal(
            DateTimeOffset.Parse("2026-07-13T12:00:00Z"),
            root.GetProperty("createdAt").GetDateTimeOffset());
        Assert.Equal(3, root.GetProperty("historyCount").GetInt32());
        Assert.Equal(50, root.GetProperty("historyLimit").GetInt32());
    }
}