using WorkIqAgentBackend.Contracts;
using WorkIqAgentBackend.Options;
using WorkIqAgentBackend.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddMemoryCache();

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? ["http://localhost:5173"];

builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
    {
        policy.WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

var tenantProfiles = builder.Configuration
    .GetSection(MultiTenantOptions.SectionName)
    .Get<Dictionary<string, TenantProfileOptions>>() ?? [];
tenantProfiles = new Dictionary<string, TenantProfileOptions>(TenantCredentialEnvironmentOverrides.Apply(tenantProfiles), StringComparer.OrdinalIgnoreCase);
var workIqOptions = builder.Configuration
    .GetSection(WorkIqOptions.SectionName)
    .Get<WorkIqOptions>() ?? new WorkIqOptions();
workIqOptions = WorkIqEnvironmentOverrides.Apply(workIqOptions);

builder.Services.AddSingleton(new MultiTenantOptions(tenantProfiles));
builder.Services.AddSingleton(workIqOptions);
builder.Services.Configure<WorkIqAgentBackend.Options.SessionOptions>(builder.Configuration.GetSection(WorkIqAgentBackend.Options.SessionOptions.SectionName));
builder.Services.Configure<FoundryOptions>(builder.Configuration.GetSection(FoundryOptions.SectionName));
builder.Services.Configure<AgentRuntimeSettingsOptions>(builder.Configuration.GetSection(AgentRuntimeSettingsOptions.SectionName));
builder.Services
    .AddOptions<SystemInstructionOptions>()
    .Bind(builder.Configuration.GetSection(SystemInstructionOptions.SectionName))
    .Validate(options => !string.IsNullOrWhiteSpace(options.SeedTemplatePath), "SystemInstructions:SeedTemplatePath is required.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.RuntimeDirectory), "SystemInstructions:RuntimeDirectory is required.")
    .Validate(options => options.HistoryLimit is >= 1 and <= 50, "SystemInstructions:HistoryLimit must be between 1 and 50.")
    .Validate(options => options.MaxTemplateBytes > 0, "SystemInstructions:MaxTemplateBytes must be greater than zero.")
    .ValidateOnStart();

builder.Services.AddSingleton<ITenantResolver, TenantResolver>();
builder.Services.AddSingleton<IAgentSessionStore, MemoryAgentSessionStore>();
builder.Services.AddSingleton<IAgentRuntimeSettingsStore, AgentRuntimeSettingsStore>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ISystemInstructionStore, FileSystemInstructionStore>();
builder.Services.AddSingleton<IAgentOrchestrator, AgentOrchestrator>();
builder.Services.AddSingleton<IWorkIqTokenProvider, MsalWorkIqTokenProvider>();
builder.Services.AddSingleton<IWorkIqAuthorizationStateStore, MemoryWorkIqAuthorizationStateStore>();
builder.Services.AddHttpClient<IGraphCalendarClient, GraphCalendarClient>();
builder.Services.AddHttpClient<IMicrosoft365FileClient, Microsoft365FileClient>()
    .RemoveAllLoggers();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

app.UseCors("Frontend");

var api = app.MapGroup("/api");

api.MapGet("/health", () => Results.Ok(new { status = "ok" }));

api.MapGet("/auth/login", (
    string email,
    ITenantResolver tenantResolver,
    IWorkIqTokenProvider tokenProvider,
    IWorkIqAuthorizationStateStore authorizationStates) =>
{
    try
    {
        var tenant = tenantResolver.Resolve(email);
        var state = authorizationStates.Create(email, tenant);
        var authorizationUrl = tokenProvider.CreateAuthorizationUrl(tenant, email, state);

        return Results.Redirect(authorizationUrl.ToString());
    }
    catch (TenantResolutionException exception)
    {
        return Results.Redirect(BuildFrontendRedirect(workIqOptions, authError: exception.Message));
    }
    catch (WorkIqAuthenticationException exception)
    {
        return Results.Redirect(BuildFrontendRedirect(workIqOptions, authError: exception.Message));
    }
});

api.MapGet("/auth/callback", async (
    string? code,
    string? state,
    IWorkIqTokenProvider tokenProvider,
    IWorkIqAuthorizationStateStore authorizationStates,
    IAgentSessionStore sessionStore,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(state))
    {
        return Results.Redirect(BuildFrontendRedirect(workIqOptions, authError: "The sign-in callback was missing required information."));
    }

    var pending = authorizationStates.Consume(state);
    if (pending is null)
    {
        return Results.Redirect(BuildFrontendRedirect(workIqOptions, authError: "The sign-in request expired. Try signing in again."));
    }

    try
    {
        var tokens = await tokenProvider.AcquireDelegatedTokensAsync(pending.Tenant, code, cancellationToken);
        var session = await sessionStore.CreateAsync(pending.Email, pending.Tenant, tokens, cancellationToken);

        return Results.Redirect(BuildFrontendRedirect(workIqOptions, session));
    }
    catch (WorkIqAuthenticationException exception)
    {
        return Results.Redirect(BuildFrontendRedirect(workIqOptions, authError: exception.Message));
    }
});

api.MapPost("/auth/start", () =>
    ToError(StatusCodes.Status410Gone, "delegated_login_required", "Use the browser sign-in flow at /api/auth/login so WorkIQ receives delegated user permissions."));

api.MapGet("/conversations", async (
    string sessionId,
    IAgentSessionStore sessionStore,
    CancellationToken cancellationToken) =>
{
    var session = await sessionStore.GetAsync(sessionId, cancellationToken);
    if (session is null)
    {
        return ToError(StatusCodes.Status401Unauthorized, "session_expired", "The chat session has expired or is unknown.");
    }

    return Results.Ok(session.ListConversations().Select(ToConversationSummary));
});

api.MapPost("/conversations", async (
    CreateConversationRequest request,
    IAgentSessionStore sessionStore,
    CancellationToken cancellationToken) =>
{
    var session = await sessionStore.GetAsync(request.SessionId, cancellationToken);
    if (session is null)
    {
        return ToError(StatusCodes.Status401Unauthorized, "session_expired", "The chat session has expired or is unknown.");
    }

    var conversation = session.CreateConversation();
    return Results.Ok(ToConversationSummary(conversation));
});

api.MapDelete("/conversations/{conversationId}", async (
    string conversationId,
    string sessionId,
    IAgentSessionStore sessionStore,
    CancellationToken cancellationToken) =>
{
    var session = await sessionStore.GetAsync(sessionId, cancellationToken);
    if (session is null)
    {
        return ToError(StatusCodes.Status401Unauthorized, "session_expired", "The chat session has expired or is unknown.");
    }

    if (!session.RemoveConversation(conversationId))
    {
        return ToError(StatusCodes.Status404NotFound, "conversation_not_found", "The conversation was not found.");
    }

    return Results.NoContent();
});

api.MapGet("/agent/instructions", async (
    HttpContext httpContext,
    IAgentSessionStore sessionStore,
    IAgentOrchestrator orchestrator,
    ISystemInstructionStore instructionStore,
    CancellationToken cancellationToken) =>
{
    var sessionId = httpContext.Request.Headers["X-Session-Id"].ToString();
    if (string.IsNullOrWhiteSpace(sessionId))
    {
        return ToError(StatusCodes.Status400BadRequest, "session_required", "The session header is required.");
    }

    httpContext.Response.Headers.CacheControl = "no-store";
    var session = await sessionStore.GetAsync(sessionId, cancellationToken);
    if (session is null)
    {
        return ToError(StatusCodes.Status401Unauthorized, "session_expired", "The chat session has expired or is unknown.");
    }

    httpContext.Response.Headers.CacheControl = "no-store";
    var version = await orchestrator.GetSystemInstructionAsync(session, cancellationToken);
    var history = await instructionStore.ListAsync(session.Tenant.Domain, cancellationToken);
    return Results.Ok(ToAgentInstructionsResponse(version, session.Tenant, history.Count, instructionStore.HistoryLimit));
});

api.MapGet("/agent/instructions/history", async (
    HttpContext httpContext,
    IAgentSessionStore sessionStore,
    ISystemInstructionStore instructionStore,
    CancellationToken cancellationToken) =>
{
    var session = await GetInstructionSessionAsync(httpContext, sessionStore, cancellationToken);
    if (session is null)
    {
        return InstructionSessionError(httpContext);
    }

    httpContext.Response.Headers.CacheControl = "no-store";
    var history = await instructionStore.ListAsync(session.Tenant.Domain, cancellationToken);
    var items = history
        .Select(item => new AgentInstructionHistoryItemResponse(
            item.VersionId,
            item.CreatedAt,
            item.IsActive,
            item.Preview))
        .ToArray();

    return Results.Ok(new AgentInstructionHistoryResponse(items, instructionStore.HistoryLimit));
});

api.MapGet("/agent/instructions/history/{versionId}", async (
    string versionId,
    HttpContext httpContext,
    IAgentSessionStore sessionStore,
    ISystemInstructionStore instructionStore,
    CancellationToken cancellationToken) =>
{
    var session = await GetInstructionSessionAsync(httpContext, sessionStore, cancellationToken);
    if (session is null)
    {
        return InstructionSessionError(httpContext);
    }

    httpContext.Response.Headers.CacheControl = "no-store";
    try
    {
        var version = await instructionStore.GetAsync(session.Tenant.Domain, versionId, cancellationToken);
        var active = await instructionStore.GetCurrentAsync(session.Tenant.Domain, cancellationToken);
        return Results.Ok(ToAgentInstructionVersionResponse(version, session.Tenant, version.VersionId == active.VersionId));
    }
    catch (SystemInstructionVersionNotFoundException exception)
    {
        return ToError(StatusCodes.Status404NotFound, "instruction_version_not_found", exception.Message);
    }
});

api.MapPost("/agent/instructions/versions", async (
    SaveAgentInstructionsRequest request,
    HttpContext httpContext,
    IAgentSessionStore sessionStore,
    ISystemInstructionStore instructionStore,
    CancellationToken cancellationToken) =>
{
    var session = await GetInstructionSessionAsync(httpContext, sessionStore, cancellationToken);
    if (session is null)
    {
        return InstructionSessionError(httpContext);
    }

    httpContext.Response.Headers.CacheControl = "no-store";
    try
    {
        var version = await instructionStore.SaveAsync(session.Tenant.Domain, request.Template, cancellationToken);
        var history = await instructionStore.ListAsync(session.Tenant.Domain, cancellationToken);
        return Results.Ok(ToAgentInstructionsResponse(version, session.Tenant, history.Count, instructionStore.HistoryLimit));
    }
    catch (SystemInstructionValidationException exception)
    {
        return ToError(StatusCodes.Status400BadRequest, "invalid_system_instructions", exception.Message);
    }
});

api.MapPut("/agent/instructions/active", async (
    ActivateAgentInstructionsRequest request,
    HttpContext httpContext,
    IAgentSessionStore sessionStore,
    ISystemInstructionStore instructionStore,
    CancellationToken cancellationToken) =>
{
    var session = await GetInstructionSessionAsync(httpContext, sessionStore, cancellationToken);
    if (session is null)
    {
        return InstructionSessionError(httpContext);
    }

    httpContext.Response.Headers.CacheControl = "no-store";
    try
    {
        var version = await instructionStore.ActivateAsync(session.Tenant.Domain, request.VersionId, cancellationToken);
        var history = await instructionStore.ListAsync(session.Tenant.Domain, cancellationToken);
        return Results.Ok(ToAgentInstructionsResponse(version, session.Tenant, history.Count, instructionStore.HistoryLimit));
    }
    catch (SystemInstructionVersionNotFoundException exception)
    {
        return ToError(StatusCodes.Status404NotFound, "instruction_version_not_found", exception.Message);
    }
});

api.MapGet("/agent/settings", async (
    HttpContext httpContext,
    IAgentSessionStore sessionStore,
    IAgentRuntimeSettingsStore settingsStore,
    CancellationToken cancellationToken) =>
{
    var sessionId = httpContext.Request.Headers["X-Session-Id"].ToString();
    if (string.IsNullOrWhiteSpace(sessionId))
    {
        return ToError(StatusCodes.Status400BadRequest, "session_required", "The session header is required.");
    }

    httpContext.Response.Headers.CacheControl = "no-store";
    if (await sessionStore.GetAsync(sessionId, cancellationToken) is null)
    {
        return ToError(StatusCodes.Status401Unauthorized, "session_expired", "The chat session has expired or is unknown.");
    }

    return Results.Ok(ToAgentRuntimeSettingsResponse(settingsStore));
});

api.MapPut("/agent/settings", async (
    UpdateAgentRuntimeSettingsRequest request,
    HttpContext httpContext,
    IAgentSessionStore sessionStore,
    IAgentRuntimeSettingsStore settingsStore,
    CancellationToken cancellationToken) =>
{
    var sessionId = httpContext.Request.Headers["X-Session-Id"].ToString();
    if (string.IsNullOrWhiteSpace(sessionId))
    {
        return ToError(StatusCodes.Status400BadRequest, "session_required", "The session header is required.");
    }

    httpContext.Response.Headers.CacheControl = "no-store";
    if (await sessionStore.GetAsync(sessionId, cancellationToken) is null)
    {
        return ToError(StatusCodes.Status401Unauthorized, "session_expired", "The chat session has expired or is unknown.");
    }

    try
    {
        settingsStore.Update(new AgentRuntimeSettings(
            request.MaxModelSchemaPayloadBytes,
            request.MaxStreamToolPayloadBytes,
            request.StreamBufferCapacity));
        return Results.Ok(ToAgentRuntimeSettingsResponse(settingsStore));
    }
    catch (AgentRuntimeSettingsValidationException exception)
    {
        return ToError(StatusCodes.Status400BadRequest, "invalid_agent_runtime_settings", exception.Message);
    }
});

if (app.Environment.IsDevelopment())
{
    api.MapGet("/debug/access-tokens", async (
        HttpContext httpContext,
        IAgentSessionStore sessionStore,
        CancellationToken cancellationToken) =>
    {
        var remoteAddress = httpContext.Connection.RemoteIpAddress;
        if (remoteAddress is null || !System.Net.IPAddress.IsLoopback(remoteAddress))
        {
            return ToError(StatusCodes.Status404NotFound, "debug_endpoint_not_found", "The debug endpoint is only available locally.");
        }

        var sessionId = httpContext.Request.Headers["X-Session-Id"].ToString();
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return ToError(StatusCodes.Status400BadRequest, "session_required", "The session header is required.");
        }

        httpContext.Response.Headers.CacheControl = "no-store";
        var session = await sessionStore.GetAsync(sessionId, cancellationToken);
        if (session is null)
        {
            return ToError(StatusCodes.Status401Unauthorized, "session_expired", "The chat session has expired or is unknown.");
        }

        return Results.Ok(ToAccessTokenDebugResponse(session));
    });
}

