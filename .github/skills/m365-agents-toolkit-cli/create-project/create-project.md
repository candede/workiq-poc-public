# Create or Extend a Project

Use this sub-skill when the user wants to scaffold a new Agents Toolkit project or add capabilities to an existing one.

## Selection Rules

- If the user wants a Copilot extension with no custom backend, start with `declarative-agent`.
- If the user wants custom code, tools, or orchestration with the Microsoft 365 Agents SDK, use `basic-custom-engine-agent`.
- If the user wants a Teams-first conversational app, use `teams-agent` or another Teams capability.
- If the user is unsure, run `atk list templates` or `atk list samples` first.

## New Project Commands

```bash
atk list templates
atk list samples
```

```bash
# Declarative agent
atk new -c declarative-agent -n my-agent -i false

# Custom engine agent
atk new -c basic-custom-engine-agent -l typescript -n my-agent -i false

# Teams agent
atk new -c teams-agent -l typescript -n my-agent -i false

# Declarative agent with an existing OpenAPI description
atk new -c declarative-agent-action-from-existing-api -n my-agent -a ./openapi.yaml -o "GET /items" -i false

# Create from sample
atk new sample <sample-id>
```

## Extend an Existing Project

Use `atk add` when the project already exists and only needs a capability added or updated.

```bash
atk add action -i false
atk add auth-config -i false
atk add capability -i false
atk add spfx-web-part -i false
```

If exact parameters are unclear, run `atk add -h` or the specific subcommand help.

## After Scaffolding

1. Read `m365agents.yml` and `m365agents.local.yml` if present.
2. Inspect `appPackage/manifest.json` and any generated agent definition files.
3. Move to [../preview-test/preview-test.md](../preview-test/preview-test.md) for host-integrated testing.
