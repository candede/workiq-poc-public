using Azure.Core;
using Azure.AI.Projects;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Foundry;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;
using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using WorkIqAgentBackend.Contracts;
using WorkIqAgentBackend.Options;

#pragma warning disable MAAI001

using ApiChatResponse = WorkIqAgentBackend.Contracts.ChatResponse;

namespace WorkIqAgentBackend.Services;

public interface IAgentOrchestrator
{
    Task<ApiChatResponse> RunAsync(AgentSessionContext session, AgentConversationContext conversation, string prompt, bool skillsEnabled, CancellationToken cancellationToken);
    IAsyncEnumerable<ChatStreamEvent> RunStreamAsync(AgentSessionContext session, AgentConversationContext conversation, string prompt, bool skillsEnabled, CancellationToken cancellationToken);
    Task<SystemInstructionVersion> GetSystemInstructionAsync(AgentSessionContext session, CancellationToken cancellationToken);
}

public sealed class AgentOrchestrator(
    IOptions<FoundryOptions> foundryOptions,
    IAgentRuntimeSettingsStore runtimeSettingsStore,
    ISystemInstructionStore instructionStore,
    IGraphCalendarClient graphCalendarClient,
    IMicrosoft365FileClient microsoft365FileClient,
    ILoggerFactory loggerFactory,
    ILogger<AgentOrchestrator> logger) : IAgentOrchestrator
{
    public Task<SystemInstructionVersion> GetSystemInstructionAsync(AgentSessionContext session, CancellationToken cancellationToken) =>
        instructionStore.GetCurrentAsync(session.Tenant.Domain, cancellationToken);

    public async Task<ApiChatResponse> RunAsync(AgentSessionContext session, AgentConversationContext conversation, string prompt, bool skillsEnabled, CancellationToken cancellationToken)
    {
        var options = FoundryEnvironmentOverrides.Apply(foundryOptions.Value);
        var runtimeSettings = runtimeSettingsStore.Current;
        await using var resources = await CreateAgentAsync(options, session, skillsEnabled, runtimeSettings, cancellationToken);
        var agent = resources.Agent;

        try
        {
            logger.LogInformation(
                "Running WorkIQ Foundry agent for tenant domain {TenantDomain} with {ToolCount} MCP tools. Skills enabled: {SkillsEnabled}.",
                session.Tenant.Domain,
                session.Tenant.Servers.Count,
                skillsEnabled);

            var conversationSession = conversation.GetConversationSession(skillsEnabled)
                ?? await InitConversationSessionAsync(agent, conversation, skillsEnabled, cancellationToken);

            var response = await agent.RunAsync(prompt, session: conversationSession, options: null, cancellationToken);
            var message = response.Text?.Trim();
            if (string.IsNullOrWhiteSpace(message))
            {
                var msgCount = response.Messages?.Count ?? 0;
                var contentSummary = string.Join(" | ", (response.Messages ?? [])
                    .Select((m, i) => $"[{i}] Role={m.Role} Contents=[{string.Join(",", m.Contents.Select(c => c.GetType().Name))}]"));
#pragma warning disable MEAI001
                var hasContinuationToken = response.ContinuationToken is not null;
#pragma warning restore MEAI001
                logger.LogWarning(
                    "Foundry agent returned empty text for tenant {TenantDomain}. FinishReason={FinishReason} MessageCount={MessageCount} HasContinuationToken={HasContinuationToken} Messages={Messages}",
                    session.Tenant.Domain,
                    response.FinishReason,
                    msgCount,
                    hasContinuationToken,
                    contentSummary);
                throw new FoundryReasoningException("The Foundry agent returned an empty response.");
            }

            return new ApiChatResponse(message, session.Tenant.Domain, session.Tenant.DisplayName, ExtractToolExecutions(response), DateTimeOffset.UtcNow);
        }
        catch (FoundryReasoningException)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Foundry agent run failed for tenant domain {TenantDomain}.",
                session.Tenant.Domain);
            throw new FoundryReasoningException("The Foundry agent request failed. Check the Foundry endpoint, Azure Identity credential settings, and WorkIQ MCP tool configuration.", exception);
        }
    }

    public async IAsyncEnumerable<ChatStreamEvent> RunStreamAsync(
        AgentSessionContext session,
        AgentConversationContext conversation,
        string prompt,
        bool skillsEnabled,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var options = FoundryEnvironmentOverrides.Apply(foundryOptions.Value);
        var runtimeSettings = runtimeSettingsStore.Current;
        AIAgent? agent = null;
        AgentRunResources? resources = null;
        AgentSession? conversationSession = null;
        string? creationError = null;

        try
        {
            resources = await CreateAgentAsync(options, session, skillsEnabled, runtimeSettings, cancellationToken);
            agent = resources.Agent;
            conversationSession = conversation.GetConversationSession(skillsEnabled)
                ?? await InitConversationSessionAsync(agent, conversation, skillsEnabled, cancellationToken);
        }
        catch (FoundryReasoningException ex)
        {
            creationError = ex.Message;
        }
        catch
        {
            if (resources is not null)
            {
                await resources.DisposeAsync();
            }

            throw;
        }

        if (creationError is not null)
        {
            if (resources is not null)
            {
                await resources.DisposeAsync();
            }

            yield return new ChatStreamEvent("error", Text: creationError);
            yield break;
        }

        logger.LogInformation(
            "Streaming WorkIQ Foundry agent for tenant domain {TenantDomain} with {ToolCount} MCP tools. Skills enabled: {SkillsEnabled}.",
            session.Tenant.Domain,
            session.Tenant.Servers.Count,
            skillsEnabled);

        var channel = Channel.CreateBounded<ChatStreamEvent>(
            new BoundedChannelOptions(runtimeSettings.StreamBufferCapacity)
            {
                SingleWriter = true,
                SingleReader = true,
                FullMode = BoundedChannelFullMode.Wait
            });
        using var streamCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        var writeTask = WriteAgentStreamToChannelAsync(
            agent!,
            prompt,
            channel.Writer,
            session.Tenant.Domain,
            conversationSession!,
            runtimeSettings.MaxStreamToolPayloadBytes,
            streamCancellation.Token);

        try
        {
            await foreach (var evt in channel.Reader.ReadAllAsync(streamCancellation.Token))
            {
                yield return evt;
            }
        }
        finally
        {
            await streamCancellation.CancelAsync();
            try
            {
                await writeTask;
            }
            finally
            {
                if (resources is not null)
                {
                    await resources.DisposeAsync();
                }
            }
        }
    }

    private async Task WriteAgentStreamToChannelAsync(
        AIAgent agent,
        string prompt,
        ChannelWriter<ChatStreamEvent> writer,
        string tenantDomain,
        AgentSession conversationSession,
        int maxStreamToolPayloadBytes,
        CancellationToken cancellationToken)
    {
        try
        {
            var functionCallsById = new Dictionary<string, FunctionCallContent>(StringComparer.OrdinalIgnoreCase);
            var emittedTextLength = 0;
            var updateCount = 0;
            var streamContentTypes = new HashSet<string>(StringComparer.Ordinal);

            await foreach (var update in agent.RunStreamingAsync(prompt, session: conversationSession, options: null, cancellationToken).ConfigureAwait(false))
            {
                updateCount++;
                var contentTypes = string.Join(",", (update.Contents ?? [])
                    .Select(content => content.GetType().Name));
                foreach (var content in update.Contents ?? [])
                {
                    streamContentTypes.Add(content.GetType().Name);
                }

                logger.LogDebug(
                    "Received Foundry stream update {UpdateCount} for tenant {TenantDomain}. TextLength={TextLength} ContentTypes={ContentTypes}",
                    updateCount,
                    tenantDomain,
                    update.Text?.Length ?? 0,
                    string.IsNullOrWhiteSpace(contentTypes) ? "none" : contentTypes);

                if (update.Text is { Length: > 0 } text)
                {
                    emittedTextLength += text.Length;
                    await writer.WriteAsync(new ChatStreamEvent("text_chunk", Text: text), cancellationToken);
                }

                foreach (var content in update.Contents ?? [])
                {
                    if (content is FunctionCallContent functionCall)
                    {
                        functionCallsById[functionCall.CallId] = functionCall;
                        var argsJson = functionCall.Arguments is { Count: > 0 }
                            ? SerializeStreamToolPayload(
                                functionCall.Arguments.ToDictionary(
                                    pair => pair.Key,
                                    pair => RedactToolArgumentForDiagnostics(functionCall.Name, pair.Key, pair.Value)),
                                maxStreamToolPayloadBytes)
                            : null;
                        await writer.WriteAsync(new ChatStreamEvent("tool_call", Tool: new StreamToolEventData(
                            ToolName: functionCall.Name,
                            Summary: $"Calling {functionCall.Name}…",
                            ArgumentsJson: argsJson,
                            CallId: functionCall.CallId)), cancellationToken);
                    }
                    else if (content is FunctionResultContent functionResult)
                    {
                        functionCallsById.TryGetValue(functionResult.CallId, out var matchingCall);
                        var toolName = matchingCall?.Name ?? functionResult.CallId;
                        var summary = matchingCall is null
                            ? "Tool completed."
                            : $"{matchingCall.Name} responded.";
                        var resultJson = SerializeStreamToolPayload(
                            BuildFunctionResultDiagnostic(functionResult, matchingCall),
                            maxStreamToolPayloadBytes);
                        await writer.WriteAsync(new ChatStreamEvent("tool_result",
                            Tool: new StreamToolEventData(
                                ToolName: toolName,
                                Summary: summary,
                                ResultJson: resultJson,
                                CallId: functionResult.CallId)), cancellationToken);
                    }
                }
            }

            if (emittedTextLength == 0)
            {
                logger.LogWarning(
                    "Foundry streaming run completed without text for tenant {TenantDomain}. UpdateCount={UpdateCount} ContentTypes={ContentTypes}",
                    tenantDomain,
                    updateCount,
                    streamContentTypes.Count == 0 ? "none" : string.Join(",", streamContentTypes));
                await writer.WriteAsync(new ChatStreamEvent("error",
                    Text: "The Foundry model stopped after tool execution without producing a final answer. No completion text was returned; retry the original request in a new conversation."), cancellationToken);
                return;
            }

            await writer.WriteAsync(new ChatStreamEvent("done"), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // cancellation is expected; channel.Complete() in finally will end the reader
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Streaming agent run failed for tenant domain {TenantDomain}.", tenantDomain);
            await writer.WriteAsync(new ChatStreamEvent("error",
                Text: "The Foundry agent request failed. Check the Foundry endpoint and WorkIQ MCP tool configuration."), cancellationToken);
        }
        finally
        {
            writer.Complete();
        }
    }

    private static async Task<AgentSession> InitConversationSessionAsync(
        AIAgent agent,
        AgentConversationContext conversation,
        bool skillsEnabled,
        CancellationToken cancellationToken)
    {
        var conversationSession = await agent.CreateSessionAsync(cancellationToken);
        return conversation.SetConversationSession(conversationSession, skillsEnabled);
    }

    private async Task<AgentRunResources> CreateAgentAsync(
        FoundryOptions options,
        AgentSessionContext session,
        bool skillsEnabled,
        AgentRuntimeSettings runtimeSettings,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(options.ProjectEndpoint))
        {
            throw new FoundryReasoningException("Foundry:ProjectEndpoint must be configured.");
        }

        if (string.IsNullOrWhiteSpace(options.ModelDeploymentName))
        {
            throw new FoundryReasoningException("Foundry:ModelDeploymentName must be configured.");
        }

        if (!Uri.TryCreate(options.ProjectEndpoint, UriKind.Absolute, out var projectEndpoint))
        {
            throw new FoundryReasoningException("Foundry is not configured with a valid project endpoint.");
        }

        var credential = CreateCredential(options.Authentication);
        var projectClient = new AIProjectClient(projectEndpoint, credential);
        var mcpClients = new List<McpClient>();

        try
        {
            var tools = await CreateToolsAsync(session, mcpClients, runtimeSettings, cancellationToken);
            var instructionVersion = await instructionStore.GetCurrentAsync(session.Tenant.Domain, cancellationToken);
            var agent = projectClient.AsAIAgent(
                options: new ChatClientAgentOptions
                {
                    Name = "WorkIQAgent",
                    Description = "Tenant-scoped WorkIQ Microsoft 365 assistant.",
                    ChatOptions = new ChatOptions
                    {
                        ModelId = options.ModelDeploymentName,
                        Instructions = SystemInstructionTemplate.Render(instructionVersion.Template, session.Tenant),
                        Tools = tools
                    },
                    AIContextProviders = skillsEnabled ? [CreateSkillsProvider()] : []
                },
                clientFactory: null,
                loggerFactory: loggerFactory,
                services: null);

            return new AgentRunResources(
                agent.AsBuilder()
                    .UseOpenTelemetry(sourceName: "WorkIQ.Agent")
                    .Build(),
                mcpClients);
        }
        catch
        {
            await DisposeMcpClientsAsync(mcpClients);
            throw;
        }
    }

    private AgentSkillsProvider CreateSkillsProvider()
    {
        var skillsPath = Path.Combine(AppContext.BaseDirectory, "Skills");

        return new AgentSkillsProvider(
            skillsPath,
            fileOptions: new AgentFileSkillsSourceOptions
            {
                ScriptDirectories = []
            },
            options: new AgentSkillsProviderOptions
            {
                ScriptApproval = true
            },
            loggerFactory: loggerFactory);
    }

    private static TokenCredential CreateCredential(FoundryAuthenticationOptions authentication)
    {
        if (!string.IsNullOrWhiteSpace(authentication.ClientSecret))
        {
            if (string.IsNullOrWhiteSpace(authentication.TenantId) || string.IsNullOrWhiteSpace(authentication.ClientId))
            {
                throw new FoundryReasoningException("Foundry service principal TenantId and ClientId must be configured when ClientSecret is provided.");
            }

            return new ClientSecretCredential(
                authentication.TenantId,
                authentication.ClientId,
                authentication.ClientSecret);
        }

        return new DefaultAzureCredential(new DefaultAzureCredentialOptions
        {
            TenantId = string.IsNullOrWhiteSpace(authentication.TenantId) ? null : authentication.TenantId,
            ManagedIdentityClientId = string.IsNullOrWhiteSpace(authentication.ClientId) ? null : authentication.ClientId
        });
    }

    private async Task<List<AITool>> CreateToolsAsync(
        AgentSessionContext session,
        List<McpClient> mcpClients,
        AgentRuntimeSettings runtimeSettings,
        CancellationToken cancellationToken)
    {
        var tools = await CreateMcpToolsAsync(session, mcpClients, runtimeSettings, cancellationToken);
        tools.AddRange(CreateGraphCalendarTools(session));
        tools.Add(CreateSaveMicrosoft365FileTool(session));
        return tools;
    }

    private async Task<List<AITool>> CreateMcpToolsAsync(
        AgentSessionContext session,
        List<McpClient> mcpClients,
        AgentRuntimeSettings runtimeSettings,
        CancellationToken cancellationToken)
    {
        if (!session.IsMcpServerAvailable())
        {
            throw new FoundryReasoningException("The WorkIQ MCP server is not available for the current sign-in. Check delegated API consent and tenant rollout.");
        }

        var tools = new List<AITool>();
        foreach (var server in session.Tenant.Servers.Values)
        {
            if (!session.Tokens.TryGetValue(server.ServerName, out var token))
            {
                throw new FoundryReasoningException($"No WorkIQ access token was cached for MCP server '{server.ServerName}'.");
            }

            var transport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Name = server.ServerName,
                Endpoint = server.Endpoint,
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = $"{token.TokenType} {token.AccessToken}"
                }
            }, loggerFactory);
            var client = await McpClient.CreateAsync(
                transport,
                loggerFactory: loggerFactory,
                cancellationToken: cancellationToken);
            mcpClients.Add(client);

            var serverTools = await client.ListToolsAsync(cancellationToken: cancellationToken);
            tools.AddRange(serverTools.Select<AITool, AITool>(tool =>
                tool is AIFunction function && tool.Name.EndsWith("get_schema", StringComparison.OrdinalIgnoreCase)
                    ? new BoundedSchemaResultFunction(function, runtimeSettings.MaxModelSchemaPayloadBytes)
                    : tool));
        }

        return tools;
    }

    private static async ValueTask DisposeMcpClientsAsync(IEnumerable<McpClient> clients)
    {
        foreach (var client in clients.Reverse())
        {
            await client.DisposeAsync();
        }
    }

    private IEnumerable<AITool> CreateGraphCalendarTools(AgentSessionContext session)
    {
        if (!session.Tokens.ContainsKey(MsalWorkIqTokenProvider.GraphDelegatedTokenKey))
        {
            yield break;
        }

        yield return AIFunctionFactory.Create(
            (string eventIdOrAttachmentsUrl, CancellationToken cancellationToken) =>
                graphCalendarClient.GetEventAttachmentsAsync(session, eventIdOrAttachmentsUrl, cancellationToken),
            name: "get_event_attachments",
            description: "Get Microsoft Graph calendar event attachment metadata for the signed-in user. Provide either a calendar event id or a full https://graph.microsoft.com/v1.0/me/events/event-id/attachments URL.",
            serializerOptions: JsonSerializerOptions.Web);
    }

    private AITool CreateSaveMicrosoft365FileTool(AgentSessionContext session) =>
        AIFunctionFactory.Create(
            (string driveSelector, string folderPath, string fileName, string content, string contentFormat, string conflictBehavior, CancellationToken cancellationToken) =>
                microsoft365FileClient.SaveAsync(
                    session,
                    driveSelector,
                    folderPath,
                    fileName,
                    content,
                    contentFormat,
                    conflictBehavior,
                    cancellationToken),
            name: "save_microsoft_365_file",
            description: "Create or replace a file directly in OneDrive or a SharePoint drive using delegated Microsoft Graph access. Use driveSelector 'me' for the signed-in user's OneDrive or a drive ID for SharePoint; folderPath is relative to that drive root. Use contentFormat 'docx' to generate a valid Word document from supplied text, 'utf8' for text files, or 'base64' for existing binary bytes. conflictBehavior is fail, replace, or rename. Maximum generated or decoded size is 10 MiB.",
            serializerOptions: JsonSerializerOptions.Web);

    internal static string SerializeStreamToolPayload(object? payload, int maxPayloadBytes)
    {
        var json = JsonSerializer.Serialize(payload, JsonSerializerOptions.Web);
        var jsonByteCount = Encoding.UTF8.GetByteCount(json);
        if (jsonByteCount <= maxPayloadBytes)
        {
            return json;
        }

        var marker = $"\n... [truncated from {jsonByteCount:N0} UTF-8 bytes; configured browser diagnostic limit is {maxPayloadBytes:N0} bytes]";
        var prefixBudget = Math.Max(0, maxPayloadBytes - Encoding.UTF8.GetByteCount(marker));
        return $"{TruncateToUtf8ByteLength(json, prefixBudget)}{marker}";
    }

    internal static object? RedactToolArgumentForDiagnostics(
        string toolName,
        string argumentName,
        object? value)
    {
        if (!toolName.EndsWith("save_microsoft_365_file", StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        if (string.Equals(argumentName, "content", StringComparison.OrdinalIgnoreCase))
        {
            return $"[redacted file content; {value?.ToString()?.Length ?? 0} characters]";
        }

        return value;
    }

    internal static object? BoundSchemaResultForModel(object? result, int maxPayloadBytes)
    {
        var json = JsonSerializer.Serialize(result, JsonSerializerOptions.Web);
        var originalByteCount = Encoding.UTF8.GetByteCount(json);
        if (originalByteCount <= maxPayloadBytes)
        {
            return result;
        }

        object CreateEnvelope(int requestedPreviewLength)
        {
            var previewLength = requestedPreviewLength;
            if (previewLength > 0 && char.IsHighSurrogate(json[previewLength - 1]))
            {
                previewLength--;
            }

            return new
            {
                Truncated = true,
                OriginalUtf8ByteCount = originalByteCount,
                Preview = json[..previewLength],
                Instruction = "The schema was truncated to protect the model context. Do not call get_schema again for this path and operation. Use the visible schema fields to continue with the requested action."
            };
        }

        var minimumPreviewLength = 0;
        var maximumPreviewLength = json.Length;
        var boundedEnvelope = CreateEnvelope(0);
        while (minimumPreviewLength <= maximumPreviewLength)
        {
            var candidatePreviewLength = minimumPreviewLength + ((maximumPreviewLength - minimumPreviewLength) / 2);
            var candidateEnvelope = CreateEnvelope(candidatePreviewLength);
            var candidateJson = JsonSerializer.Serialize(candidateEnvelope, JsonSerializerOptions.Web);
            if (Encoding.UTF8.GetByteCount(candidateJson) <= maxPayloadBytes)
            {
                boundedEnvelope = candidateEnvelope;
                minimumPreviewLength = candidatePreviewLength + 1;
            }
            else
            {
                maximumPreviewLength = candidatePreviewLength - 1;
            }
        }

        return boundedEnvelope;
    }

    internal static string TruncateToUtf8ByteLength(string value, int maxBytes)
    {
        var charsUsed = 0;
        var bytesUsed = 0;
        while (charsUsed < value.Length)
        {
            var status = Rune.DecodeFromUtf16(value.AsSpan(charsUsed), out var rune, out var charsConsumed);
            if (status != OperationStatus.Done)
            {
                rune = Rune.ReplacementChar;
                charsConsumed = 1;
            }

            if (bytesUsed + rune.Utf8SequenceLength > maxBytes)
            {
                break;
            }

            bytesUsed += rune.Utf8SequenceLength;
            charsUsed += charsConsumed;
        }

        return value[..charsUsed];
    }

    private static IReadOnlyList<ToolExecutionResult> ExtractToolExecutions(Microsoft.Agents.AI.AgentResponse response)
    {
        var functionCallsById = new Dictionary<string, FunctionCallContent>(StringComparer.OrdinalIgnoreCase);
        var executions = new List<ToolExecutionResult>();

        foreach (var content in response.Messages.SelectMany(message => message.Contents))
        {
            if (content is FunctionCallContent functionCall)
            {
                functionCallsById[functionCall.CallId] = functionCall;
                continue;
            }

            if (content is FunctionResultContent functionResult)
            {
                functionCallsById.TryGetValue(functionResult.CallId, out var matchingCall);
                var toolName = matchingCall?.Name ?? functionResult.CallId;
                var summary = matchingCall is null
                    ? "Microsoft Agent Framework invoked a local function tool."
                    : $"Microsoft Agent Framework invoked {matchingCall.Name}.";
                var resultJson = JsonSerializer.Serialize(
                    BuildFunctionResultDiagnostic(functionResult, matchingCall),
                    JsonSerializerOptions.Web);

                executions.Add(new ToolExecutionResult(toolName, summary, resultJson));
            }
        }

        return executions;
    }

    private static object BuildFunctionResultDiagnostic(
        FunctionResultContent functionResult,
        FunctionCallContent? matchingCall) =>
        new
        {
            functionResult.CallId,
            Result = IsCreateUploadSessionCall(matchingCall)
                ? RedactUploadSessionResultForDiagnostics(functionResult.Result)
                : functionResult.Result,
            Error = functionResult.Exception?.Message
        };

    internal static object? RedactUploadSessionResultForDiagnostics(object? result)
    {
        var node = JsonSerializer.SerializeToNode(result, JsonSerializerOptions.Web);
        return RedactUploadUrls(node);
    }

    private static JsonNode? RedactUploadUrls(JsonNode? node)
    {
        if (node is JsonObject jsonObject)
        {
            foreach (var property in jsonObject.ToList())
            {
                if (string.Equals(property.Key, "uploadUrl", StringComparison.OrdinalIgnoreCase))
                {
                    jsonObject[property.Key] = "[redacted temporary upload URL]";
                    continue;
                }

                var redactedValue = RedactUploadUrls(property.Value);
                if (!ReferenceEquals(redactedValue, property.Value))
                {
                    jsonObject[property.Key] = redactedValue;
                }
            }

            return jsonObject;
        }

        if (node is JsonArray jsonArray)
        {
            for (var index = 0; index < jsonArray.Count; index++)
            {
                var originalValue = jsonArray[index];
                var redactedValue = RedactUploadUrls(originalValue);
                if (!ReferenceEquals(redactedValue, originalValue))
                {
                    jsonArray[index] = redactedValue;
                }
            }

            return jsonArray;
        }

        if (node is JsonValue jsonValue
            && jsonValue.TryGetValue<string>(out var text)
            && !string.IsNullOrWhiteSpace(text)
            && text.TrimStart() is ['{' or '[', ..])
        {
            try
            {
                var embeddedNode = JsonNode.Parse(text);
                return RedactUploadUrls(embeddedNode)?.ToJsonString(JsonSerializerOptions.Web);
            }
            catch (JsonException)
            {
                // Fall through and redact the entire value if it contains a temporary URL.
            }
        }

        if (node is JsonValue stringValue
            && stringValue.TryGetValue<string>(out var stringText)
            && stringText.Contains("https://", StringComparison.OrdinalIgnoreCase))
        {
            return JsonValue.Create("[redacted temporary upload-session text]");
        }

        return node;
    }

    private static bool IsCreateUploadSessionCall(FunctionCallContent? functionCall)
    {
        if (functionCall?.Arguments is not { } arguments)
        {
            return false;
        }

        return arguments.TryGetValue("actionUrl", out var actionUrl)
            && actionUrl?.ToString()?.Contains("createUploadSession", StringComparison.OrdinalIgnoreCase) == true;
    }

    private sealed class AgentRunResources(AIAgent agent, IReadOnlyList<McpClient> mcpClients) : IAsyncDisposable
    {
        public AIAgent Agent { get; } = agent;

        public ValueTask DisposeAsync() => DisposeMcpClientsAsync(mcpClients);
    }

    private sealed class BoundedSchemaResultFunction(AIFunction innerFunction, int maxPayloadBytes) : DelegatingAIFunction(innerFunction)
    {
        protected override async ValueTask<object?> InvokeCoreAsync(
            AIFunctionArguments arguments,
            CancellationToken cancellationToken)
        {
            var result = await InnerFunction.InvokeAsync(arguments, cancellationToken);
            return BoundSchemaResultForModel(result, maxPayloadBytes);
        }
    }

}

public sealed class FoundryReasoningException : Exception
{
    public FoundryReasoningException(string message) : base(message)
    {
    }

    public FoundryReasoningException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
