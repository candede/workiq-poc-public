---
name: m365-agents-toolkit-cli
description: "Use for Microsoft 365 Agents Toolkit CLI (`atk`) workflows in new Microsoft 365 Agents SDK, Copilot agent, and Teams app projects. Triggers: `atk new`, `atk add`, `atk preview`, `atk provision`, `atk deploy`, `atk validate`, `atk package`, `atk publish`, `atk env`, `atk collaborator`, `atk install`, `atk update`, `atk upgrade`, `atk uninstall`, `m365agents.yml`, `m365agents.local.yml`, scaffold agent, preview app, deploy Microsoft 365 agent, package or publish app, troubleshoot Agents Toolkit CLI. Do not use for legacy TeamsFx guidance or general web apps." 
---

# Microsoft 365 Agents Toolkit CLI

Use this skill for modern Microsoft 365 Agents Toolkit CLI projects.

## AI Behavior Guidelines

1. Start from the project files.
   - If `m365agents.yml` or `m365agents.local.yml` exists, treat the folder as an Agents Toolkit project.
   - Read the active YAML, `appPackage/manifest.json`, and relevant `.env*` files before asking the user for values.

2. Prefer the smallest workflow that fits the request.
   - Create or extend with `atk new`, `atk new sample`, or `atk add`.
   - Use `atk preview` for host-integrated testing.
   - Use `atk validate` before packaging, install, or publish steps.
   - Use `atk provision`, `atk deploy`, and `atk publish` only when the task requires those lifecycle stages.

3. Use current CLI syntax instead of memory.
   - Run `atk <command> -h` when parameters are uncertain.
   - Prefer `-i false` for automation unless the user explicitly wants an interactive flow.

4. Never invent tenant values, secrets, endpoints, or IDs.
   - Reuse values already present in the project or session.
   - Ask only for missing required values.

5. Treat preview and local services as long-running.
   - `atk preview` or local dev commands may keep the terminal running.
   - Verify readiness from logs or the reported URL before moving on.

6. Validate before release operations.
   - Use `atk validate` before `atk package`, `atk install`, `atk update`, or `atk publish`.

## Workflow Routing

| User Intent | Sub-Skill |
|---|---|
| Create a new project or add a capability | [create-project/create-project.md](create-project/create-project.md) |
| Preview and test in Microsoft 365 hosts | [preview-test/preview-test.md](preview-test/preview-test.md) |
| Provision environments and deploy code | [provision-deploy/provision-deploy.md](provision-deploy/provision-deploy.md) |
| Validate, package, install, publish, or maintain a project | [release-lifecycle/release-lifecycle.md](release-lifecycle/release-lifecycle.md) |
| Diagnose CLI, config, preview, or deploy failures | [troubleshoot/troubleshoot.md](troubleshoot/troubleshoot.md) |

## Shared References

- [toolkit/project-files.md](toolkit/project-files.md) - project structure, config files, and environment resolution
- [toolkit/commands.md](toolkit/commands.md) - concise command map for common `atk` tasks

## Project Context Resolution

### Step 1: Detect the project

If `m365agents.yml` or `m365agents.local.yml` exists in the working folder, treat it as an Agents Toolkit project.

### Step 2: Resolve configuration

Read the active YAML file, app manifest, and referenced `.env*` files before asking the user for any configuration value.

### Step 3: Ask only for missing inputs

Only request values that are both required for the task and absent from the project or current session.
