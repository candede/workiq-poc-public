# Local Development Setup

Use this guide to run the WorkIQ web app locally for testing. The app consists of a .NET backend on `http://localhost:5027` and a React/Vite frontend on `http://localhost:5173`.

The backend uses your Microsoft Entra ID tenant's OAuth application to sign in users, Microsoft Foundry for model inference, and a WorkIQ MCP endpoint for Microsoft 365 tools. A successful local test therefore requires access to all three services.

## 1. Install prerequisites

Install the following before starting:

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- A current Node.js LTS release supported by Vite 8, including npm
- Azure CLI, when using `DefaultAzureCredential` for Foundry authentication
- Access to the Entra tenant, Foundry project, model deployment, and WorkIQ MCP service used for testing

From the repository root, confirm that the required runtimes are available:

```bash
dotnet --version
node --version
npm --version
```

## 2. Gather the configuration values

Before configuring the app, obtain these values from the environment you are allowed to test against:

| Value                                              | Where it is used                                          |
| -------------------------------------------------- | --------------------------------------------------------- |
| Tenant domain, for example `contoso.com`           | Selects the tenant profile for a signed-in email address. |
| Tenant ID and display name                         | Entra sign-in and the UI.                                 |
| WorkIQ app client ID and client secret             | The confidential OAuth client used for browser sign-in.   |
| WorkIQ MCP endpoint and delegated scope            | Connects the agent to WorkIQ.                             |
| Foundry project endpoint and model deployment name | Creates the Foundry agent.                                |

For the WorkIQ application registration, add this exact **Web** redirect URI:

```text
http://localhost:5027/api/auth/callback
```

The application also needs delegated Microsoft Graph permissions for `Calendars.Read` and `Files.ReadWrite`, plus the delegated permission represented by the configured WorkIQ scope. Grant consent when your tenant policy requires it.

For Foundry, the identity used locally must be authorized to use the configured project and model deployment. The recommended local option is Azure CLI sign-in; a service-principal fallback is described below.

## 3. Create your ignored local configuration file

The checked-in settings files contain placeholders only. Create a local copy that defines the actual tenant domain; this file is ignored by Git.

```bash
cp backend/WorkIqAgentBackend/appsettings.Development.example.json \
	backend/WorkIqAgentBackend/appsettings.Development.json
```

Open `backend/WorkIqAgentBackend/appsettings.Development.json` and replace every placeholder. The important part is to replace the object key `<tenant-domain>` with the domain users will enter on the sign-in screen. For example:

```json
{
  "Foundry": {
    "ProjectEndpoint": "https://<your-foundry-resource>.services.ai.azure.com/api/projects/<your-project>",
    "ModelDeploymentName": "<your-model-deployment>",
    "Authentication": {
      "TenantId": "",
      "ClientId": "",
      "ClientSecret": ""
    }
  },
  "WorkIq": {
    "Unified": {
      "Endpoint": "https://<your-workiq-host>/mcp",
      "Scope": "<your-workiq-scope>"
    }
  },
  "MultiTenantConfig": {
    "contoso.com": {
      "DisplayName": "Contoso",
      "TenantId": "<tenant-id>",
      "ClientId": "<workiq-client-id>",
      "ClientSecret": "<workiq-client-secret>"
    }
  }
}
```

Do not commit this copied file or put real secrets in any checked-in configuration file.

## 4. Store secrets outside the file

The copied configuration file is convenient for local, non-secret settings. Store the WorkIQ client secret in .NET user secrets so it does not remain in the local JSON file:

```bash
dotnet user-secrets set "MultiTenantConfig:contoso.com:ClientSecret" "<workiq-client-secret>" \
	--project backend/WorkIqAgentBackend
```

Replace `contoso.com` with the exact domain key created in step 3. User secrets override the local JSON value at runtime. You can store the other sensitive or environment-specific values this way as well:

```bash
dotnet user-secrets set "MultiTenantConfig:contoso.com:ClientId" "<workiq-client-id>" --project backend/WorkIqAgentBackend
dotnet user-secrets set "WorkIq:Unified:Endpoint" "<workiq-mcp-endpoint>" --project backend/WorkIqAgentBackend
dotnet user-secrets set "WorkIq:Unified:Scope" "<workiq-scope>" --project backend/WorkIqAgentBackend
dotnet user-secrets set "Foundry:ProjectEndpoint" "<foundry-project-endpoint>" --project backend/WorkIqAgentBackend
dotnet user-secrets set "Foundry:ModelDeploymentName" "<foundry-model-deployment-name>" --project backend/WorkIqAgentBackend
```