api.MapPost("/chat", async (
    ChatRequest request,
    IAgentSessionStore sessionStore,
    IAgentOrchestrator orchestrator,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.Prompt))
    {
        return ToError(StatusCodes.Status400BadRequest, "prompt_required", "Enter a prompt before sending a chat request.");
    }

    if (string.IsNullOrWhiteSpace(request.ConversationId))
    {
        return ToError(StatusCodes.Status400BadRequest, "conversation_required", "Select a conversation before sending a chat request.");
    }

    var session = await sessionStore.GetAsync(request.SessionId, cancellationToken);
    if (session is null)
    {
        return ToError(StatusCodes.Status401Unauthorized, "session_expired", "The chat session has expired or is unknown.");
    }

    var conversation = session.GetConversation(request.ConversationId);
    if (conversation is null)
    {
        return ToError(StatusCodes.Status404NotFound, "conversation_not_found", "The selected conversation could not be found.");
    }

    conversation.RegisterUserPrompt(request.Prompt);

    try
    {
        var response = await orchestrator.RunAsync(session, conversation, request.Prompt, request.SkillsEnabled, cancellationToken);
        return Results.Ok(response);
    }
    catch (FoundryReasoningException exception)
    {
        return ToError(StatusCodes.Status502BadGateway, "foundry_request_failed", exception.Message);
    }
});

