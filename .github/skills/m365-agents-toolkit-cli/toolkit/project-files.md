# Project Files and Context Resolution

Use this reference to decide which files to inspect before running Agents Toolkit commands.

## Core Files

| File | Purpose |
|---|---|
| `m365agents.yml` | Main lifecycle configuration for provision, deploy, and publish workflows |
| `m365agents.local.yml` | Local lifecycle configuration |
| `appPackage/manifest.json` | App manifest and capability metadata |
| `appPackage/declarativeAgent.json` | Declarative agent definition when the project includes one |
| `env/.env.<name>` | Environment values for a named environment |
| `env/.env.<name>.user` | User-specific environment values |

## Optional Files

| File | Purpose |
|---|---|
| `m365agents.playground.yml` | Playground-specific lifecycle configuration when the project includes it |
| `appPackage/build/` | Generated package output |

## Resolution Rules

1. Detect whether the task is local or environment-specific.
2. Read the matching YAML file first.
3. Resolve any referenced values from the relevant `.env*` files.
4. Read the manifest or agent definition only when the task touches capability, packaging, preview, install, or publish behavior.
5. Ask the user only for values that are truly absent from project files and required for the requested command.
