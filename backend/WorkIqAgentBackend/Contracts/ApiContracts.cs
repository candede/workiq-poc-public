namespace WorkIqAgentBackend.Contracts;

public sealed record ApiError(string Code, string Message);

public sealed record ChatStreamEvent(string EventType, string? Text = null, StreamToolEventData? Tool = null);

public sealed record StreamToolEventData(
    string ToolName,
    string? Summary = null,
    string? ArgumentsJson = null,
    string? ResultJson = null,
    string? CallId = null);

public sealed record ConversationSummary(
    string ConversationId,
    string Title,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record CreateConversationRequest(string SessionId);

public sealed record ChatRequest(string SessionId, string ConversationId, string Prompt, bool SkillsEnabled = true);

public sealed record AccessTokenDebugResponse(IReadOnlyList<AccessTokenDebugItem> Tokens);

public sealed record AgentInstructionsResponse(
    string VersionId,
    string Template,
    string Instructions,
    DateTimeOffset CreatedAt,
    int HistoryCount,
    int HistoryLimit);

public sealed record AgentInstructionHistoryItemResponse(
    string VersionId,
    DateTimeOffset CreatedAt,
    bool IsActive,
    string Preview);

public sealed record AgentInstructionHistoryResponse(
    IReadOnlyList<AgentInstructionHistoryItemResponse> Items,
    int HistoryLimit);

public sealed record AgentInstructionVersionResponse(
    string VersionId,
    string Template,
    string Instructions,
    DateTimeOffset CreatedAt,
    bool IsActive);

public sealed record SaveAgentInstructionsRequest(string Template);

public sealed record ActivateAgentInstructionsRequest(string VersionId);

public sealed record AgentRuntimeSettingsValues(
    int MaxModelSchemaPayloadBytes,
    int MaxStreamToolPayloadBytes,
    int StreamBufferCapacity);

public sealed record AgentRuntimeSettingRange(int Minimum, int Maximum);

public sealed record AgentRuntimeSettingsLimits(
    AgentRuntimeSettingRange MaxModelSchemaPayloadBytes,
    AgentRuntimeSettingRange MaxStreamToolPayloadBytes,
    AgentRuntimeSettingRange StreamBufferCapacity);

public sealed record AgentRuntimeSettingsResponse(
    AgentRuntimeSettingsValues Current,
    AgentRuntimeSettingsValues ConfiguredDefaults,
    AgentRuntimeSettingsLimits Limits,
    string Scope);

public sealed record UpdateAgentRuntimeSettingsRequest(
    int MaxModelSchemaPayloadBytes,
    int MaxStreamToolPayloadBytes,
    int StreamBufferCapacity);

public sealed record AccessTokenDebugItem(
    string Name,
    string Resource,
    string Scope,
    string TokenType,
    DateTimeOffset ExpiresAt,
    string AccessToken);

public sealed record ChatResponse(
    string Message,
    string TenantDomain,
    string TenantDisplayName,
    IReadOnlyList<ToolExecutionResult> ToolExecutions,
    DateTimeOffset GeneratedAt);

public sealed record LogoutRequest(string SessionId);

public sealed record ToolExecutionResult(
    string ToolName,
    string Summary,
    string ResultJson);
