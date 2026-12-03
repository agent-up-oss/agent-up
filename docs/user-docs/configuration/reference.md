---
title: Reference
---

# agent-up.json Reference

<DocWhat>
Reference is the JSON field contract for `agent-up.json`. Property names match the form Agent-Up examples use.
</DocWhat>

Property names are shown in the JSON form Agent-Up examples use. Existing configurations that omit newly added optional properties remain valid.

## Root Object

| Property | Type | Required | Default | Description |
|---|---:|---:|---:|---|
| `name` | string | Yes | none | Human-readable project name shown for a new workspace. Starting a workspace that already has a name keeps that name. |
| `display` | [Display](#display-object) | No | derived workspace visuals | Optional Desktop-only workspace list label overrides. |
| `applications` | array of [Application](#application-object) | No | `[]` | Legacy local process applications launched directly from executable-plus-arguments commands. |
| `desktopApplications` | array of [Desktop Application](#desktop-application-object) | No | `[]` | Linux graphical applications hosted on Server-owned virtual displays and streamed to Desktop and Mobile. |
| `services` | array of [Docker Service](#docker-service-object) | No | `[]` | Legacy Docker service definitions. |
| `dotnet` | array of [.NET Application](#net-application-object) | No | `[]` | .NET applications hosted by the enabled `dotnet` runtime module. |
| `docker` | array of [Docker Capability](#docker-capability-object) | No | `[]` | Docker containers hosted by the enabled `docker` runtime module. |
| *(enabled runtime id)* | array of objects | No | omitted | Any other enabled runtime-kind module id may appear as a root array. Extra keys must match that module's schema. |
| `epicManager` | [Epic Manager](#epic-manager-object) | No | no external access | External domains an epic manager may reach, such as a staging deployment. Read from the committed branch. |
| `prompts` | [Prompts](#prompts-object) | No | default Agent-Up guidance | Optional repository-specific guidance for AI agents. |
| `commits` | [Commits](#commits-object) | No | legacy local queue | Optional `enabled` Server proposal queue, plus legacy local-queue test commands. |
| `verification` | [Verification](#verification-object) | No | unset (no required checks) | Path-rule check selection and receipts for `agent-up verify` and `/mcp/verification`. |
| `coverage` | [Coverage](#coverage-object) | No | unset | Patch and slice coverage floors consumed after test checks write Cobertura reports. |

## Display Object

Used at the root to make Desktop workspace list entries more expressive. These values only affect Desktop visuals; repository path, worktree path, Git branch detection, commit identity, audit identity, and process working directories still come from the real workspace.

| Property | Type | Required | Default | Description |
|---|---:|---:|---:|---|
| `name` | string | No | root `name` | Workspace list title override. |
| `branch` | string | No | detected Git branch or `not on a git branch` | Workspace list subtitle override. |

## Epic Manager Object

Used at the root to let an epic manager check the deployed default branch, such as a staging environment behind a cluster ingress. Only an epic manager reaches these domains; every other team member stays on its own workspace's local ports.

Agent-Up reads this object from the file as committed on the workspace's branch, not from uncommitted edits. An epic manager cannot change the repository, so the list is whatever your team reviewed and merged.

| Property | Type | Required | Default | Description |
|---|---:|---:|---:|---|
| `allowedDomains` | array of string | No | `[]` | Exact host names, such as `staging.example.com` and `api.staging.example.com`. List every host the deployed frontend calls. No scheme, port, path, wildcard, IP address, or `localhost` name; such an entry is ignored and reported when navigation is refused. |

```json
{
  "epicManager": {
    "allowedDomains": ["staging.example.com", "api.staging.example.com"]
  }
}
```

The epic manager's browser can open these domains and its own workspace's applications, and nothing else; calls the page makes to any other host are refused. Desktop applications in an epic manager's workspace receive proxy settings that route them the same way; an application that ignores proxy settings is not confined by them. Each domain must resolve, on the Server host, to an address outside that host: an answer that is loopback, link-local, or held by one of the Server host's own network interfaces is refused.

The browser reaches an allowlisted domain over `http://`, or over `https://` on port 443. HTTPS is passed through without being decrypted, so on an edge that serves several sites from one address the allowlist checks the name a connection asks for, not the site the edge answers with.

## Prompts Object

Used at the root to refine default AI-agent behavior for this repository.

| Property | Type | Required | Default | Description |
|---|---:|---:|---:|---|
| `commitPolicy` | string | No | Agent-Up default commit policy | Repository-specific commit guidance. Agents should use it when choosing commit prefixes, scopes, and queue grouping. |

Default commit policy: scope commit messages to the queued slice; use `feat` for user-facing additions, `fix` for user-facing fixes, `test` for test-only or smoke-validation changes, `refactor` for no-behavior source changes, `chore` for maintenance, packaging, CI, or tooling with no customer runtime effect, `style` for CSS/HTML-only changes, and `docs` for documentation-only changes.

## Commits Object

Used at the root to opt a repository into the Server-owned Git proposal queue (`enabled`) and, for the legacy local queue, to declare build and test commands (`agent-up commits enqueue` and MCP `enqueue_commit`) resolved for a queued entry's changed files. When `enabled` is true, enqueue records dependent proposals in a Server-managed worktree; Verification path rules own required checks. `build`, `test`, and `projects` remain compatibility fields for the legacy local queue. Omitting `commits` keeps the legacy independent-patch queue with no automatic test resolution.

| Property | Type | Required | Default | Description |
|---|---:|---:|---:|---|
| `enabled` | boolean | No | `false` | Enables the Server-owned Git proposal queue. Enqueue creates a private managed worktree and a linear sequence of dependent proposal commits without moving the developer branch. Verification must pass before each proposal is recorded. |
| `build` | array of strings | No | `[]` | General commands that apply to every queued entry, such as building the solution. |
| `test` | array of strings | No | `[]` | General test commands that apply to every queued entry, such as an architecture test suite. |
| `projects` | object of [Commits Project](#commits-project-object) | No | `{}` | Per-project test commands, keyed by the top-level project directory a changed file falls under (the first path segment). |

## Commits Project Object

Used as values in `commits.projects`, keyed by project directory name.

| Property | Type | Required | Default | Description |
|---|---:|---:|---:|---|
| `test` | array of strings | No | `[]` | Test commands for this project. Resolved for a queued entry whenever one of its files falls under this project, or under a project that depends on it (see `dependsOn`). |
| `dependsOn` | array of strings | No | `[]` | Other project keys this project depends on. Used to find transitive dependents: when a dependency's files change, this project's `test` commands are resolved too, and so on transitively. |

Example:

```json
{
  "commits": {
    "enabled": true,
    "build": ["dotnet build agent-up.sln"],
    "test": ["dotnet test AgentUp.Architecture.Tests"],
    "projects": {
      "AgentUp.CommitPolicy": {
        "test": ["dotnet test AgentUp.CommitPolicy.Tests"]
      },
      "AgentUp.Server": {
        "test": ["dotnet test AgentUp.Server.Tests"],
        "dependsOn": ["AgentUp.CommitPolicy"]
      },
      "AgentUp.Mobile": {
        "test": []
      }
    }
  }
}
```

With this configuration, an entry touching only `AgentUp.CommitPolicy/...` files resolves the general `build` and `test` commands plus `AgentUp.CommitPolicy`'s own tests and `AgentUp.Server`'s tests, because `AgentUp.Server` depends on `AgentUp.CommitPolicy`. Prefer `verification` path rules for new repositories. `commits.projects` remains for the legacy local queue.

## Verification Object

Used at the root so `agent-up verify` and `/mcp/verification` can select checks from changed paths. Omitting `verification` means no required checks. A present but invalid section fails closed. See [Verification](/developer-guide/verification).

| Property | Type | Required | Default | Description |
|---|---:|---:|---:|---|
| `enforcement` | `warn` or `block` | No | `warn` | Whether `guard` fails a run when receipts are missing. This repository uses `block`. Skipped `ciOnly` or wrong-platform checks do not fail the guard. A missing required toolchain does. |
| `always` | array of check ids | No | `[]` | Checks required for any change, in run order. |
| `checks` | object of [Verification Check](#verification-check-object) | No | `{}` | Named commands keyed by check id. |
| `paths` | array of [Verification Path](#verification-path-object) | No | `[]` | Globs evaluated in order; every match contributes its check ids. |

## Verification Check Object

| Property | Type | Required | Default | Description |
|---|---:|---:|---:|---|
| `command` | string | Yes | none | Command run from `workingDirectory` or the repository root. |
| `workingDirectory` | string | No | repository root | Repo-relative working directory. |
| `tier` | `fast`, `slow`, or `platform` | No | `fast` | Cost class. |
| `platforms` | array of `linux`, `macos`, `windows` | No | all | Platforms that can run the check. |
| `ciOnly` | boolean | No | `false` | Required in CI, skipped locally. |
| `order` | number | No | `0` | Sort key among selected checks; ties break by id. |
| `inputs` | array of strings | No | `[]` | Path prefixes whose changed files belong in this check's covered map. |
| `requires` | array of toolchain ids, or objects `{ "id", "minimum" }` | No | `[]` | Toolchains that must be present before the check can run. Ids are `dotnet`, `node`, `npm`, `docker`, `git`, and `nix`. An unknown id is a configuration error. A missing tool skips the check; it does not fail it, and the guard still treats it as unproven. |

## Verification Path Object

| Property | Type | Required | Default | Description |
|---|---:|---:|---:|---|
| `glob` | string | Yes | none | Path glob. A file matching no rule is a map error unless some rule lists `"checks": []`. |
| `checks` | array of check ids | Yes | none | Check ids this glob adds. Empty means the path requires nothing. |

## Coverage Object

Used at the root by `agent-up verify coverage` and `agent-up verify slices` after test checks write Cobertura reports. See `AGENTS.md` Verification for the gate rules.

| Property | Type | Required | Default | Description |
|---|---:|---:|---:|---|
| `minimum` | number | No | `90` | Patch-coverage floor for changed coverable lines. |
| `sliceMinimum` | number | No | `70` | Per-slice total line-coverage floor in CI. |
| `reportDirectory` | string | No | `artifacts/coverage` | Directory of Cobertura reports. |
| `include` | array of globs | No | none | Production paths the gate measures. |
| `exclude` | array of globs | No | `[]` | Paths whose coverage number carries no information. |
| `sliceExemptions` | array of `<Project>/Features/<Slice>` | No | `[]` | Slices allowed below `sliceMinimum` until they reach the floor. |

## Application Object

Used in `applications`.

| Property | Type | Required | Default | Description |
|---|---:|---:|---:|---|
| `name` | string | Yes | none | Application display name. Names are used in application lists and start/stop/restart operations. |
| `command` | string | Yes | none | Executable-plus-arguments command used to start the application. Agent-Up launches it directly from the configured `path`, rejects shell expressions, and requires the first token to be an allowlisted executable name such as `node`, `npm`, `dotnet`, `python`, `cargo`, `go`, `java`, `make`, `mvn`, `gradle`, `bun`, `pnpm`, or `yarn`. |
| `install` | string or null | No | none | Executable-plus-arguments command run to completion in the same `path`, before every start of `command` — subject to the same executable allowlist and shell-expression rejection as `command`. Runs unconditionally on every `agent-up start` (and every restart), so it must be safe to re-run, like `npm install`, `dotnet restore`, or `pip install -r requirements.txt`; the Server does not track whether it "already ran". Output is streamed to the application console prefixed with `[install]`. A non-zero exit fails the start and the application is not launched. |
| `path` | string or null | No | workspace root | Working directory for the command, relative to the workspace root. Use `null` or omit it to run from the workspace root. |
| `ports` | array of [Port](#port-object) | No | `[]` | Port declarations owned and allocated by the Server. |
| `environment` | object of string values | No | `{}` | Inline environment variables for this process. Use for values safe to store in `agent-up.json` and Server workspace state. |
| `environmentFiles` | array of strings | No | `[]` | Workspace-relative `.env`-style files loaded when the process starts. |
| `database` | boolean | No | `false` | Enables the Desktop database viewer tab and replaces the Mobile application webview with the database explorer. Supported today for Postgres-backed services. |

Example:

```json
{
  "name": "Web",
  "command": "npm run dev",
  "install": "npm install",
  "path": "web",
  "environmentFiles": [".env"],
  "environment": {
    "NODE_ENV": "development"
  },
  "ports": [
    { "variable": "WEB_PORT", "defaultPort": 5173, "protocol": "http" }
  ]
}
```

## Desktop Application Object

Used in `desktopApplications`. Desktop applications use the same validated executable-plus-arguments launch contract as local applications. The Server currently requires Linux with Xvfb and XTest libraries, starts an isolated virtual display for each running application, injects `DISPLAY` and a private runtime directory so the process cannot attach to the workstation session, injects native GUI library paths so toolkits such as SkiaSharp can load, and streams framebuffer updates only to ticketed viewers.

| Property | Type | Required | Default | Description |
|---|---:|---:|---:|---|
| `name` | string | Yes | none | Application display name used by Desktop, Mobile, REST, validation, and MCP. |
| `command` | string | Yes | none | Allowlisted executable-plus-arguments command. Shell expressions remain forbidden. |
| `install` | string or null | No | none | Idempotent command run before every application launch. |
| `path` | string or null | No | workspace root | Workspace-relative working directory. |
| `window` | object | No | `1280x800` | Fixed logical framebuffer with integer `width` and `height`; supported bounds are 320–3840 by 240–2160. |
| `runtime` | string | No | `linux` | Allowlisted compatibility runtime. Only `linux` is currently supported. |
| `ports` | array of [Port](#port-object) | No | `[]` | Optional Server-allocated network ports exposed by the graphical process. |
| `environment` | object of string values | No | `{}` | Inline process environment variables. `DISPLAY` is Server-owned and injected at launch. |
| `environmentFiles` | array of strings | No | `[]` | Workspace-relative `.env`-style files loaded at launch. |

```json
{
  "name": "Editor",
  "command": "dotnet run --project src/Editor",
  "install": "dotnet restore src/Editor",
  "path": ".",
  "window": { "width": 1440, "height": 900 }
}
```

Desktop and Mobile request session-scoped viewer tickets from the authenticated REST API. MCP exposes `desktop_inspect`, `desktop_screenshot`, `desktop_click`, `desktop_fill`, and `desktop_press`. Screenshot and input responses include a session generation; coordinate input from an older generation is rejected after restart. Desktop validation flows use coordinate targets (`x` and `y`) with `Running` and framebuffer `Visible` expectations. HTTP application tabs stay direct for loopback Servers and use the application proxy for remote Servers; Browser MCP remains direct.

## .NET Application Object

Used in `dotnet`.

| Property | Type | Required | Default | Description |
|---|---:|---:|---:|---|
| `name` | string | Yes | none | Application display name. |
| `sdk` | string or null | No | no version requirement | Required .NET SDK **technology** version, such as `10.0.x`. The enabled `dotnet` module delivers that version. Package version (`dotnet@1.0.0` in the enabled set) is the module contract, not the SDK version. |
| `run` | [.NET Run](#net-run-object) | Yes | none | `dotnet run` launch inputs. |
| `ports` | array of [Port](#port-object) | No | `[]` | Port declarations owned and allocated by the Server. |
| `environment` | object of string values | No | `{}` | Inline environment variables for this process. |
| `environmentFiles` | array of strings | No | `[]` | Workspace-relative `.env`-style files loaded when the process starts. |
| `database` | boolean | No | `false` | Enables the Desktop database viewer tab and replaces the Mobile application webview with the database explorer. Supported today for Postgres-backed services. |

Example:

```json
{
  "name": "API",
  "sdk": "10.0.x",
  "run": {
    "project": "src/Api/Api.csproj",
    "arguments": ["--no-launch-profile"]
  },
  "environmentFiles": [".env"],
  "environment": {
    "ASPNETCORE_ENVIRONMENT": "Development"
  },
  "ports": [
    { "variable": "API_PORT", "defaultPort": 5000, "protocol": "http" }
  ]
}
```

## .NET Run Object

Used as `dotnet[].run`.

| Property | Type | Required | Default | Description |
|---|---:|---:|---:|---|
| `project` | string | Yes | none | Project path passed to `dotnet run --project`. |
| `arguments` | array of strings | No | `[]` | Additional command arguments passed to `dotnet run`. |

## Docker Capability Object

Used in `docker`.

| Property | Type | Required | Default | Description |
|---|---:|---:|---:|---|
| `name` | string | Yes | none | Container display name. |
| `image` | string | Yes | none | Docker image reference. |
| `ports` | array of [Port](#port-object) | No | `[]` | Container port declarations owned and allocated by the Server. |
| `environment` | object of string values | No | `{}` | Inline container environment variables passed as Docker `-e` arguments. |
| `volumes` | array of strings | No | `[]` | Docker volume mappings passed as Docker `-v` arguments. |
| `environmentFiles` | array of strings | No | `[]` | Workspace-relative files passed to Docker as `--env-file` arguments. |
| `command` | array of strings | No | `null` | Arguments appended after the image in `docker run`, overriding the container's default command (equivalent to Docker Compose's `command`). |
| `database` | boolean | No | `false` | Enables the Desktop database viewer tab and replaces the Mobile application webview with the database explorer. Supported today for Postgres-backed services. |

Example:

```json
{
  "name": "Database",
  "image": "postgres:17",
  "environmentFiles": [".env.database"],
  "environment": {
    "POSTGRES_USER": "inventory"
  },
  "volumes": ["inventory-pgdata:/var/lib/postgresql/data"],
  "ports": [
    { "variable": "DB_PORT", "defaultPort": 5432, "protocol": "tcp" }
  ]
}
```

## Docker Service Object

Used in `services`. This is the legacy Docker service shape. It remains supported for compatibility.

| Property | Type | Required | Default | Description |
|---|---:|---:|---:|---|
| `name` | string | Yes | none | Service display name. |
| `image` | string | Yes | none | Docker image reference. |
| `ports` | array of [Port](#port-object) | No | `[]` | Container port declarations owned and allocated by the Server. |
| `environment` | object of string values | No | `{}` | Inline container environment variables passed as Docker `-e` arguments. |
| `volumes` | array of strings | No | `[]` | Docker volume mappings passed as Docker `-v` arguments. |
| `environmentFiles` | array of strings | No | `[]` | Workspace-relative files passed to Docker as `--env-file` arguments. |
| `command` | array of strings | No | `null` | Arguments appended after the image in `docker run`, overriding the container's default command (equivalent to Docker Compose's `command`). |
| `database` | boolean | No | `false` | Enables the Desktop database viewer tab and replaces the Mobile application webview with the database explorer. Supported today for Postgres-backed services. |

## Port Object

Used in `applications[].ports`, `dotnet[].ports`, `docker[].ports`, and `services[].ports`.

| Property | Type | Required | Default | Description |
|---|---:|---:|---:|---|
| `variable` | string or null | No | `null` | Environment variable that receives the Server-allocated host port. Omit or set to `null` when no environment variable should be injected. |
| `defaultPort` | integer | Yes | none | Preferred or conventional port for the application/container. Agent-Up uses this as allocation intent and container target port for Docker mappings. |
| `protocol` | string | No | `http` | Protocol label for the port, usually `http` or `tcp`. |
| `healthCheck` | string or null | No | `null` | HTTP path the Server probes every 5 seconds to determine port health (e.g. `"/health"`). When set, the port LED shows amber (Checking) until the path responds with a non-5xx status, then green (Healthy); red (Unhealthy) if it later fails. Omitting this field falls back to a client-side TCP probe: open is green, closed/offline is muted grey, and red is only for Unhealthy or a crashed application. |
| `metrics` | string or null | No | `null` | HTTP path the Server pulls every 30 seconds for application metrics (e.g. `"/metrics"`). The endpoint should return JSON with a `metrics` object or top-level string/number fields. Results are recorded in the application audit trail; applications do not need Agent-Up dependencies. |

For local processes, every application receives the full workspace port map. For Docker containers, Agent-Up publishes each declared port as `allocatedHostPort:defaultPort` and adds the `host.agent-up` hostname for reaching host-run workspace applications from inside the container when those applications listen on an address reachable from Docker's host gateway. Loopback-only host listeners are not reachable from containers through this alias.

## Environment Object

Used as `environment` on all launchable entries.

| Constraint | Description |
|---|---|
| Type | JSON object. |
| Keys | Environment variable names. |
| Values | Strings. |
| Storage | Stored in `agent-up.json` and Server workspace state. |
| Intended use | Non-secret values, feature flags, and development mode switches. |

Docker container environment values can reference workspace port variables with `${VARIABLE}`. Agent-Up resolves those references from the workspace-wide allocated port map before starting the container.

Example:

```json
{
  "environment": {
    "ASPNETCORE_ENVIRONMENT": "Development",
    "FEATURE_FLAGS": "search,checkout"
  }
}
```

## Environment Files Array

Used as `environmentFiles` on all launchable entries.

| Constraint | Description |
|---|---|
| Type | Array of strings. |
| Path rules | Each path is relative to the workspace root. Absolute paths and paths that escape the workspace root are rejected. |
| Storage | Only file paths are stored. File values are read at launch time. |
| Missing files | Launch fails if a declared file does not exist. |
| Intended use | Local secrets and developer-specific values. |

See [environment and secrets](/docs/configuration/environment) for parsing and precedence.
