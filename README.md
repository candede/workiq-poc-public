# WorkIQ Agentic M365 POC

This repository contains a proof-of-concept multi-tenant agentic web app for routing natural-language M365 requests through the WorkIQ MCP server.

## Architecture

- `frontend`: Vite + React thin client for email capture and chat.
- `backend/WorkIqAgentBackend`: .NET 10 Minimal API orchestrator for tenant routing, WorkIQ OAuth, Microsoft Agent Framework MCP tool wiring, and agent execution.
- `backend/WorkIqAgentBackend.Tests`: unit tests for routing and isolation behavior.

The frontend receives only a session id and safe display metadata. Foundry settings, WorkIQ credentials, tenant ids, bearer tokens, scopes, and MCP endpoints remain backend-only.

The Foundry model identity is separate from the WorkIQ tenant identities. WorkIQ uses delegated user tokens acquired through an authorization-code browser sign-in, while the global LLM configuration lives under `Foundry`.

## Local Run

Backend:

```bash
dotnet restore WorkIqAgent.slnx
dotnet run --project backend/WorkIqAgentBackend
```

Frontend:

```bash
cd frontend
npm install
npm run dev
```

The backend listens on `http://localhost:5027` by default. The frontend uses that API unless `VITE_API_BASE_URL` is set. Local CORS allows `http://localhost:5173` and `http://127.0.0.1:5173`.

## Agent Runtime Safeguards

The `AgentRuntime` section in [backend/WorkIqAgentBackend/appsettings.json](backend/WorkIqAgentBackend/appsettings.json) defines startup defaults for safeguards added after oversized `get_schema` responses exhausted model context and made the browser transcript sluggish:

| Setting                      |   Default |  Valid range | Purpose                                                                                                                                                                              |
| ---------------------------- | --------: | -----------: | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `MaxModelSchemaPayloadBytes` |    48 KiB |  4 KiB-1 MiB | Caps the UTF-8 JSON returned from `get_schema` to the model. Oversized schemas become a bounded preview with an instruction to continue instead of requesting the same schema again. |
| `MaxStreamToolPayloadBytes`  |    16 KiB |    1-256 KiB | Caps each tool argument/result diagnostic sent over the browser stream. It does not further reduce the model-facing result.                                                          |
| `StreamBufferCapacity`       | 32 events | 1-256 events | Bounds pending server-sent events so a slow browser applies backpressure instead of growing backend memory.                                                                          |

Signed-in users can inspect and update these values from **Settings > Runtime safeguards**. The same operations are available through authenticated `GET /api/agent/settings` and `PUT /api/agent/settings` requests using the `X-Session-Id` header. Updates are application-wide runtime overrides used by subsequent agent requests; they do not modify `appsettings.json` and reset to configured defaults when the backend restarts. Use **Restore configured** in the dialog to stage the startup defaults, then save them as the current runtime values.

## WorkIQ Credentials

Provide tenant app secrets through user secrets or environment variables. Do not commit real secrets to `appsettings.json`. See [LOCAL_DEVELOPMENT_SETUP.md](LOCAL_DEVELOPMENT_SETUP.md) for generic setup commands and the ignored local configuration pattern.

In this app, `appsettings.json` does not contain a `${...}`-style secret reference. ASP.NET Core configuration merges sources by key. That means the keys in [backend/WorkIqAgentBackend/appsettings.json](backend/WorkIqAgentBackend/appsettings.json) are declared with blank values, and user secrets override those same keys at runtime:

```bash
dotnet user-secrets set "MultiTenantConfig:tenantA.com:ClientId" "<client-id>" --project backend/WorkIqAgentBackend
dotnet user-secrets set "MultiTenantConfig:tenantA.com:ClientSecret" "<client-secret>" --project backend/WorkIqAgentBackend
```

For environment-based configuration, the backend now also supports friendly variable names derived from the tenant domain:

