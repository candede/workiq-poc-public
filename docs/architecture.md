# Architecture

## Tiers

1. Frontend: Vite + React. Captures email and chat prompts, stores only the session id, and renders responses.
2. Backend API: .NET 10 Minimal API. Owns tenant routing, WorkIQ OAuth, session state, and Microsoft Agent Framework agent construction.
3. External services: Microsoft Foundry for reasoning and the WorkIQ MCP server for M365 tools.

## Request Flow

1. The user enters an email address.
2. The backend extracts and normalizes the domain.
3. The domain selects one tenant profile from `MultiTenantConfig`.
4. The backend redirects the browser to Entra ID using the tenant app registration and a short-lived state value.
5. The callback exchanges the authorization code, recovers the signed-in user account, and acquires a delegated WorkIQ token plus a Microsoft Graph token with `Calendars.Read` and `Files.ReadWrite`.
6. The backend registers the configured WorkIQ MCP endpoint for the resolved tenant session.
7. The backend stores a short-lived in-memory session and redirects React with only safe session metadata.
8. Chat requests use the session id to recover tenant context and the cached delegated token.
9. The backend loads the tenant's active immutable system instruction version from local storage and renders the tenant-domain and display-name template tokens.
10. The backend creates an `AIProjectClient` for the configured project endpoint and builds a Microsoft Agent Framework agent with `AIProjectClient.AsAIAgent(...)`.
11. The backend attaches the WorkIQ server to the agent with `FoundryAITool.CreateMcpTool(...)`, passing the configured endpoint and delegated user token.
12. The backend also attaches local `get_event_attachments` and `save_microsoft_365_file` function tools. The first reads Microsoft Graph `/me/events/{event-id}/attachments` metadata; the second writes valid DOCX, UTF-8, or decoded binary content directly to OneDrive or SharePoint through Microsoft Graph.
13. Microsoft Agent Framework owns Foundry Responses API calls, model turns, MCP tool exposure, MCP tool invocation, and local function invocation.
14. The backend returns the grounded agent response to React.

## Instruction Persistence

- `SystemInstructions/default.md` is the checked-in initial template and is copied to build and publish output.
- Runtime versions are immutable Markdown files grouped by a server-derived tenant key. The active version is selected through an atomically replaced pointer file.
- A save creates and activates a version with a UTC change time. Activation of an existing version does not create a duplicate.
- In-process per-tenant locks serialize writes, and retention removes versions beyond the newest 50.
- The current POC authorizes any valid session to mutate instructions for that session's tenant. Tenant scope is never accepted from the browser.

## Security Boundary

- React never receives WorkIQ client secrets, tenant ids, bearer tokens, the MCP endpoint, scope, or Foundry configuration.
- Foundry uses Azure Identity credentials; API-key auth is intentionally unsupported for this tenant.
- Unknown tenant errors do not list enabled domains.
- Secrets should be supplied through user secrets, environment variables, or a production secret store.
- The POC uses `IMemoryCache`; production should use distributed session state with encryption and audit logging.
- Local instruction history assumes one writable backend instance and a durable filesystem. It is not a multi-instance coordination mechanism.

## Production Follow-Ups

- Replace JSON tenant configuration with an administrable tenant registry.
- Replace local in-memory OAuth state and session storage with production-grade distributed storage.
- Replace local instruction history with shared transactional storage and add administrator authorization and audit attribution.
- Add durable audit trails for agent runs and tool calls surfaced by Microsoft Agent Framework.
- Add deployment IaC and managed identity integration.