api.MapPost("/chat/stream", async (
    ChatRequest request,
    IAgentSessionStore sessionStore,
    IAgentOrchestrator orchestrator,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.Prompt))
    {
        httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
        await httpContext.Response.WriteAsJsonAsync(new ApiError("prompt_required", "Enter a prompt before sending a chat request."), cancellationToken);
        return;
    }

    if (string.IsNullOrWhiteSpace(request.ConversationId))
    {
        httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
        await httpContext.Response.WriteAsJsonAsync(new ApiError("conversation_required", "Select a conversation before sending a chat request."), cancellationToken);
        return;
    }

    var session = await sessionStore.GetAsync(request.SessionId, cancellationToken);
    if (session is null)
    {
        httpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await httpContext.Response.WriteAsJsonAsync(new ApiError("session_expired", "The chat session has expired or is unknown."), cancellationToken);
        return;
    }

    var conversation = session.GetConversation(request.ConversationId);
    if (conversation is null)
    {
        httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
        await httpContext.Response.WriteAsJsonAsync(new ApiError("conversation_not_found", "The selected conversation could not be found."), cancellationToken);
        return;
    }

    conversation.RegisterUserPrompt(request.Prompt);

    httpContext.Response.ContentType = "text/event-stream";
    httpContext.Response.Headers.CacheControl = "no-cache";
    httpContext.Response.Headers["X-Accel-Buffering"] = "no";

    await foreach (var evt in orchestrator.RunStreamAsync(session, conversation, request.Prompt, request.SkillsEnabled, cancellationToken))
    {
        await httpContext.Response.WriteAsync(
            $"data: {System.Text.Json.JsonSerializer.Serialize(evt, System.Text.Json.JsonSerializerOptions.Web)}\n\n",
            cancellationToken);
        await httpContext.Response.Body.FlushAsync(cancellationToken);
    }
});

