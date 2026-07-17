# Provision and Deploy

Use this sub-skill when the user wants to create environments, provision resources, or deploy an Agents Toolkit project.

## Before Running Lifecycle Commands

1. Confirm prerequisites with `atk doctor`.
2. Check current sign-in state with `atk auth list`.
3. Log in only if required for the target environment.

```bash
atk doctor
atk auth list
atk auth login m365
atk auth login azure
```

## Common Flows

```bash
# Local lifecycle
atk provision --env local -i false
atk deploy --env local -i false

# Remote lifecycle
atk provision --env dev -i false
atk deploy --env dev -i false
```

If the project uses a non-default YAML file, use the current config-file option shown by `atk provision -h` or `atk deploy -h`.

## Environment Management

```bash
atk env list
atk env add staging --env dev
atk env reset --env dev -i false
```

## Working Rules

- Read `m365agents.yml`, `m365agents.local.yml`, and the target `.env*` files before provisioning or deploying.
- Re-read environment files after provisioning because resource identifiers and runtime settings may change.
- Wait for each lifecycle command to finish before starting the next one.
- If provisioning fails, move to [../troubleshoot/troubleshoot.md](../troubleshoot/troubleshoot.md) before retrying.
