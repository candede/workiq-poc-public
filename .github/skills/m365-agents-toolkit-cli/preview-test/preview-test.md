# Preview and Test

Use this sub-skill when the user wants to run or validate an Agents Toolkit project in Teams, Outlook, or the Microsoft 365 app.

## Preferred Path

Use `atk preview` as the default test workflow for current Agents Toolkit projects.

```bash
atk preview --env local
atk preview --env local --m365-host teams
atk preview --env local --m365-host outlook
atk preview --env dev --m365-host office
```

## Preview Rules

- Read the project YAML and environment files before previewing.
- If the command needs current syntax, run `atk preview -h`.
- Treat preview as a long-running command and wait for the ready signal or launched URL.
- If the local service is already running, prefer `--open-only true` or the current equivalent shown by `atk preview -h`.

## Local vs Hosted Preview

- Use `--env local` for local development.
- Use a named environment such as `dev` when the project is already provisioned and deployed remotely.
- Use `--m365-host` to choose the host explicitly when the user cares about a specific surface.

## When Preview Is Not Enough

- Use `atk validate --env <env>` for manifest and packaging checks.
- Use `atk package` and `atk install` when the user wants a packaged artifact or an installable build.

## Agents Playground

Agents Playground can still be useful for direct bot endpoint debugging, but it is not the primary workflow in this skill. Use it only when the user explicitly wants a sandboxed endpoint test outside Microsoft 365 hosts.