api.MapPost("/auth/logout", async (LogoutRequest request, IAgentSessionStore sessionStore, CancellationToken cancellationToken) =>
{
    await sessionStore.RemoveAsync(request.SessionId, cancellationToken);
    return Results.NoContent();
});

app.Run();

static IResult ToError(int statusCode, string code, string message) =>
    Results.Json(new ApiError(code, message), statusCode: statusCode);

static async Task<AgentSessionContext?> GetInstructionSessionAsync(
    HttpContext httpContext,
    IAgentSessionStore sessionStore,
    CancellationToken cancellationToken)
{
    var sessionId = httpContext.Request.Headers["X-Session-Id"].ToString();
    if (string.IsNullOrWhiteSpace(sessionId))
    {
        return null;
    }

    return await sessionStore.GetAsync(sessionId, cancellationToken);
}

static IResult InstructionSessionError(HttpContext httpContext) =>
    string.IsNullOrWhiteSpace(httpContext.Request.Headers["X-Session-Id"].ToString())
        ? ToError(StatusCodes.Status400BadRequest, "session_required", "The session header is required.")
        : ToError(StatusCodes.Status401Unauthorized, "session_expired", "The chat session has expired or is unknown.");

static AgentInstructionsResponse ToAgentInstructionsResponse(
    SystemInstructionVersion version,
    TenantContext tenant,
    int historyCount,
    int historyLimit) =>
    new(
        version.VersionId,
        version.Template,
        SystemInstructionTemplate.Render(version.Template, tenant),
        version.CreatedAt,
        historyCount,
        historyLimit);

