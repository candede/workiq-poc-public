using System.IO.Pipelines;
using System.Text.Json;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace WorkIqAgentBackend.Tests;

public sealed class McpStructuredContentTests
{
    [Fact]
    public async Task McpClientTool_PreservesStructuredContentWhenTextContentIsEmpty()
    {
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var server = McpServer.Create(
            new StreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream()),
            new McpServerOptions
            {
                ToolCollection =
                [
                    McpServerTool.Create(
                        () => new CallToolResult
                        {
                            Content = [],
                            StructuredContent = JsonElement.Parse("""
                                {"results":[{"data":{"value":[{"subject":"IT Daily Standup"}]}}]}
                                """)
                        },
                        new McpServerToolCreateOptions { Name = "fetch" })
                ]
            });
        var serverTask = server.RunAsync();

        await using (server)
        {
            await using var client = await McpClient.CreateAsync(
                new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream()));
            var tool = Assert.Single(await client.ListToolsAsync());

            var result = await tool.InvokeAsync();

            var json = Assert.IsType<JsonElement>(result);
            var structuredContent = json.GetProperty("structuredContent");
            Assert.Equal(
                "IT Daily Standup",
                structuredContent.GetProperty("results")[0].GetProperty("data").GetProperty("value")[0].GetProperty("subject").GetString());
        }

        await serverTask;
    }
}
