# Command Map

Use this file as a quick routing reference for common `atk` tasks.

## Create and Extend

```bash
atk list templates
atk list samples
atk new -h
atk add -h
```

## Accounts and Environments

```bash
atk doctor
atk auth list
atk auth login m365
atk auth login azure
atk env list
atk env add <new-env> --env <source-env>
atk env reset --env <env> -i false
```

## Preview and Lifecycle

```bash
atk preview -h
atk provision -h
atk deploy -h
atk validate -h
atk package -h
atk publish -h
```

## Distribution and Maintenance

```bash
atk install -h
atk update -h
atk collaborator -h
atk launchinfo -h
atk upgrade -h
atk uninstall -h
```

## Guidance

When exact flags matter, use the command help for the installed CLI version instead of relying on copied examples.
