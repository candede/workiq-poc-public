# Validate, Package, Publish, and Maintain

Use this sub-skill when the user wants to validate a project, build a package, publish it, manage collaborators, or clean up lifecycle artifacts.

## Recommended Order

1. Validate.
2. Package.
3. Install, update, or publish.
4. Inspect launch info or collaborator state if needed.
5. Uninstall only when the user explicitly wants cleanup.

## Core Commands

```bash
atk validate --env dev -i false
atk package --env dev -i false
atk install --file-path ./appPackage/build/appPackage.dev.zip -i false
atk update --env dev -i false
atk publish --env dev -i false
```

## Collaboration and Access

```bash
atk collaborator status --env dev
atk collaborator grant --env dev --email someone@example.com -i false
```

## Project Maintenance

```bash
atk upgrade -i false
atk launchinfo --manifest-id <manifest-id>
atk launchinfo --title-id <title-id>
atk uninstall --mode env --env dev -i false
```

## Working Rules

- Use `atk validate` before packaging or publishing.
- If package paths or flags differ for the installed CLI version, check `atk package -h`, `atk install -h`, or `atk publish -h`.
- Prefer environment-scoped operations over manual file editing when the CLI supports the task.