static AgentInstructionVersionResponse ToAgentInstructionVersionResponse(
    SystemInstructionVersion version,
    TenantContext tenant,
    bool isActive) =>
    new(
        version.VersionId,
        version.Template,
        SystemInstructionTemplate.Render(version.Template, tenant),
        version.CreatedAt,
        isActive);

static string BuildFrontendRedirect(WorkIqOptions options, AgentSessionContext? session = null, string? authError = null)
{
    var query = new Dictionary<string, string>();

    if (session is not null)
    {
        query["sessionId"] = session.SessionId;
        query["email"] = session.Email;
        query["tenantDomain"] = session.Tenant.Domain;
        query["tenantDisplayName"] = session.Tenant.DisplayName;
        query["expiresAt"] = session.ExpiresAt.ToString("O");
    }

    if (!string.IsNullOrWhiteSpace(authError))
    {
        query["authError"] = authError;
    }

    if (query.Count == 0)
    {
        return options.FrontendRedirectUri;
    }

    return $"{options.FrontendRedirectUri.TrimEnd('/')}#{BuildQueryString(query)}";
}

static string BuildQueryString(IReadOnlyDictionary<string, string> values) =>
    string.Join('&', values.Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));

static ConversationSummary ToConversationSummary(AgentConversationContext conversation) =>
    new(
        conversation.ConversationId,
        conversation.Title,
        conversation.CreatedAt,
        conversation.UpdatedAt);