```bash
export WORKIQ__TENANTA_COM__CLIENT_ID="<client-id>"
export WORKIQ__TENANTA_COM__CLIENT_SECRET="<client-secret>"
export WORKIQ__TENANTB_NET__CLIENT_ID="<client-id>"
export WORKIQ__TENANTB_NET__CLIENT_SECRET="<client-secret>"
```

These environment variables override the placeholder values from `appsettings.json` and are useful for non-local or containerized runs.

The Work IQ MCP server is configured under `WorkIq:Unified`:

```json
"WorkIq": {
	"Unified": {
		"ServerName": "mcp_WorkIqUnified",
		"Endpoint": "<workiq-mcp-endpoint>",
		"Scope": "<workiq-scope>"
	}
}
```

For environment-based configuration, use:

```bash
export WORKIQ_MCP_ENDPOINT="<workiq-mcp-endpoint>"
export WORKIQ_SCOPE="<workiq-scope>"
```

The client app registration must have the delegated permission required by the configured WorkIQ scope. Grant admin consent where tenant policy requires it. Sign-in fails when the WorkIQ token cannot be acquired.

The WorkIQ app registration must include this Web redirect URI for local .NET development:

```text
http://localhost:5027/api/auth/callback
```

At sign-in, the React app navigates to the backend `/api/auth/login` endpoint. The backend redirects the browser to Entra ID, exchanges the authorization code on `/api/auth/callback`, and then uses the cached user account to acquire a delegated token for the Work IQ MCP scope. The client app registration must also have the Microsoft Graph delegated permissions `Calendars.Read` and `Files.ReadWrite`. The resulting Graph token supports calendar attachment reads and direct user-authorized OneDrive or SharePoint file saves. Existing users must sign in again and grant consent after `Files.ReadWrite` is added.

After sign-in, the backend registers the `mcp_WorkIqUnified` server with Microsoft Agent Framework using `FoundryAITool.CreateMcpTool(...)`. The agent relies on the tools returned by the hosted endpoint, including `ask`, `list_agents`, `search_paths`, `get_schema`, `fetch`, `create_entity`, `update_entity`, `delete_entity`, `call_function`, and `do_action`.

The agent also receives a local read-only `get_event_attachments` tool backed by Microsoft Graph. It accepts either an event id returned by the calendar MCP tools or a full `https://graph.microsoft.com/v1.0/me/events/.../attachments` URL, calls `/me/events/{event-id}/attachments`, and returns attachment metadata such as id, name, content type, size, inline flag, and modified time. It intentionally omits `contentBytes` so large attachment payloads are not pushed into model context.

For OneDrive and SharePoint saves, the agent receives a local `save_microsoft_365_file` tool. It uses the delegated Graph token to write directly to `/me/drive` or a resolved SharePoint drive, without relying on a WorkIQ upload-session action. The tool creates valid Open XML `.docx` packages from generated text, writes UTF-8 text files exactly, decodes existing base64 binary content to its original bytes, limits generated or decoded content to 10 MiB, and reports completed drive item metadata.

## System Instruction History

The system instruction panel edits the active Markdown template and keeps an independent history for each tenant. `SystemInstructions/default.md` is the checked-in seed. On first access, the backend copies that seed into the tenant's runtime history under `data/system-instructions`; subsequent saves create immutable versions and make the new version active. Activating an older version changes only the active pointer and does not create another history item.

The template supports `{{tenantDomain}}` and `{{tenantDisplayName}}`, which are rendered from the authenticated server-side tenant context before each agent is created. Save always creates a new history item, even when the text is unchanged. The backend retains the newest 50 versions per tenant.

```json
"SystemInstructions": {
	"SeedTemplatePath": "SystemInstructions/default.md",
	"RuntimeDirectory": "data/system-instructions",
	"HistoryLimit": 50,
	"MaxTemplateBytes": 131072
}
```

