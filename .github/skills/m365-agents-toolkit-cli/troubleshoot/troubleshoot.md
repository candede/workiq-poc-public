# Troubleshoot

Use this sub-skill when `atk` commands fail, preview does not launch correctly, or the project state is unclear.

## First Checks

```bash
atk --version
atk doctor
atk auth list
```

Then inspect the files that usually control the failure:

- `m365agents.yml`
- `m365agents.local.yml`
- `appPackage/manifest.json`
- `env/.env.<env>` and `env/.env.<env>.user`

## Troubleshooting Order

1. Reproduce the failure with the smallest command possible.
2. Run the relevant `atk <command> -h` to confirm current parameters.
3. Validate the project with `atk validate --env <env>` when the failure may be manifest or config related.
4. Check account state and environment selection.
5. If the project was created with an older toolkit version, try `atk upgrade -i false`.

## Common Failure Patterns

- Missing or wrong environment values: inspect the target `.env*` files referenced by the YAML.
- Auth mismatch: compare the intended environment with `atk auth list` output.
- Preview launch problems: verify the preview environment, run command, and logs before changing code.
- Provision or deploy failures: fix configuration or auth first, then retry the same command.
- Packaging or publish failures: run `atk validate` before retrying the release step.

## Recovery Rule

Do not guess hidden CLI parameters. If syntax is uncertain, use the current command help and adapt to that version of the CLI.