### Foundry authentication

For the normal local development path, sign in with Azure CLI using an identity that has access to the Foundry project:

```bash
az login --tenant <foundry-tenant-id>
```

If your environment requires a service principal instead, set all three of these user-secret values. Do not set a client secret in a shell profile or commit it to the repository.

```bash
dotnet user-secrets set "Foundry:Authentication:TenantId" "<foundry-tenant-id>" --project backend/WorkIqAgentBackend
dotnet user-secrets set "Foundry:Authentication:ClientId" "<foundry-client-id>" --project backend/WorkIqAgentBackend
dotnet user-secrets set "Foundry:Authentication:ClientSecret" "<foundry-client-secret>" --project backend/WorkIqAgentBackend
```

## 5. Restore dependencies and verify the backend

From the repository root, restore the .NET dependencies and run the unit tests:

```bash
dotnet restore WorkIqAgent.slnx
dotnet test WorkIqAgent.slnx
```

Install the frontend dependencies from its lockfile, then run linting and a production build:

```bash
cd frontend
npm ci
npm run lint
npm run build
cd ..
```

## 6. Start the backend

In the first terminal, from the repository root, start the backend:

```bash
dotnet run --project backend/WorkIqAgentBackend
```

Wait for the startup output to report `http://localhost:5027`. Confirm the API is running in a second terminal:

```bash
curl http://localhost:5027/api/health
```

Expected result:

```json
{ "status": "ok" }
```

Keep the backend terminal running for the rest of the test.

## 7. Start the frontend

In a separate terminal:

```bash
cd frontend
npm run dev
```

Open the URL printed by Vite, normally `http://localhost:5173`.

The frontend uses `http://localhost:5027` by default. Set `VITE_API_BASE_URL` only when the backend is running at a different origin:

```bash
VITE_API_BASE_URL=http://localhost:5027 npm run dev
```

## 8. Perform a first end-to-end test

1. Open the frontend in a browser.
2. Enter an email address whose domain exactly matches the `MultiTenantConfig` key from step 3.
3. Complete the Entra ID sign-in and consent flow.
4. Confirm that the browser returns to the frontend and a chat session opens.
5. Send a small read-only request that the configured WorkIQ scope permits.
6. Sign out and repeat the sign-in once to verify a new session can be created.

## Troubleshooting

| Symptom                                     | Check                                                                                                                                                                                                                             |
| ------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| The frontend cannot reach the backend       | Confirm both processes are running at the default ports. Use `curl http://localhost:5027/api/health`; when changing the backend origin, set `VITE_API_BASE_URL` to the same origin.                                               |
| The sign-in page says the tenant is unknown | The email domain must exactly match the `MultiTenantConfig` key in `appsettings.Development.json`.                                                                                                                                |
| Entra reports a redirect URI mismatch       | Ensure the app registration has `http://localhost:5027/api/auth/callback` as a Web redirect URI and restart the backend after correcting local configuration.                                                                     |
| Sign-in reports missing OAuth settings      | Verify the tenant profile has non-empty `TenantId`, `ClientId`, and `ClientSecret`; confirm the user-secret domain key exactly matches the JSON domain key.                                                                       |
| Foundry requests fail                       | Run `az login --tenant <foundry-tenant-id>` again and verify that identity has access to the configured project and deployment. For service-principal authentication, verify all three `Foundry:Authentication:*` values are set. |
| WorkIQ token acquisition fails              | Confirm the MCP endpoint and scope, the WorkIQ app registration's delegated permission, and tenant consent.                                                                                                                       |
| A port is already in use                    | Stop the process using port `5027` or `5173`, or change the launch/profile and frontend API URL together.                                                                                                                         |

## Local configuration hygiene

- `appsettings.Development.json`, `.env` files, generated build output, and runtime instruction history are ignored by Git.
- Use .NET user secrets or your organization’s approved local secret store for secrets.
- Before creating a pull request, run `git status --ignored` and confirm that no local configuration or generated artifact was force-added.