For this POC, any signed-in user can edit instructions for their own tenant. Runtime history is ignored by Git and is suitable for one writable backend instance. An App Service or Container Apps deployment must mount persistent storage to retain history across replacements. Multiple backend instances require a shared transactional store and production authorization before this feature is used beyond the POC.

## Verification

```bash
dotnet build WorkIqAgent.slnx
dotnet test WorkIqAgent.slnx
cd frontend && npm run build
```

## Foundry Configuration

The backend uses Microsoft Agent Framework for Foundry model interaction and MCP tool invocation. `AIProjectClient.AsAIAgent(...)` owns the Foundry Responses API agent construction, `FoundryAITool.CreateMcpTool(...)` owns the MCP tool definitions, and MAF OpenTelemetry middleware wraps each agent run. The app keeps custom code only for tenant routing, delegated WorkIQ OAuth, session storage, and credential selection.

This tenant has API keys disabled, so Foundry access uses Azure Identity credentials only. By default, the backend uses `DefaultAzureCredential`, which works with Azure CLI/Visual Studio developer auth locally and managed identity in Azure hosting. If `Foundry:Authentication:ClientSecret` is supplied, the backend uses that explicit service principal instead.

```json
"Foundry": {
	"ProjectEndpoint": "<foundry-project-endpoint>",
	"ModelDeploymentName": "<foundry-model-deployment-name>",
	"Authentication": {
		"TenantId": "",
		"ClientId": "",
		"ClientSecret": ""
	}
}
```

For local development, run `az login --tenant <foundry-tenant-id>` or set the standard Azure Identity environment variables (`AZURE_TENANT_ID`, `AZURE_CLIENT_ID`, `AZURE_CLIENT_SECRET`). For managed identity in Azure, leave `ClientSecret` blank and set `ClientId` only when using a user-assigned managed identity.

Do not commit a real service principal secret. If you need the explicit service-principal fallback, supply it through user secrets or environment variables instead:

```bash
dotnet user-secrets set "Foundry:Authentication:TenantId" "<foundry-tenant-id>" --project backend/WorkIqAgentBackend
dotnet user-secrets set "Foundry:Authentication:ClientId" "<foundry-client-id>" --project backend/WorkIqAgentBackend
dotnet user-secrets set "Foundry:Authentication:ClientSecret" "<foundry-client-secret>" --project backend/WorkIqAgentBackend
```

For local compatibility, existing `Foundry:ClientId` and `Foundry:ClientSecret` service-principal secrets are also accepted when the nested `Foundry:Authentication:*` keys are blank.

```bash
export FOUNDRY__AUTH__TENANT_ID="<foundry-tenant-id>"
export FOUNDRY__AUTH__CLIENT_ID="<foundry-client-id>"
export FOUNDRY__AUTH__CLIENT_SECRET="<foundry-client-secret>"
```

Optional Foundry environment overrides are also supported for the endpoint and deployment name:

```bash
export FOUNDRY__PROJECT_ENDPOINT="<foundry-project-endpoint>"
export FOUNDRY__MODEL_DEPLOYMENT_NAME="<foundry-model-deployment-name>"
```

There is no API-key path and no app-owned raw Foundry request body.

## WorkIQ Permission Troubleshooting

If WorkIQ returns `403 Forbidden` with `Access denied: Scope 'Tools.ListInvoke.All' is not present in the request`, confirm that the current session was created through the browser sign-in flow. Tokens created by the retired `/api/auth/start` email-only endpoint are app-only and cannot contain delegated WorkIQ scopes. Sign out, sign in again through the frontend, and verify the app registration includes `http://localhost:5027/api/auth/callback` as a Web redirect URI.

If the post-sign-in selector disables `Unified Work IQ`, sign-in succeeded but the backend could not acquire the unified delegated token. Verify the app registration has the permission required by the configured scope, admin consent has been granted, and the tenant is enabled for the configured endpoint.