static AgentRuntimeSettingsResponse ToAgentRuntimeSettingsResponse(IAgentRuntimeSettingsStore store)
{
    var current = store.Current;
    var configuredDefaults = store.ConfiguredDefaults;

    return new AgentRuntimeSettingsResponse(
        new AgentRuntimeSettingsValues(
            current.MaxModelSchemaPayloadBytes,
            current.MaxStreamToolPayloadBytes,
            current.StreamBufferCapacity),
        new AgentRuntimeSettingsValues(
            configuredDefaults.MaxModelSchemaPayloadBytes,
            configuredDefaults.MaxStreamToolPayloadBytes,
            configuredDefaults.StreamBufferCapacity),
        new AgentRuntimeSettingsLimits(
            new AgentRuntimeSettingRange(
                AgentRuntimeSettingsOptions.MinModelSchemaPayloadBytes,
                AgentRuntimeSettingsOptions.MaxModelSchemaPayloadBytesLimit),
            new AgentRuntimeSettingRange(
                AgentRuntimeSettingsOptions.MinStreamToolPayloadBytes,
                AgentRuntimeSettingsOptions.MaxStreamToolPayloadBytesLimit),
            new AgentRuntimeSettingRange(
                AgentRuntimeSettingsOptions.MinStreamBufferCapacity,
                AgentRuntimeSettingsOptions.MaxStreamBufferCapacity)),
        "Application-wide runtime override; resets to configured defaults when the backend restarts.");
}

static AccessTokenDebugResponse ToAccessTokenDebugResponse(AgentSessionContext session)
{
    var tokens = new List<AccessTokenDebugItem>();

    foreach (var server in session.Tenant.Servers.Values)
    {
        if (session.Tokens.TryGetValue(server.ServerName, out var token))
        {
            tokens.Add(new AccessTokenDebugItem(
                server.ServerName,
                server.Endpoint.ToString(),
                server.Scope,
                token.TokenType,
                token.ExpiresAt,
                token.AccessToken));
        }
    }

    if (session.Tokens.TryGetValue(MsalWorkIqTokenProvider.GraphDelegatedTokenKey, out var graphToken))
    {
        tokens.Add(new AccessTokenDebugItem(
            "Microsoft Graph",
            "https://graph.microsoft.com",
            string.Join(' ', MsalWorkIqTokenProvider.GraphScopes),
            graphToken.TokenType,
            graphToken.ExpiresAt,
            graphToken.AccessToken));
    }

    return new AccessTokenDebugResponse(tokens);
}

public partial class Program;
