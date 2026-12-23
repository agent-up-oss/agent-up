# General

Agent-Up is a .NET solution for managing AI-assisted development workspaces.

It is not an application framework, deployment tool, IDE, or application orchestrator. Agent-Up owns the running development environment around applications: worktrees, processes, ports, Docker lifecycle, browser profiles, diagnostics, event history, and automation surfaces.

The authoritative product and implementation documentation lives in:

- User docs: `docs/user-docs/`
- Developer guide: `docs/developer-guide/`

User docs are for people using Agent-Up. They should describe product concepts, setup, downloads, configuration, and operational troubleshooting in user-facing terms. Do not put implementation details, project ownership, test architecture, CI topology, release pipeline internals, package smoke mechanics, private environment variables, or native packaging tool orchestration in user docs unless the user must perform that action directly.

Developer guide pages are for contributors and maintainers. Put architecture decisions, ownership rules, project layout, CI/release workflow, test strategy, package validation, installer internals, native packaging tool details, and implementation contracts there.

When editing docs, keep diffs reviewable. Prefer targeted edits to the specific sentence, list item, or small paragraph that changed. Do not rewrite whole paragraphs or broad blocks just to add a narrow detail. If a section regularly needs small updates, split it into shorter focused paragraphs or bullets so future changes can touch only the relevant part.

# Definition Synchronization

`AGENTS.md` and the relevant docs pages are definition sources for the project.

Any change that alters behavior, architecture, ownership, project layout, workflows, configuration shape, runtime contracts, testing rules, or implementation guidance must update the matching definition source in the same change.

If code or docs are derived from the current state of `AGENTS.md`, update `AGENTS.md` when that definition changes. If `AGENTS.md` points to a docs page for the detailed definition, update that docs page when the source definition changes.

Do not leave implementation, `AGENTS.md`, and docs disagreeing. If the requested change intentionally supersedes existing guidance, update the guidance first or as part of the same commit.

Product names that appear in more than one surface:

- Desktop Git chrome is the **Git** tab; the heading inside it is **Git changes**. On Mobile it is a team member's **Git** tab in the command center. Do not call either tab "Commit".
- **Files** is the tab after **Git** on Desktop and on an open team member in the command center. It shows the whole clone, folders folded, and opens a file as a page, never as a modal.
- The human Git slice is working-tree review. The agent queue is the **commit queue** (legacy local) or **proposal queue** when `commits.enabled` is true. Desktop Git displays that queue; it does not mutate it. Mobile has no queue display since its classic shell was removed.
- Desktop chrome for the live ACP session is the **Agent** tab. On Mobile the session and its agent picker are a team member's **Chat** tab.
- The installed CLI is `agent-up`. Do not document `agentup` or `agent-up register`.
- Packaged Server URL is `http://localhost:5000`. The repository launch profile is `http://localhost:5001`.
- MCP clients connect to named servers (`/mcp/orchestration`, `/mcp/browser`, `/mcp/audit`, `/mcp/commits`, `/mcp/verification`, `/mcp/training`, `/mcp/tasks`, `/mcp/security`), never a shared `/mcp`.

Client and platform names (Desktop, Mobile, Server, CLI, Packaging, CI) are glossary and chrome terms. They cannot be sidebar categories. Slice documentation lives on User General and Developer General pages; see Docs IA.

# Docs IA

User Docs (`docs/user-docs/`) and the Developer Guide (`docs/developer-guide/`) share one slice taxonomy. A slice is a user-meaningful capability. Clients (Desktop, Mobile, CLI, MCP) and platforms (Server, CI, Packaging) are never sidebar category names.

Shared slice order:

1. Workspaces
2. Applications
3. Git
4. Commits
5. Agents
6. Browser
7. Diagnostics
8. Verification
9. Configuration

Each slice dropdown's first item is **General**:

- User: `docs/user-docs/<slice>/index.md`
- Developer: `docs/developer-guide/<slice>/index.md`

One non-slice category is allowed:

- User Docs: **Start** — Downloads, Setup, Releases, Limitations, Roadmap
- Developer Guide: **Repo** — architecture rules, testing, packaging, CI, mobile store shipping, `au-debug`, design-system consumption, telemetry

A third docs space is generated and versioned on its own:

- API Reference (`docs/api-reference/`) — Server HTTP routes, one page per feature. `docs/scripts/generate-api-reference.mjs` bakes the contract from `AgentUp.Server` controllers. Each release snapshot stays under `docs/apiReference_versioned_docs/` (plugin id, not path).

Definition sources for a slice are that pair of General pages, not a client-named page. MCP is a protocol: each developer General lists that slice's tools and routes. A one-line attach note lives on the Developer Guide index.

## Page standard

Every General uses this reading order, encoded as design-system docs components:

1. `DocEyebrow` — slice name plus `Available` / `Preview` / `Experimental` / `Planned`
2. page title — larger than product chrome (`clamp(2.25rem, 4vw, 2.75rem)`, weight 700)
3. `DocWhat` — what this page is, for a first-time reader, three sentences max. This is the dek under the title. Do not open with a Remember pane.
4. Developer only: `DocMeta` — owner, tests, MCP, REST as a quiet definition list, not a card
5. optional `DocCallout` / `DocFocus` — a rule that only makes sense after the dek. Never the first content. A warning may hold `DocFact` rows when the caution is a list, such as packaged versus repository Server URLs. Do not put those gotchas in `DocFacts`.
6. `DocSpine` — three equal beats. No default highlight. Highlight a beat only when it is the current step of an in-page procedure.
7. `DocContract` — the one featured command, JSON key, or route
8. optional `DocFork`, `DocFacts`, `DocSurfaces` — only where they add information the dek did not already say
9. body sections as `h2`s — `DocSteps`, `DocFacts`, and `DocCallout` instead of undifferentiated paragraphs and CLI dumps
10. `DocNext` — last on the page, after the body

Subpages in a slice dropdown may assume the slice name from General, not the whole General. They still open with what *this* page is.

Give each structural block enough space and a distinct treatment so it reads as one unit. Do not box every component the same way. `DocContract` is the only featured boxed lead block. `DocFacts` and `DocSurfaces` are definition lists. `DocSpine` and `DocSteps` stay open numbered maps. Subpages that are not Generals still open with `DocWhat`. Do not open with a project list. User Generals never explain Avalonia, Expo, or solution layout.

# Architecture

Agent-Up is organized around one rule:

**AgentUp.Server is the single source of truth.**

Desktop, CLI, MCP clients, and future integrations are clients of the Server. They may display state and request actions, but they must not own runtime state or duplicate orchestration logic.

Packaged Desktop installations include the Server and run it as the local `agent-up-server` service. This is an installation/lifecycle concern only: Desktop remains a client and the Server remains the single source of truth.

Expected solution shape:

```text
agent-up.sln

AgentUp.Server/
  AgentUp.Server.csproj

AgentUp.Browser.Streaming/
  AgentUp.Browser.Streaming.csproj

AgentUp.Sdk.Common/
  AgentUp.Sdk.Common.csproj

AgentUp.Sdk.Runtime/
  AgentUp.Sdk.Runtime.csproj

AgentUp.Sdk.Agent/
  AgentUp.Sdk.Agent.csproj

AgentUp.Sdk.Forge/
  AgentUp.Sdk.Forge.csproj

AgentUp.Capabilities.Abstractions/
  AgentUp.Capabilities.Abstractions.csproj

AgentUp.Capabilities.Common/
  AgentUp.Capabilities.Common.csproj

AgentUp.Capabilities.Dotnet/
  AgentUp.Capabilities.Dotnet.csproj

AgentUp.Capabilities.Docker/
  AgentUp.Capabilities.Docker.csproj

AgentUp.Capabilities.Codex/
  AgentUp.Capabilities.Codex.csproj

AgentUp.Capabilities.Cursor/
  AgentUp.Capabilities.Cursor.csproj

AgentUp.Capabilities.Claude/
  AgentUp.Capabilities.Claude.csproj

AgentUp.Capabilities.Opencode/
  AgentUp.Capabilities.Opencode.csproj

AgentUp.Capabilities.Github/
  AgentUp.Capabilities.Github.csproj

AgentUp.Capabilities.Forgejo/
  AgentUp.Capabilities.Forgejo.csproj

AgentUp.Desktop/
  AgentUp.Desktop.csproj

AgentUp.Mobile/
  package.json

AgentUp.Mobile.E2E/
  package.json

AgentUp.Mobile.E2E.App/
  package.json

AgentUp.Chat/
  package.json

AgentUp.AgentAuth/
  package.json

AgentUp.ServerClient/
  package.json

AgentUp.TestAgents/
  AgentUp.TestAgents.csproj

AgentUp.TestAgents.Tests/
  AgentUp.TestAgents.Tests.csproj

AgentUp.DesignSystem/
  package.json

AgentUp.WebAudit/
  package.json

AgentUp.CLI/
  AgentUp.CLI.csproj

AgentUp.AUDebug/
  AgentUp.AUDebug.csproj

AgentUp.CommitPolicy/
  AgentUp.CommitPolicy.csproj

AgentUp.Verification/
  AgentUp.Verification.csproj

AgentUp.AUCheck/
  AgentUp.AUCheck.csproj

AgentUp.Tray/
  AgentUp.Tray.csproj

AgentUp.InstallerConfig/
  AgentUp.InstallerConfig.csproj

AgentUp.InstallerApp/
  AgentUp.InstallerApp.csproj

AgentUp.Packaging/
  AgentUp.Packaging.csproj

AgentUp.PackageSmoke/
  AgentUp.PackageSmoke.csproj

AgentUp.Server.Tests/
  AgentUp.Server.Tests.csproj

AgentUp.Browser.Streaming.Tests/
  AgentUp.Browser.Streaming.Tests.csproj

AgentUp.Browser.Streaming.Benchmarks/
  AgentUp.Browser.Streaming.Benchmarks.csproj

AgentUp.Server.Benchmarks/
  AgentUp.Server.Benchmarks.csproj

AgentUp.Sdk.Common.Tests/
  AgentUp.Sdk.Common.Tests.csproj

AgentUp.Sdk.Runtime.Tests/
  AgentUp.Sdk.Runtime.Tests.csproj

AgentUp.Sdk.Agent.Tests/
  AgentUp.Sdk.Agent.Tests.csproj

AgentUp.Sdk.Forge.Tests/
  AgentUp.Sdk.Forge.Tests.csproj

AgentUp.Capabilities.Abstractions.Tests/
  AgentUp.Capabilities.Abstractions.Tests.csproj

AgentUp.Capabilities.Common.Tests/
  AgentUp.Capabilities.Common.Tests.csproj

AgentUp.Capabilities.Dotnet.Tests/
  AgentUp.Capabilities.Dotnet.Tests.csproj

AgentUp.Capabilities.Docker.Tests/
  AgentUp.Capabilities.Docker.Tests.csproj

AgentUp.Capabilities.Codex.Tests/
  AgentUp.Capabilities.Codex.Tests.csproj

AgentUp.Capabilities.Cursor.Tests/
  AgentUp.Capabilities.Cursor.Tests.csproj

AgentUp.Capabilities.Claude.Tests/
  AgentUp.Capabilities.Claude.Tests.csproj

AgentUp.Capabilities.Opencode.Tests/
  AgentUp.Capabilities.Opencode.Tests.csproj

AgentUp.Capabilities.Github.Tests/
  AgentUp.Capabilities.Github.Tests.csproj

AgentUp.Capabilities.Forgejo.Tests/
  AgentUp.Capabilities.Forgejo.Tests.csproj

AgentUp.Desktop.Tests/
  AgentUp.Desktop.Tests.csproj

AgentUp.CLI.Tests/
  AgentUp.CLI.Tests.csproj

AgentUp.AUDebug.Tests/
  AgentUp.AUDebug.Tests.csproj

AgentUp.CommitPolicy.Tests/
  AgentUp.CommitPolicy.Tests.csproj

AgentUp.Verification.Tests/
  AgentUp.Verification.Tests.csproj

AgentUp.Tray.Tests/
  AgentUp.Tray.Tests.csproj

AgentUp.InstallerConfig.Tests/
  AgentUp.InstallerConfig.Tests.csproj

AgentUp.Architecture.Tests/
  AgentUp.Architecture.Tests.csproj

AgentUp.Tests/
  AgentUp.Tests.csproj
```

Project directories live directly at the repository root and are included in the appropriate solution. Do not introduce `src/` or `tests/` wrapper directories unless the repository is intentionally reorganized everywhere. `agent-up.sln` references only Agent-Up product and test projects; Agent-Up projects consume LocalInstaller through `LocalInstaller.*` NuGet packages pinned by `$(LocalInstallerVersion)`. The LocalInstaller source, tests, samples, and `localinstaller.sln` live in the sibling LocalInstaller repository. Repository-root `vendor/` holds npm override leaves for Dependabot-flagged packages that have no compatible patched registry release. Clients resolve them through `file:` devDependencies and `$name` overrides. Prefer a registry pin when the parent can take a patched release.

The exact project list may evolve, but ownership must not drift:

| Area | Owns |
|---|---|
| `AgentUp.Server` | Workspace registry, managed source clones, Git working-tree review and commits, workspace file browsing and hand edits, the optional Git-backed dependent proposal queue and its managed worktree, forge hosting state and per-workspace forge credentials (including one dynamically registered GitHub App installation per GitHub workspace), process lifecycle, ports, authenticated HTTPS forwarding of allocated HTTP application ports, Docker, browser lifecycle, an epic manager's allowlisted external access and its egress proxy, hosted Linux desktop application sessions, one active authenticated ACP agent session plus workspace-scoped saved session history, diagnostics, event recording, MCP, REST API |
| `AgentUp.Browser.Streaming` | Reusable remote-display viewer and bounded multi-subscriber frame/input transport for Server-owned graphical sessions |
| `AgentUp.Browser.Streaming.Benchmarks` | BenchmarkDotNet measurements for designated performance-sensitive browser streaming paths; runs as a receipt-backed slow verification check |
| `AgentUp.Server.Benchmarks` | BenchmarkDotNet measurements and stored regression baseline for live agent event framing |
| `AgentUp.Sdk.Common` | `ICapability` plus shared kind, identity, required software, settings, and Nix declaration types for the built-in capabilities |
| `AgentUp.Sdk.Runtime` | `IRuntimeCapability` contract for runtime-kind capabilities |
| `AgentUp.Sdk.Agent` | `IAgentCapability` contract for agent-kind capabilities |
| `AgentUp.Sdk.Forge` | `IForgeCapability` contract for forge-kind capabilities |
| `AgentUp.Capabilities.Abstractions` | Launch plans, validation records, and (legacy, unused) adapter interfaces |
| `AgentUp.Capabilities.Common` | Generic Nix invocation, index merge, and CLI executable discovery used by the Server runtime |
| `AgentUp.Capabilities.Dotnet` | Built-in `dotnet` runtime capability the Server references directly |
| `AgentUp.Capabilities.Docker` | Built-in `docker` runtime capability the Server references directly |
| `AgentUp.Capabilities.Codex` | Built-in `codex` agent capability the Server references directly |
| `AgentUp.Capabilities.Cursor` | Built-in `cursor` agent capability the Server references directly |
| `AgentUp.Capabilities.Claude` | Built-in `claude` agent capability the Server references directly |
| `AgentUp.Capabilities.Opencode` | Built-in `opencode` agent capability: OpenCode over ACP against an Ollama-compatible endpoint, configured through capability settings |
| `AgentUp.Capabilities.Github` | Built-in `github` forge capability the Server references directly |
| `AgentUp.Capabilities.Forgejo` | Built-in `forgejo` forge capability the Server references directly |
| `AgentUp.Desktop` | Avalonia UI, workspace display, logs, diagnostics, embedded WebView browser views |
| `AgentUp.Mobile/` | Expo and React Native client for Android, iOS, and the installable web PWA; displays Server-owned state and submits user requests |
| `AgentUp.DesignSystem/` | Canonical HTML/CSS product, documentation, and marketing design contract; generates the React Native, CommonJS, and Avalonia resource and style bindings consumed by Agent-Up surfaces and external marketing repositories |
| `AgentUp.WebAudit/` | Publishable `@agent-up/audit` TypeScript browser client for sending managed frontend audit events to the Server; owns no audit state |
| `AgentUp.CLI` | Thin human-friendly command wrapper over Server capabilities; its legacy independent local commit queue remains only for repositories that have not enabled the Server-owned Git proposal queue |
| `AgentUp.AUDebug` | Maintainer visual-debug CLI (`au-debug`) that hosts repo Desktop, Mobile, and docs together for screenshot and UI-flow inspection |
| `AgentUp.CommitPolicy` | Shared commit-message prefix, scope, and file-classification policy used by Server MCP and CLI local commit queues |
| `AgentUp.Verification` | Owns `agent-up.json`'s `verification` schema, the static path-rule check resolver, and the content-addressed receipt ledger used by the Server MCP verification tools, the `agent-up verify` CLI, and `au-check`. Never reads the commit queue, which is what keeps the commit module optional |
| `AgentUp.AUCheck` | Composition-only `au-check` executable. References `AgentUp.Verification` and holds no check resolution |
| `AgentUp.Tray` | Installed Server companion that keeps a login autostart entry and heartbeats `POST /api/tray/heartbeat` so the Server knows a workstation session is present |
| `AgentUp.InstallerConfig` | Agent-Up product installer identity and repository `.env` loading used by Server, Desktop, and CLI |
| `LocalInstaller.Core` | Product-neutral installer prerequisite, component selection, PATH, validation, and uninstall planning contracts |
| `LocalInstaller.App` | Product-neutral Avalonia installer dashboard over platform installer adapters and installer-owned capability catalog state; no compile-time dependency on `AgentUp.Capabilities.*` |
| `LocalInstaller.Packaging` | Product-neutral release artifact staging, package metadata generation, and native packaging tool orchestration |
| `LocalInstaller.Smoke` | Product-neutral package and installed-service smoke validation adapters used by CI smoke scripts |
| `AgentUp.InstallerApp` | Thin Agent-Up installer entrypoint that registers the Agent-Up product manifest through LocalInstaller |
| `AgentUp.Packaging` | Thin Agent-Up packaging entrypoint that registers the Agent-Up package manifest through LocalInstaller |
| `AgentUp.PackageSmoke` | Thin Agent-Up smoke entrypoint that registers the Agent-Up smoke manifest through LocalInstaller |
| MCP clients | Automation interface; no local orchestration |

Read the full architecture guide before making structural changes: `docs/developer-guide/repo/architecture.md`.

# New Architecture

The project should be implemented as capability-oriented slices inside each owning project rather than broad technical buckets.

Prefer this:

```text
AgentUp.Server/
  Features/
    Workspaces/
      Controllers/
      DTOs/
      Factories/
      Interfaces/
      Models/
      Providers/
      Repositories/
      Services/
    Processes/
      Interfaces/
      Providers/
      Services/
    Applications/
      Controllers/
      DTOs/
    SourceClones/     (repositories Agent-Up clones and registers for itself)
      Controllers/
      DTOs/
      Interfaces/
      Providers/
      Services/
    Git/              (working-tree change tree, per-file diffs, selective commits, remotes, fetch/pull/push, commit log)
      Controllers/
      DTOs/
      Interfaces/
      Providers/
      Services/
    Files/            (the workspace folder one level at a time, whole-file reads, version-checked hand edits)
      Controllers/
      DTOs/
      Interfaces/
      Models/
      Providers/
      Services/
    Forge/            (hosting-provider proposal, checks, threads, mergeability; Server-owned credentials)
      Controllers/
      DTOs/
      Interfaces/
      Models/
      Providers/
      Services/
    Browser/
      Services/
      Profiles/
      Automation/
    Ports/
      Interfaces/
      Models/
      Providers/
      Services/
    ApplicationProxy/ (authenticated HTTPS tunnel of allocated HTTP application ports)
      Controllers/
      DTOs/
      Interfaces/
      Models/
      Providers/
      Services/
    Orchestration/    (cross-capability workspace and Agent-Up context operations)
      Controllers/
      DTOs/
      Interfaces/
      Providers/
      Services/

AgentUp.Desktop/
  Features/
    Workspaces/       (sidebar navigation: workspace list, loading, error, collapse)
      DTOs/
      Factories/
      Providers/
      Repositories/
      ViewModels/
      Views/
    Applications/     (application tab bar: list and selection per workspace)
      DTOs/
      ViewModels/
    Console/          (console output/logs for the selected application)
      Providers/
      ViewModels/
    Files/            (Files tab: lazily unfolded tree with Git markers, full-pane file page with editor)
      Controllers/
      DTOs/
      Interfaces/
      Providers/
      Services/
      ViewModels/
    Git/              (Git tab Git changes surface: change tree, file diff modal, commit box, inner history, proposal-queue display, hosting strip)
      Controllers/
      DTOs/
      Interfaces/
      Providers/
      Services/
      ViewModels/
    Ports/            (port sub-tabs: HTTP browser view, TCP info, probe status)
      DTOs/
      ViewModels/
    FakeServer/       (built-in Demo server list entry and in-process fake backend)
      Controllers/
      DTOs/
      Models/
      Providers/
      Services/
    Interface/        (which shell the window draws, and the command center's team triage)
      Controllers/
      Interfaces/
      Models/
      Providers/
      Services/
      ViewModels/
      Views/

AgentUp.Mobile/
  src/
    app/               (Expo Router entrypoints only)
    features/          (product-meaningful React Native client slices)
      fake-server/     (built-in Demo server list entry and fetch interceptor)
      interface/       (which shell the app draws, and the command center's team triage)

AgentUp.CLI/
  Features/
    Workspaces/       (human CLI commands over Server workspace capabilities)
      Controllers/
      DTOs/
      Factories/
      Interfaces/
      Models/
      Providers/
      Services/
    Commits/          (legacy local queue when commits.enabled is absent; otherwise a thin client of the Server proposal queue)
      Controllers/
      DTOs/
      Interfaces/
      Models/
      Providers/
      Services/

AgentUp.AUDebug/
  Features/
    Host/             (au-debug up/down/status, session, log mux, 30s readiness watchdog)
    Desktop/          (desktop screenshot, login, start-workspace)
    Mobile/           (mobile screenshot, login)
    Docs/             (docs screenshot of a hosted page, optional path/heading/full-page)
    Screenshots/      (design-system Desktop and Mobile product views persisted into media/)
    Test/             (scoped and full visual-iteration test runs)
    Validate/         (Mobile web validation-flow runner against a real Server)

LocalInstaller.Core/
  Features/
    Installation/     (guided install flow, component selection, payloads, PATH, validation, uninstall planning)
      DTOs/
      Factories/
      Interfaces/
      Models/
      Providers/
      Services/
    PrerequisiteChecks/ (Docker status and minimum-version checks)
      Interfaces/
      Models/
      Providers/
      Services/
    UbuntuInstallation/ (systemd service, CLI, desktop launcher install adapter contracts)
      DTOs/
      Interfaces/
      Models/
      Providers/
    MacOsInstallation/ (launchd service, CLI, app bundle install adapter contracts)
      DTOs/
      Interfaces/
      Models/
      Providers/
      Services/
    WindowsInstallation/ (Windows Service, PATH, Start Menu, WiX install adapter contracts)
      DTOs/
      Interfaces/
      Models/
      Providers/
      Services/

LocalInstaller.Packaging/
  Features/
    ReleaseArtifacts/ (artifact requests, repository paths, command execution)
      Controllers/
      DTOs/
      Interfaces/
      Models/
      Providers/
      Services/
    UbuntuPackages/   (Debian package layout, metadata, staging, dpkg orchestration)
      Controllers/
      Interfaces/
      Models/
      Providers/
      Services/
    WindowsPackages/  (WiX/Burn orchestration)
      Controllers/
      Interfaces/
      Models/
      Providers/
      Services/
    MacOsPackages/    (pkg/signing/notarization orchestration)
      Controllers/
      Interfaces/
      Models/
      Providers/
      Services/
    NixOs/            (flake package-set orchestration when implemented)
  Shared/
    Interfaces/       (cross-slice low-level abstractions such as command and file-system access)
    Providers/
    Factories/        (project composition root for long-lived service/provider/controller instances)

LocalInstaller.Smoke/
  Features/
    SmokeRuns/        (package-smoke command parsing, work directory preparation, and validation routing)
      Controllers/
      DTOs/
      Factories/
      Interfaces/
      Providers/
      Services/
    PackageValidation/
      DTOs/
      Factories/
      Interfaces/
      Providers/
      Services/
    InstalledServiceValidation/
      DTOs/
      Factories/
      Interfaces/
      Models/
      Providers/
      Services/
    InstallerFlowValidation/
      Services/
    RuntimeSecurity/
      Interfaces/
      Providers/
      Services/
```

Avoid this as the primary organizing model:

```text
AgentUp.Server/
  Controllers/
  Services/
  Repositories/
  Models/
```

The same structure applies to tests:

```text
AgentUp.Server.Tests/
  Features/
    Workspaces/
      HTTP/
      Unit/
      Repository/
    Browser/
      Unit/
      Automation/
    Orchestration/
      Controller/
      Unit/
      Provider/
      HTTP/
    SourceClones/
      Controller/
      Unit/
      Provider/
      HTTP/
    Git/
      Controller/
      Unit/
      Provider/
      HTTP/
```

Prefer working only in the slice directly involved in the task.

Feature slice names should have product, customer, operator, or maintainer meaning. Avoid creating top-level slices for tiny technical mechanisms such as payload parsing, PATH editing, execution helpers, or validation records when they are only part of a larger capability; keep those as type-folder contents inside the meaningful owning slice.

## Migrations And Persistence

If persistent storage is introduced, migrations stay together in the owning infrastructure/migration location for the project.

Feature separation happens at repository/service boundaries. Do not scatter migration files by feature unless the project explicitly adopts that convention later.

## Inter-Slice Communication

A slice owns its writes.

Project entrypoints such as `Program.cs`, host routes, CLI commands, MCP tools, and UI event handlers should call into a slice through `Controllers/`, either directly or through the project composition root that exposes those controllers. Controllers receive dependencies through constructors; they must not create services or providers. Keep controllers thin: they map external calls and DTO arguments to injected services.

MCP is a protocol surface, not a feature slice. MCP tools and resources live in the owning feature slice's `Controllers/` folder as thin protocol adapters. Cross-capability workspace management and Agent-Up context tools belong to the `Orchestration` slice. Slice-specific tools, such as commit queue tools, belong to their owning slice.

Services own domain lifecycle and orchestration behind controllers. Services may call same-slice repositories, providers, factories, and models, but they must stay domain-specific. Services must not contain low-level parsing, command construction, filesystem/archive operations, native tool invocation, environment lookup, HTTP/network mechanics, process execution, platform API calls, XML/manifest serialization mechanics, or string-scanning helpers for external tool output. Put that behavior behind same-slice `Providers/` with names that describe the user/operator capability where practical, such as `PackageCommandParser`, `DpkgDebPackageTool`, `WindowsWixPackagingTool`, `MacOsPackageArchiveProvider`, or `DockerPrerequisiteProvider`.

Use `Models/` for data definitions and pure internal representations that stay inside the slice, including generated manifest/script/XML text when the code is defining package or installer data rather than performing I/O. Use `DTOs/` only for data crossing external or controller boundaries.

Provider interfaces are justified when they hide low-level providers from services, are faked by tests, or select runtime adapters. A service depending on `IUbuntuPackageTool` is acceptable; a service building `new CommandSpec("dpkg-deb", ...)` is not. A controller or service parsing raw `string[] args` is not acceptable; use a parser provider that returns a DTO/result.

Slices must not reach directly into another slice's internal `Services/`, `Models/`, `Providers/`, `Interfaces/`, `Repositories/`, `Factories/`, `Tools/`, `Views/`, or `ViewModels/`. Cross-slice calls go through the target slice's `Controllers/` boundary and exchange IDs or `DTOs/`. If a low-level abstraction or read-only contract is genuinely shared by multiple slices, place it in a project-level `Shared/` folder instead of hiding it inside one feature slice.

If a relationship starts to carry its own behavior or lifecycle, promote it to its own slice.

## Relationships

Most relationships should be represented by IDs and owned by the aggregate/capability that controls their lifecycle.

Many-to-many relationships should usually become explicit concepts. For example, if workspaces and applications need a relationship with lifecycle, diagnostics, or state, model that relationship as its own entity/slice rather than hiding it in a join table.

# Server Ownership Rules

The Server owns all orchestration:

- Workspace registry.
- Project path identity and optional Git worktree metadata.
- Managed source clones and their storage root.
- Git working-tree change trees, per-file diffs, selective commits, remote-tracking branches, fetch/pull/push, and a bounded commit log.
- Workspace file browsing and version-checked hand edits.
- Process lifecycle.
- Port allocation.
- Authenticated HTTPS forwarding of allocated HTTP application ports.
- Hosted Linux desktop application sessions.
- Docker lifecycle.
- Capability reconciliation and status.
- Browser lifecycle.
- Browser profiles.
- Browser session persistence.
- An epic manager's external access: the committed domain allowlist and the egress proxy that enforces it.
- Event recording.
- Diagnostics.
- Health monitoring.
- Playwright generation.
- One active ACP agent session plus workspace-scoped saved session history, including process lifecycle, prompts, permission decisions, and event streaming.
- Team member kind per workspace and the in-process review agent that PM reviewers run.
- MCP servers.
- REST API, including anonymous connection metadata and the authenticated entitlement document keyed by operation permissions.

No orchestration logic belongs in Desktop, CLI, or MCP clients.

The Server does not require REST authentication until an authentication
environment variable is set. `GET /api/auth/status` and
`POST /api/auth/login` are anonymous so clients can decide whether to display
sign-in. Password login is `localAdministrator` mode, selected only when
`AGENTUP_ADMIN_PASSWORD` is set. `AGENTUP_AUTH_MODE=localAdministrator` without a
password does not enable authentication. Set `AGENTUP_AUTH_MODE=externalBearer` to accept a
signed bearer token instead of the local administrator password; configure
`AGENTUP_EXTERNAL_ISSUER`, `AGENTUP_EXTERNAL_AUDIENCE`, and one verification
source: `AGENTUP_EXTERNAL_SIGNING_KEY` for HMAC, `AGENTUP_EXTERNAL_PUBLIC_KEY`
for a PEM RSA or EC public key, or an absolute HTTPS
`AGENTUP_EXTERNAL_JWKS_URI` for rotating JSON Web Keys. Expired JWKS keys fail
closed. JWKS fetches time out after five seconds.
`AGENTUP_EXTERNAL_ALGORITHMS` optionally pins a comma-separated signing-algorithm
allowlist; `none` is forbidden. Exactly one verification source must be configured. A token may include `workspace`, `tenant`, and
repeated `permissions` claims. When `workspace` is present, the Server refuses
other workspace ids under `/api/workspaces` and on MCP tool
calls. Bound MCP sessions omit workspace id parameters from
advertised tool schemas and refuse `workspaceId`, workspace `id`,
`worktreePath`, and `repositoryPath` arguments that name another
workspace.

`GET /api/connection` is anonymous connection metadata (`kind`, authentication
mode, sign-in prompt, whether a username is required). Clients populate a
shared `ConnectionSource` from it and choose sign-in UI from
`authentication.mode`. An unknown `apiVersion`, `kind`, or
`authentication.mode` is a hard error. A Server that does not answer
`GET /api/connection` is treated as legacy self-hosted only after
`GET /api/auth/status` succeeds. `GET /api/entitlements`
is the authenticated permission document clients render as one compact plan card of
`features` and `limits`: feature keys are operation permissions such as
`agent.prompt` and `git.write`, not product editions. The card lists unavailable
operations, not every permission line. A self-hosted Server always returns the
community document with every operation available. Desktop and Mobile hide Add
workspace, Remove workspace, and Git writes when `workspace.create`,
`workspace.delete`, or `git.write` is unavailable. Clients must not branch on
edition names.

Cache keys, SSE cursors, and in-flight request gates on Desktop and Mobile are
compound `(saved connection id, workspace id)` so two Servers that both expose
a workspace called `main` do not share client-local state.

`Examples/browser-sso` is a runnable identity front door that advertises `browserSso`
and returns a restricted entitlement document. The OSS Server itself never emits
`browserSso`.

Desktop and Mobile may list a recommended connection from
`AGENTUP_RECOMMENDED_SERVER_URL` / `EXPO_PUBLIC_RECOMMENDED_SERVER_URL`. When
set, that URL stays in the connection list and cannot be removed. Leave it
unset for a local-only client.

REST authentication stays off until `AGENTUP_ADMIN_PASSWORD` or
`AGENTUP_AUTH_MODE=externalBearer` is set. `AGENTUP_AUTH_DISABLED=true` or
`AGENTUP_AUTH_MODE=disabled` forces authentication off even when those are
configured. Clients read `GET /api/connection` and prompt only when the Server
requires it. For local development, Server, Desktop, and
CLI load a repository-root `.env` file when present; see `.env.example`.

MCP has two modes and the default one is unchanged. Loopback callers reach
`/mcp` anonymously and must keep doing so: there the network restriction is the
authentication, so the two must not be separated. Every other address is
answered with `404`, and that stays true even when the REST listener is exposed
to another subnet. Do not relax the loopback check without putting a credential
check in its place.

The second mode is opt-in through `AGENTUP_MCP_REMOTE_ENABLED=true`, which also
requires `externalBearer` so there is a token to verify. A remote caller that
presents no token, or one that fails verification, expiry, or audience, is
unauthenticated and still receives `404`: an Agent-Up Server never advertises
MCP to a caller who cannot already use it. A verified remote caller that lacks
the endpoint's permission floor receives `403`. The floors are the lowest
permission any tool on that endpoint needs: `browser.control` for
`/mcp/browser`, `git.read` for `/mcp/commits` and `/mcp/verification`,
`workspace.read` for `/mcp/orchestration`, `diagnostics.read` for `/mcp/audit`,
`agent.read` for `/mcp/training`, `workspace.read` for `/mcp/tasks`, `security.exploit` for `/mcp/security`, and `server.read` for `/mcp/capabilities`;
individual tools may still require more. The
`McpNetworkRestrictionMiddleware` runs after `UseAuthentication` so the caller is
already identified when that decision is made, and loopback anonymity survives
`RequireAuthorization` through `McpLoopbackOrPermissionRequirement` rather than by
skipping authorization.

When remote MCP is enabled and `AGENTUP_EXTERNAL_ISSUER` is set, the Server
publishes RFC 9728 protected resource metadata at
`/.well-known/oauth-protected-resource`. Agent-Up is the resource server, never
the authorization server, so the only authorization server advertised is that
issuer and the resource identifier is derived from the request. Leave either
setting out and the document is absent. The hostname, issuer, and audience stay
deployment configuration: Agent-Up ships no default endpoint and depends on no
particular identity provider.

That remote mode reuses `ExternalBearerCredentialValidator` and the named
operation permissions rather than adding a second token model. The `workspace`
claim is enforced on MCP tool **arguments** by `McpWorkspaceArgumentBinder` (REST
workspace lists use `BoundWorkspaceFilter`), because `WorkspaceBindingMiddleware`
reads route values while MCP carries the target in the JSON-RPC body. The
advertised toolset is filtered by the caller's `permissions`:
`McpToolPermissionMap` declares the operation permission every MCP tool needs,
and `McpEndpointSessionProvider.ConfigureAsync` removes the tools a session's
`permissions` claims do not allow and refuses a call that names one anyway. A
caller with no `permissions` claim — loopback anonymous, local administrator, an
auth-disabled Server — keeps the full per-endpoint toolset. The per-endpoint
allowlist, the permission filter, and the workspace pin apply in that order and
each only removes, so none of them widens another. A tool missing from
`McpToolPermissionMap` fails the architecture suite.

An MCP tool names its workspace with exactly one of `workspaceId` or
`worktreePath`. `worktreePath` is an absolute path on the Server host and
assumes the caller shares its filesystem, so every Commits, Verification, and
`start_workspace` tool takes a registered `workspaceId` alongside it; the
Workspaces slice resolves that id to the worktree path, and an unregistered id
is reported as not registered rather than as a missing path. Passing both, or
neither, is a validation error. A new tool must take the id; it may add the path
but must not take the path alone. A workspace-bound session passes neither: both
targets are stripped from its advertised schemas and the Server supplies the
bound workspace itself.

Full guide: `docs/developer-guide/workspaces/index.md`.

# Client Rules

## Desktop

The Desktop is an Avalonia client for humans. It displays workspaces, browser tabs, logs, diagnostics, health, and running processes.

Applications declared in `desktopApplications` are displayed in session-ticketed streamed application tabs. Desktop must not launch their virtual displays, capture frames, or own input/session state. HTTP application tabs connect directly to allocated ports for loopback Servers and use the session-ticketed application proxy for non-loopback Servers; they do not use the graphical application streaming path.

It connects to one Server at a time and may remember additional Server URLs with their login tokens. Switching Servers drops Desktop-local workspace and browser state. It must not own runtime state; its Git tab Git changes surface displays the Server-owned proposal queue, including entry order, messages, and verification state, and a hosting strip for Server-owned forge state. The strip stays visible when no forge module is enabled: it shows `notInstalled` with the bootstrap remedy rather than hiding. Every launch is the connect picker: Desktop does not probe a packaged or repository Server URL until the user chooses a saved server or enters a URL, and the list always includes a built-in **Demo** entry. When `AGENTUP_RECOMMENDED_SERVER_URL` is set, that connection is listed after Demo and cannot be removed, matching Mobile. Sign-in UI is chosen from `GET /api/connection` `authentication.mode`. Only while Demo is connected does Desktop intercept `HttpClient` with the in-process fake backend from `AgentUp.FakeServer/definition.json`. While Demo is active, Desktop hides Database, Diagnostics, and Metrics. The Validation sidebar appears only when an application is selected and starts collapsed. Disconnecting and connecting to a real Server works without restart. The sidebar of both shells ends with the connected Server and Logout; Logout forgets that Server's saved sign-in and returns to the connect picker. Full guide: `docs/developer-guide/workspaces/index.md` and `docs/developer-guide/applications/index.md`.

Installed Desktop packages must install or depend on a local Server service rather than embedding orchestration in the Desktop process.

## CLI

The CLI is a thin developer convenience wrapper over Server capabilities.

`agent-up start` posts workspace identity plus legacy `applications`, `desktopApplications`, and `services`, and every other `agent-up.json` root array as `runtimeSections`. It does not bind those arrays; the Server matches names to enabled runtime-kind module ids. CLI HTTP, including `start`, uses a 20-minute timeout so a cold workspace is not reported as failed while the Server is still working.

`agent-up capabilities list|enable|disable|bootstrap` is the human CLI over the Server's built-in capabilities. Nothing is packed or installed: `bootstrap` enables every capability whose software the Server finds and lists the rest with what is missing. `enable` refuses a capability whose software is missing. `list` prints id, version, enabled, available, canRun, and the reason when a capability cannot run. User guide: `docs/user-docs/workspaces/index.md`.

## AUDebug

`AgentUp.AUDebug` (`au-debug`) is a maintainer visual-debug CLI. It hosts the repository Server, Desktop, Mobile web export, and docs site together so agents can screenshot and drive login/workspace flows without using a packaged install. It is not an orchestration owner and is not a packaged product.

Full guide: `docs/developer-guide/repo/au-debug.md`.

## Mobile

The mobile client is a single Expo and React Native TypeScript project that targets Android, iOS, and an installable web PWA. It lives in `AgentUp.Mobile/` at the repository root and is not part of `agent-up.sln`. The PWA is also opened in a desktop browser for a quick look: wider than a phone, the top and bottom bars span the window and only the page body — including Team and Tasks — sits in a centered 4:3 reading column. Transcript tool calls unfold in place instead of a bottom sheet.

Mobile route entrypoints stay thin under `src/app/`; product UI and client behavior live in capability-oriented slices under `src/features/`. Do not commit Expo-generated `android/` or `ios/` projects unless native customization is intentionally adopted. Production iOS prebuild applies `plugins/withIosLaunchAbortGuards.js` so React Native Core compiles from source (Expo 58's prebuilt `React.xcframework` ignores a `node_modules` `.mm` patch), an async void TurboModule NSException logs instead of aborting, and empty `RNSScreen` snapshots are skipped. Native signed Android and iOS binaries are built by the Mobile · Android store bundle and Mobile · iOS store archive legs of `ci.yml` on every run. They record a declared skip where GitHub withholds the signing secrets (Dependabot and fork pull requests). A `workflow_dispatch` that names a mobile channel ships those same binaries through Mobile release, which waits for what Release waits for. They are not part of the desktop Release. **Mobile · Boot the iOS client** on `xcode-27` compiles that same shipping `AgentUp.Mobile` binary for the iOS 27 simulator, requires the abort-guard string in React, launches it, and fails if the process SIGABRTs or never reaches first paint. Hosted macOS `log stream` drops events, so after launch returns a pid the waiter polls one-shot `simctl spawn log show` for `agent-up.ios.boot-ready`. Sign-in on iOS does not do this: it launches the chat harness. The store archive still does not install the IPA. The mobile client displays Server-owned state and must not own orchestration. It can save multiple Server URLs and switch among them; sign-in tokens stay on the device per connection. Only one is active, and switching drops client-local workspace state. Signed in, the client is the command center: Team, Tasks and Settings; there is no classic shell and no interface switch on Mobile. Team lists each member as a card in the Tasks repository-card style: initials, name, kind, a status in that kind's words, and a pill for the work they hold (repository and number, or **Epic** and number for an epic manager), which opens that issue or epic. Logout in the Server section above the tab bar returns to the connect screen. A launch link that names a workspace (`?workspace=`) opens that team member. The root route `/` renders that form in place when there is no saved sign-in, and holds a canvas screen then `replace`s after layout when there is a saved sign-in, so a first open does not `Redirect` the first native stack screen during launch.

HTTP application pages keep a 50px Validation dock under the webview. Play is on the left, the selected scenario is two compact lines, and a menu lists every recorded check. Swiping the selected copy moves between scenarios. Play replays those checks in the application webview with staged cursor motion, click highlighting, and per-check ticks. An application with `database: true` replaces the webview with the Server-backed database explorer. Mobile application spaces load each application's HTTP interface in a native WebView (or web iframe). The Server reverse-proxies that traffic over the authenticated HTTPS Server origin so dynamically allocated loopback ports stay private to the Server host and are never published through the public reverse proxy. Mobile first requests a short-lived single-use ticket over Bearer REST, then navigates the WebView to the ticket bootstrap URL. Native WebViews send that ticket in the `X-Agent-Up-Ticket` header; the installable web client places it in the URL fragment so it is not logged as a query string. The Server ignores query-string tickets, sets an HttpOnly cookie, and redirects to `/` so the application is rendered at origin root. Subsequent document, asset, and WebSocket requests on unmatched Server paths use that cookie. Token-bearing ticket requests and ticket or session acceptance reject remote plaintext HTTP except for loopback development URLs. The Server decides that from the TLS connection or loopback peer, not from a client-supplied forwarded scheme header.

Mobile renders `desktopApplications` through the same session-ticketed Server viewer as Desktop: `react-native-webview` on Android/iOS and an iframe in the PWA. It must not proxy or own the display stream.

An open team member has its Apps, Git, Files, Chat, and Settings tabs as an app bar on its bottom edge. Its head shows the member as their Team card does: initials, name, kind, status, and the held task. Apps is cards in that style: a linked issue or epic above a Workspace card with its health, branch, Stop or Start, and Export Report, then one card per application. An epic manager's branch is the default branch, because its tickets land there directly. On a phone (narrower than 430 points) the member is a sheet over the team that covers the whole screen; drag its head down or tap its grabber to return to the team. The Tasks page lists repositories as cards with issue counts (active/queued/open), review counts (active/required), and open epic counts; a repository opens the same way as a member, as a full-screen sheet whose bottom bar is Issues, Dev review, PM review, and Epics, and a task opens as a stacked sheet with its labels, author, description rendered as markdown, and comments. An epic lists its tickets with in-app and host links and the epic manager team member; a ticket names its epic so you can jump back. A repository carries no avatar, and the page carries no prose. The Git change list rests on the Git page at a quarter of it and, drawn up, covers the whole member sheet like every other sheet opened there. A sheet opened inside the member - the drawn-up change list, a file's changes, a transcript item, an open application, an open file - covers the whole member sheet, head included, so one full sheet shows at a time; dragging it down reveals the member again. Opening a sheet over a page that was already the surface slides it up. Switching that covering sheet to another page — another file, another task, or a member's task under Tasks — loads the new page in the same sheet and replaces the stack under it, with no open or close animation. A sheet takes a downward drag that starts on its head or within 40 points of it, and closes on a light flick or a pull of 96 points. Wider than a phone nothing overlaps: the member, an application, and a file are pages with a back button. Settings hosts Server-owned capability modules; Desktop's Settings also offers the switch back to its classic shell, gated on the scene state `classicSwitch`, which Mobile never sets. A member's Settings tab is named **Member settings** for assistive technology, apart from the team's Settings tab under it. The Git tab overview hosts Reload, Fetch, Pull, Push, and the commit box, and lists uncommitted changes in a sheet resting at a quarter of the page that drags up to full and never closes; wider than a phone (430 points, the width where the chat stops opening sheets) the list is a scrolling pane under the commit box. Force push is offered only after a rejected non-fast-forward push. Mobile has no Git Review or History page; commit history and the proposal queue are Desktop's. The Git overview displays Server-owned forge hosting state and must not reconstruct hosting state locally.

Agent sign-in on every client goes through `AgentUp.AgentAuth` (`@agent-up/agent-auth`). It branches on the transport the Server reports - `poll`, `code`, or `redirect` - and never on which agent is signing in, so the real Claude, Codex, and Cursor CLIs and the test agents drive one code path rather than parallel ones. Platform behavior lives in an adapter behind a port; the state machine stays free of React and React Native imports so it is tested under plain Node.

The `redirect` transport must open an in-app WebView, not the system browser. The agent CLI's callback is bound to loopback on the Server host, so a client only completes that sign-in by observing the navigation and posting it to `POST agent/login/callback`; `Linking.openURL` hands the URL to Safari or Chrome and nothing comes back. A client must not open a sign-in link the user did not ask it to open.

Developer guides: `docs/developer-guide/workspaces/index.md`, `docs/developer-guide/repo/mobile-store-release.md` for the store pipeline, and `docs/developer-guide/agents/sign-in.md` for the sign-in transports.

## MCP

MCP is the primary automation interface for AI agents.

Agents should use MCP directly instead of shelling through the CLI when browser inspection, interaction, diagnostics, logs, screenshots, or Playwright generation are needed. Full guide: `docs/developer-guide/index.md` and the slice Generals.

Agent-Up MCP initialization instructions must tell clients to use `start_workspace` immediately when users ask to deploy, run, start, launch, serve, bring up, or open an app/workspace with Agent-Up; this means starting the managed development environment the Server hosts, not deploying to cloud infrastructure.

How the client names that workspace depends on whether it shares the Server's filesystem, so the instructions are selected per session in `McpEndpointSessionProvider.ConfigureAsync` and built by `AgentUpMcpGuidance`. A loopback caller gets the path-first advice and must not call `list_workspaces` or `get_workspace_status` first when the current repository/worktree is known. A non-loopback caller is told it shares no filesystem with the Server, to select a workspace id through `list_workspaces`, and that any path a tool returns is a location on the Server's host. A session pinned by a `workspace` claim is told it is pinned and has no selection step. Per-endpoint instructions describe their own slice and carry the same addressing rule; they must not contradict it. Do not write "local" where "the Server's" is meant.

# Configuration Rules

Every managed repository is described declaratively with `agent-up.json`.

Managed applications must not reference Agent-Up packages, SDKs, or APIs. Agent-Up injects runtime values through environment variables and process launch configuration. The first-party AgentUp.Mobile client is an explicit exception and may consume the state-free `@agent-up/audit` browser transport because it is itself an Agent-Up product client.

Legacy local application commands and legacy Docker `services` remain supported. Local application commands are executable-plus-arguments strings, not shell expressions; the Server launches them directly with an argument list and rejects shell chaining, redirects, variable expansion, and subshells. WrapLaunch sends an executable through an enabled runtime module's Nix environment only when that module `provides` it, so enabling `dotnet` and `docker` does not wrap Docs or Mobile `npm` through those shells. The generated `default.nix` for a `dotnet-sdk*` capability sets `DOTNET_ROOT` to that Nix SDK and unsets testhost `MSBuildSDKsPath` so `dotnet run` writes `runtimeconfig.json` and the apphost finds `libhostpolicy.so` under `shared/Microsoft.NETCore.App`. It also delivers `icu` and `openssl` and puts both on `LD_LIBRARY_PATH`: the runtime opens them with `dlopen` by soname rather than through a linked RPATH, so nixpkgs cannot patch them in, and an application missing either aborts at startup - globalization pointing at `aka.ms/dotnet-missing-libicu`, TLS with `No usable version of libssl was found`. The shell is `mkShellNoCC`: a capability shell runs tools rather than compiling C, and `mkShell` pulled the whole stdenv into every host that enabled a module. Named root arrays whose names match enabled runtime-kind module ids (including first-party `dotnet` and `docker`) bind through `IRuntimeCapability`; unknown extra keys and missing required extra keys fail. Technology version (`sdk`) is an input to `Deliver`. The Server exposes capability status to Desktop, CLI, and automation clients. Nix is a hard prerequisite on the host that runs the Server: runtime and agent capabilities deliver toolchains through it; forge capabilities do not. When Nix is missing, capability status and workspace start name Nix and https://nixos.org/download rather than reporting the capability as not enabled. `agent-up capabilities bootstrap` enables every built-in capability whose software is found.

The optional `commits.enabled` setting opts a repository into the Server-owned Git proposal queue. Its entries form a linear dependent stack in a private managed worktree and are stored as commits under Agent-Up namespaced refs without moving or committing the developer's branch. Enqueue runs the Verification rules for the proposed delta before recording the entry. Agents must continue dependent work at the managed queue worktree path returned by enqueue. Omitting the setting preserves the legacy independent patch queue during migration.

A local application entry may declare `install`, an executable-plus-arguments command (same allowlist and shell rejection as `command`) run to completion in the application's `path` before every launch of `command`. It has no separate "already installed" tracking: the Server reruns it on every start and restart and relies on the command itself being idempotent (`npm install`, `dotnet restore`, `pip install -r requirements.txt`). Output streams to the application console prefixed with `[install]`; a non-zero exit fails the start without launching `command`.

The root `desktopApplications` collection declares Linux GUI processes. Each entry follows the local application command, install, path, environment, environment-file, and port rules, uses the allowlisted `linux` runtime, and may additionally set a fixed `window.width` and `window.height`. The Server creates an isolated Xvfb display before launch, injects `DISPLAY` plus a private `XDG_RUNTIME_DIR`, X11-only toolkit variables (`GDK_BACKEND=x11`, `WAYLAND_DISPLAY=agentup-hosted-no-wayland`, `XDG_SESSION_TYPE=x11`), and a native library path so SkiaSharp and GUI toolkits can load when the Server itself was not started inside `nix-shell`. The process cannot attach to the workstation session. The Server owns framebuffer capture and input, and issues session-scoped viewer tickets to Desktop and Mobile. Desktop application validation uses generation-scoped framebuffer coordinates; stale-generation input is rejected.

The optional root `epicManager.allowedDomains` array lists exact external host names an epic manager may reach; it is read from the committed branch and grants nothing to any other member kind.

The optional root `display` object in `agent-up.json` is only for Desktop visuals. `display.name` overrides the workspace entry title and `display.branch` overrides the workspace entry subtitle. The root `name` is only the repository's name: it titles a workspace when it is registered, but a start does not rename an existing workspace after it, because several team members check out the same repository. These values must not change repository path identity, worktree path handling, Git branch detection, commit identity, audit identity, or process working directories.

User docs:

- `docs/user-docs/configuration/index.md`
- `docs/user-docs/configuration/reference.md`

# Port Allocation

The Server owns all ports.

Each workspace receives a dedicated contiguous port range. Applications consume only environment variables such as `WEB_PORT`, `API_PORT`, and `AUTH_PORT`.

Workspace guide: `docs/user-docs/workspaces/index.md`.

# Browser Model

Each workspace owns separate Desktop and Server headless browser profiles.

The Server manages headless browser lifecycle and stores automation state under `browser-profiles/{workspaceId}`. Desktop creates independent `NativeWebView` instances for HTTP port tabs. These surfaces do not share cookies, local storage, session storage, IndexedDB, cache, or navigation state.

User docs:

- `docs/user-docs/browser/index.md`
- `docs/user-docs/browser/validation.md`

# Browser Automation

AI agents interact with applications through Server-backed browser automation.

Prefer structured inspection and accessibility data over raw HTML. Every interaction should be recordable as an event that can later support diagnostics, workflow inference, and Playwright generation. Validation flows describe the user-meaningful route through the GUI and the visible expectations at each step, not implementation details; the Server persists versioned flows that agents can edit, re-record, replay in the Desktop WebView with staged mouse movement and attention pings, and export as port-independent Playwright tests for headless CI. Flows may declare `surface: Desktop` to target Agent-Up Desktop chrome through `testId` (Avalonia `AutomationId`) and named routes such as `workspace/git`; omitted `surface` stays Application. Desktop-surface replay runs on the Desktop window through `au-debug validate --surface desktop`. Every run writes `<out>/<flow-id>/report.json`, per-step PNGs, and `server.log`. A QA verdict must cite a step id and an artifact from that directory. Architecture tests fail a Desktop view whose interactive control lacks `AutomationProperties.AutomationId`. `surface: Mobile` names Agent-Up Mobile chrome with expo-router paths; `au-debug validate --surface mobile` replays those flows on the web export. Playwright export stays Application-surface only.

Developer guides:

- `docs/developer-guide/diagnostics/events.md`
- `docs/developer-guide/browser/validation.md`

# Diagnostics

Diagnostics are collected continuously by the Server and exposed to Desktop, CLI, and MCP clients.

Diagnostics include console output, JavaScript exceptions, failed network requests, performance timings, health information, and process status.

Managed application processes receive `AGENT_UP_AUDIT_ENDPOINT`,
`AGENT_UP_WORKSPACE_ID`, and `AGENT_UP_APPLICATION`. Frontend builds may expose
those values to `@agent-up/audit`; the endpoint must identify the orchestrating
Server's configured URL rather than assuming a fixed development or packaged port.
The Server owns ingestion, identity enrichment,
storage, and paginated per-application queries. Desktop renders that audit trail
with native Avalonia controls next to each application's Console tab.

Product crash reporting for Server, Desktop, CLI, and Mobile is separate from
workspace diagnostics. See `docs/developer-guide/repo/telemetry.md`.

Full guide: `docs/developer-guide/diagnostics/index.md`.

# Error Handling And Validation

Use structured application errors at host boundaries.

New code should convert known failures into safe errors with status, title, detail, and validation/error lists where appropriate. Do not allow raw infrastructure, browser, Docker, process, filesystem, or framework exceptions to leak directly through REST or MCP boundaries.

Guidelines:

- Convert provider/infrastructure exceptions at meaningful boundaries.
- Catch specific known exception types. Do not use bare `catch`, unfiltered `catch (Exception)`, or empty catch blocks; best-effort cleanup must log, return a typed result, or use a documented helper.
- When mapping operation cancellation to a timeout, verify the timeout `CancellationTokenSource` fired and preserve caller cancellation separately.
- Validate command runner inputs before process launch. Package smoke command execution must choose from allowlisted command names and must not pass executable paths or unchecked user-provided strings into `ProcessStartInfo`.
- Encode or otherwise canonicalize user-controlled IDs before using them in filesystem paths, and verify the resolved path stays under the owning storage root.
- Use `Path.Join` or an owning path-validation provider instead of `Path.Combine` for repository/runtime paths.
- Dispose local `IDisposable` values with `using`/`await using` unless ownership is intentionally transferred to a longer-lived object.
- Do not block on async work with `.GetAwaiter().GetResult()`, `.Wait()`, or `.Result` in production startup, UI, or composition paths.
- Do not add catch blocks at every layer.
- Validate transport/request models at host boundaries.
- Keep domain/runtime invariants in the owning slice.
- Prefer clear typed results or structured exceptions over stringly-typed failure handling.

Every validation rule that affects public behavior requires a focused test at the boundary where that behavior is observed.

# Testing

Any change to a project that has a corresponding test project must include test changes in the same commit.

This applies to every production/test project pair once created:

| Project | Test Project |
|---|---|
| `AgentUp.Server` | `AgentUp.Server.Tests` |
| `AgentUp.Browser.Streaming` | `AgentUp.Browser.Streaming.Tests` |
| `AgentUp.Sdk.Common` | `AgentUp.Sdk.Common.Tests` |
| `AgentUp.Sdk.Runtime` | `AgentUp.Sdk.Runtime.Tests` |
| `AgentUp.Sdk.Agent` | `AgentUp.Sdk.Agent.Tests` |
| `AgentUp.Sdk.Forge` | `AgentUp.Sdk.Forge.Tests` |
| `AgentUp.Capabilities.Abstractions` | `AgentUp.Capabilities.Abstractions.Tests` |
| `AgentUp.Capabilities.Common` | `AgentUp.Capabilities.Common.Tests` |
| `AgentUp.Capabilities.Dotnet` | `AgentUp.Capabilities.Dotnet.Tests` |
| `AgentUp.Capabilities.Docker` | `AgentUp.Capabilities.Docker.Tests` |
| `AgentUp.Capabilities.Codex` | `AgentUp.Capabilities.Codex.Tests` |
| `AgentUp.Capabilities.Cursor` | `AgentUp.Capabilities.Cursor.Tests` |
| `AgentUp.Capabilities.Claude` | `AgentUp.Capabilities.Claude.Tests` |
| `AgentUp.Capabilities.Opencode` | `AgentUp.Capabilities.Opencode.Tests` |
| `AgentUp.Capabilities.Github` | `AgentUp.Capabilities.Github.Tests` |
| `AgentUp.Capabilities.Forgejo` | `AgentUp.Capabilities.Forgejo.Tests` |
| `AgentUp.Desktop` | `AgentUp.Desktop.Tests` |
| `AgentUp.CLI` | `AgentUp.CLI.Tests` |
| `AgentUp.AUDebug` | `AgentUp.AUDebug.Tests` |
| `AgentUp.Verification` | `AgentUp.Verification.Tests` |
| `AgentUp.CommitPolicy` | `AgentUp.CommitPolicy.Tests` |
| `AgentUp.Tray` | `AgentUp.Tray.Tests` |
| `AgentUp.InstallerConfig` | `AgentUp.InstallerConfig.Tests` |
| `AgentUp.TestAgents` | `AgentUp.TestAgents.Tests` |
| `LocalInstaller.Core` | `LocalInstaller.Core.Tests` |
| `LocalInstaller.App` | `LocalInstaller.App.Tests` |
| `LocalInstaller.Packaging` | `LocalInstaller.Packaging.Tests` |
| `LocalInstaller.Smoke` | `LocalInstaller.Smoke.Tests` |

`AgentUp.Architecture.Tests` is a dedicated ArchUnitNET/NUnit project for executable architecture and review-hygiene rules over source owned by the Agent-Up repository. It validates production project dependency ownership, feature/type-folder layout, shared-folder layout, concrete controller boundary presence for slices with inbound traffic, controller dependency construction rules, controller separation from providers/repositories/factories, controller and service sibling-slice boundary usage, controller method complexity, nested production type bans, feature test-kind coverage, error-handling hygiene, path/disposable/async safety, test taxonomy rules, test data builder requirements, per-test assertion limits, fixture setup debt, MCP endpoint tool-allowlist completeness, and verification path-rule coverage for every production and test project. LocalInstaller source architecture is tested in the sibling LocalInstaller repository. Keep architecture and generic source hygiene rules in the owning repository instead of burying them in product E2E tests.

`AgentUp.Tests` is a separate cross-product E2E project that exercises the full Desktop application and shared Installer application through platform fixture adapters. Desktop browser behavior that only exists once a real WebView engine and a real platform storage provider are involved — the WebView upload bridge and OAuth sign-in through redirects and native popups — belongs here rather than in headless tests, and must substitute only the modal dialogs and native engine callbacks a CI runner cannot drive. Linux uses `AgentUp.Fixtures.Linux` with Xvfb and WebKitGTK: the adapter always starts a private Xvfb, `XDG_RUNTIME_DIR`, and session bus, imports `PATH` and native libraries from `nix-shell shell.nix` on a NixOS host so IDEs do not need extra env vars (`AGENTUP_E2E_IMPORT_NIX_SHELL` overrides the host check; anywhere else the system GTK/WebKit are used, because mapping the Nix closure beside the libraries Avalonia already loaded segfaults the test host), and Avalonia is forced onto X11, so a developer workstation's Wayland/X11 session is not reused. Set `AGENTUP_E2E_USE_SESSION_DISPLAY=1` only to debug against the real display. macOS uses `AgentUp.Fixtures.MacOs` and isolates test home and temporary storage. Windows uses `AgentUp.Fixtures.Windows` and isolates WebView2 profile storage through `WEBVIEW2_USER_DATA_FOLDER` only: it must leave `LOCALAPPDATA` and `APPDATA` pointing at the real profile, because redirecting them isolates nothing Desktop stores -- `Environment.GetFolderPath` asks the shell rather than the environment on Windows -- while the WebView2 browser process does inherit them and never finishes starting from an empty profile root, which hangs the UI thread before any test runs. Isolating Desktop's own storage on Windows needs a storage-root override in the product, which does not exist yet. Platform-specific canary tests enforce both isolation contracts; successful native Avalonia/WebView startup proves the hosted desktop session itself. Both start Avalonia against the native desktop/WebView backend available on the CI runner. These tests are the Native legs of the Desktop CI job: Desktop · Native Linux runs them from source, while the macOS and Windows legs publish a framework-dependent NUnitLite runner for their own runtime and execute it against the .NET runtime those jobs install, so Desktop waits for no other job. macOS CI runs the project through its NUnitLite executable entry point so Avalonia Native initializes on the process main thread while still exercising the same test fixtures and native WebView.

Runtime capability E2E (`Category=RuntimeCapabilityE2E`) starts the repository-root `agent-up.json` from Desktop after enabling the `docker` and `dotnet` modules, then replays the recorded Example Web validation flow. That is the proof those capabilities hosted Postgres and the .NET API in the same workspace as Docs, Example Web, and Sample Desktop. CI runs it in the Backend · Runtime capabilities leg, which gates the release through Behavior matrix and nothing else: it installs a .NET SDK closure, npm trees, Chromium and Postgres before its first assertion, and blocking every native test behind it delayed work it does not verify. The job sets `AGENTUP_SKIP_DEV_AGENT_BOOTSTRAP=1` so `shell.nix` does not download the Cursor, Codex, or Claude ACP adapters, which this job never enables. It is excluded from the 180-second E2E watchdog, the default GUI `AgentUp.Tests` filter, and native macOS/Windows `AgentUp.Tests` runs. Almost all of its wall-clock time is spent in the fixture before the first assertion, so the job runs it at detailed console verbosity and with `--blame-crash`: the fixture prints each stage it reaches, and a test host that dies leaves both that trail and a dump in the uploaded results. A stage line goes to `TestContext.Out` as well as `TestContext.Progress`, because Progress alone never reaches the job log at default verbosity. Desktop `POST /start` waits until Nix, Docker, npm install, and Sample Desktop Xvfb finish; the fixture does not hold the Avalonia UI thread for that call, heartbeats application state while it is in flight so a local Rider run does not look hung, and it prewarms the pinned `dotnet`/`docker` Nix closure plus `postgres:16` the same way the CI script does. Every wait that can time out fails with the five application consoles attached, and stops early once the Server reports an application `Failed` - a port poll alone spends its whole deadline on a process that aborted in the first second and still names neither the application nor its error.

Loop CPU-inference coverage (`Category=LoopInference`) drives the Server loop kernel against `test-agent-infer`, a locally-inferring ACP agent in `AgentUp.TestAgents` that loads a SHA-256-pinned Qwen2.5-1.5B-Instruct GGUF through LLamaSharp's CPU backend. Hard invariants (drained permission queue, released prompt gate, bounded transcript, typed terminal, recorded rule ids) fail the run with zero tolerance. Pooled task-completion outcomes are compared to `loop-coverage/baselines/cpu-inference.json` with a declared relative tolerance. Scenario JSON under `loop-coverage/scenarios/` does not name an agent, so the same files can drive CPU inference on every change and `test-agent-scripted` on demand. The seed is printed as `loop-inference seed=` and replayed through `AGENTUP_LOOP_INFERENCE_SEED`. CI runs it in the Backend · Loop on CPU inference leg through `./.github/scripts/run-loop-inference.sh`. That check is `slow` and `ciOnly`, excluded from the test-kind watchdog, `run-dotnet-tests.sh`, and the fast `server` / `test-agents` suites. Inference packages stay in `AgentUp.TestAgents`; shipped Server, Desktop, and CLI take no llama.cpp dependency.

OpenCode inference (`Category=OpencodeInference`) runs the real OpenCode binary through the built-in OpenCode capability against `test-model-server`, for one unattended author iteration under a permission policy, and requires the file it was asked to write, the policy's rule id, and every loop invariant. The same category also drives a published Server process only over REST and the agent event stream: enable OpenCode, save endpoint, token, and model, start a session, answer the permission request with Allow once, and require the file. The model server demands the saved token, and a wrong one must send the person to OpenCode's settings. A third journey requires an `agent-up-*` MCP tool call and a steering message sent mid-turn that runs as the next turn. `./.github/scripts/run-opencode-inference.sh` installs the `@opencode/cli` release `OpencodeNixPackageProvider` pins, publishes the Server, and starts the model server with a per-run token; `OpencodeContainmentTests` swaps in a scripted model that calls exactly the tool a test names, and requires a hostile repository or an approved hostile command to fail. CI runs it in the Backend · OpenCode on CPU inference leg, which shares the CPU-inference leg's GGUF cache. It is `slow` and `ciOnly`, and excluded from the same fast suites as `LoopInference`.

Agent MCP (`Category=AgentMcpE2E`) runs a Server from the test output with the sandboxed `test-agent-scripted`, which drives it only through the MCP servers it is offered: it starts a real application with `start_workspace`, then navigates, inspects, clicks, and waits on it in the real headless browser, and queries audit and training. It also requires that the session lists and reaches only its own workspace, and that a dev reviewer reads status and starts the app but is refused the browser, `enqueue_commit`, and `submit_work`. `./.github/scripts/run-agent-e2e.sh` runs it with `AgentSandboxE2E`, publishing the test agents and taking bubblewrap and Chromium from Nix. The OpenCode inference category holds the live counterpart: the CPU model starts the app and opens it in the browser through the same tools.

Agent sandbox (`Category=AgentSandboxE2E`) starts a shell through `BubblewrapAgentSandboxProvider` with real bubblewrap and requires the kernel to refuse a dev reviewer's write to its clone and an author's write to `.git`, and that no agent sees the Server data directory, another workspace, or a Server secret in its environment. `./.github/scripts/run-agent-e2e.sh` supplies bubblewrap from Nix; CI runs it in the Backend · Agent sandbox leg, one category per leg (`run-agent-e2e.sh AgentSandboxE2E`). It is `slow`, requires `dotnet` and `nix`, and is excluded from the same fast suites. The OpenCode journeys also run the published Server with bubblewrap on its PATH, and one requires a dev reviewer's OpenCode to fail an approved write.

External access (`Category=ExternalAccessE2E`) runs a published Server against a real nginx edge that routes a staged frontend, its API, and an unlisted admin site by host name, resolved through `/etc/hosts`. The epic manager must reach the two allowlisted names from the headless browser, the page's own fetches, and a hosted desktop application, and be refused the third; every other member kind is refused all three, and an uncommitted allowlist entry grants nothing. `./.github/scripts/run-external-access-e2e.sh` starts nginx and Chromium; CI runs it in the Backend · Epic manager external access leg. It is `slow` and `ciOnly`, requires `docker` and `nix`, and is excluded from the same fast suites.

Team Forgejo (`Category=TeamForgejoE2E`) runs one published Server with an author, a dev reviewer and a PM reviewer against a real Forgejo container. Bob and hector are the sandboxed `test-agent-scripted` answering the Server's prompts from a playbook (`AGENTUP_SCRIPTED_PLAYBOOK`, declared through `Agents:<id>:Environment`): the first play whose phrases a prompt contains writes its files and makes its MCP calls. Lucy is the in-process reviewer on a scripted Ollama `/api/chat` the test hosts, which reads her task, takes a screenshot and approves with it. The test requires the issue assigned to the author, the proposal from `agent-up/issue-<n>`, hector's finding at its line, the fix going back to the same two reviewers as revision 2, both approvals on its head, the screenshot attached to the product review, and the reviewer's workspace stopped. `./.github/scripts/run-agent-e2e.sh` runs it with a 15-minute hang budget.

Loop soak (`Category=LoopSoak`) drains hundreds of scripted assigned-issue tasks and asserts bounded memory, handles, threads, and transcript size. It is `slow` and `ciOnly`, excluded from the same fast suites, and CI runs it through `./.github/scripts/run-loop-soak.sh`. Concurrency and restart for at least three autonomous workspaces on one Server stay in the normal E2E tier. `loop-scripted` is the fast check over `AgentUp.TestAgents.Tests` `Features/Scripted` plus Server `ScriptedLoop` Provider tests.

Forgejo live-host coverage (`Category=ForgejoE2E`) starts a digest-pinned Forgejo container on the test runner and drives the first-party `forgejo` module plus the Server Forge slice against it. Repositories, issues, proposals, comments, reviews, statuses, ref updates, open milestones as epics, and the issues hanging off a milestone are created per test. Missing Docker fails the suite rather than skipping it. The check is `slow` and `ciOnly`, requires `docker`, and is excluded from the test-kind watchdog, `run-dotnet-tests.sh`, and the fast `server` / `capabilities-forgejo` suites. CI runs it through `./.github/scripts/run-forgejo-e2e.sh`. GitHub remains recorded-HTTP only.

Changes to packaging, installers, CI payload staging, Desktop startup, browser/WebView hosting, or installed app layout that can affect the delivered Desktop or InstallerApp runtime must run the relevant project tests and `AgentUp.Tests` in the same verification pass. Do not claim completion for those changes after only running the package, installer, or app unit test projects.

After every task that touches any production project, run the architecture tests before reporting completion:

```
./au-debug test architecture
```

All architecture rules must pass. Fix any violation before considering the task done. Do not move on, commit, or report success while architecture tests are failing.

`AgentUp.Mobile.E2E` is the mobile end-to-end project. It drives agent sign-in on a real iOS simulator (Detox, `macos-latest`), a real Android emulator (Detox, `ubuntu-latest` with KVM), and the installable web export (Playwright), against a real Agent-Up Server process, the real test agent CLIs from `AgentUp.TestAgents`, and the real identity provider behind them. Nothing in it is in-process, headless-only, or faked.

The app it drives is `AgentUp.Mobile.E2E.App`: the real `AgentUp.Chat` and `AgentUp.AgentAuth` modules mounted with nothing around them. It exists so the suite tests sign-in rather than navigation - reaching the chat in the full client took four taps through the sidebar, a workspace list and a dashboard, every one of them a way for an unrelated change to fail this suite - and so the app it compiles is small enough to build often. The code under test is the same module the shipping client mounts; only the shell around it is missing.

`AgentUp.Chat` is that module: the transcript, the permission prompts and the subscription sign-in, with no import from any app. Which workspace, which Server, and an optional Git changes panel all arrive as props, which is what lets the client and the harness run one implementation instead of two. Shipping Mobile mounts the chat without that panel. It reaches a Server through `AgentUp.ServerClient`, the transport the client's own slices use.

The disposable native sign-in harness permits cleartext traffic only so its Android emulator and iOS simulator can reach ephemeral Server and identity-provider processes on the CI host. That plugin sets `usesCleartextTraffic` and writes a network-security-config that allows `10.0.2.2` and loopback; a generated config that forbids cleartext wins over the manifest flag on API 28+. Production Mobile transport policy must not inherit that exception. Android Detox then `reverseTcpPort`s the Server and identity-provider ports and points the client at `http://localhost`. QEMU's `10.0.2.2` NAT ConnectException'd on hosted emulators, and cleartext to `127.0.0.1` is forbidden because Android ignores IP literals in domain tags; either failure leaves the picker prompt with no agent buttons. Each case reverses those ports again before it launches the app, and `detox/environment.js` makes Detox's reverse removal treat an already-gone listener as removed: a hosted emulator that drops its adb transport loses every reverse, and Detox's cleanup of its own port then failed in an unawaited handler and turned every later case red.

Both modules are consumed as `file:` dependencies and ship TypeScript sources, so every app that mounts them needs the `metro.config.js` dedupe they come with: Metro resolves a symlinked package's imports from its own `node_modules` first, and a second copy of `react` there means the module's hooks read a different dispatcher than the app rendered with and throw on mount. `AgentUp.Mobile.E2E/pwa/mounts.spec.mjs` is what catches that, because it happened.

`plugins/withoutReleaseLint.js` turns off lint's release checks there. `assembleRelease` runs lintVital, which reads every proguard file the variant declares and, on a hosted runner, walks into `/home/packer` - the image builder's home directory, not readable by the runner - so the task cannot succeed. This app is never shipped, so lint has nothing to protect in it; the real client keeps its own lint untouched.

Its androidTest manifest comes from `AgentUp.Mobile.E2E.App/plugins/withDetoxAndroidTestManifest.js`. androidx.test's `InstrumentationActivityInvoker` declares three activities with intent filters and no `android:exported`, which anything targeting Android 12 or higher must state explicitly, so the merge fails and the test APK is never assembled. The androidTest source set's manifest is the highest-priority one for that APK, so stating it there settles the merge whatever version of androidx.test is resolved - and the version arrives transitively through Detox, so it is not ours to pin.

`plugins/withDetoxAndroidTestR8.js` turns off Expo 58's release minify for this harness (`android.enableMinifyInReleaseBuilds=false`). Minify first fails `:app:minifyReleaseAndroidTestWithR8` because RN 0.88 removed `com.facebook.react.bridge.NotThreadSafeBridgeIdleDebugListener` and Detox 20.42 still implements `BridgeIdlingResource` against it; `-dontwarn` on the androidTest APK is the R8 remedy, and `-keep` cannot resurrect a class that is gone. Once that APK builds, Detox hangs at `launchApp` waiting for the instrumentation ready message, because it reaches React Native through reflection and a minified release strips that. Detox's documented keep list is `proguard-rules-app.pro`; this plugin still attaches it, but the harness is never shipped so minify stays off rather than retaining RN in a disposable APK. Native launch already sets `detoxEnableSynchronization: 0`, so the idle listener is not used. The real client keeps its own minify settings.

Native Detox launches the harness with `agent-up-chat://connect` so the Server origin and workspace arrive without typing into the connect form. Android Fabric's `replaceText` does not fire `onChangeText`, which left Connect as a no-op and the suite waiting for a picker the chat never mounted. When the form is filled, wait until both fields hold the typed values and dismiss the iOS keyboard before Connect: a tap that lands on the keyboard leaves the form mounted. The installable-web suite still fills the form because Playwright's fill does. After launch the native suite waits for the picker button, the connect form, or the picker prompt as a condition; a 500ms peek at the form after the picker timed out skipped Connect when the deep link missed. A blank frame stays in that wait until the deadline. Relaunching on the first empty snapshot interrupted a deep link that had already connected, and Detox then waited on the connect form while the event stream kept the app busy. A picker prompt with no agent buttons after that wait is a failed first `getAgent` (iOS showed `Agent event stream returned 404` and never listed Codex): re-deliver the connect URL so Chat remounts. The following picker wait polls short visibility checks with synchronization off; iOS first `launchApp` can ignore `detoxEnableSynchronization: 0`, and a single 60s `waitFor` then waits for idle while the chat stays busy. Choosing a sign-in method reads the session after authenticate until the challenge carries a sign-in URL, so the Open button does not depend on an event-stream frame Detox may not deliver. The method-button tap uses the same 60s visibility budget as Open: iOS Detox can still be laying out after the Server already reports that sign-in is required. The picker wait after a connect or a recovery is 120s: on a three-core macOS runner that has just reinstalled the app, the Server's first `getAgent` answer has arrived more than a minute after launch, and a recovery remount cancels whatever request was already in flight.

Detox synchronises on the app being idle, and the chat holds an event stream open for its whole life, so `detox/signIn.test.js` excludes that stream from synchronisation with `detoxURLBlacklistRegex` on the same `launchApp` that mounts the chat. `setURLBlacklist` after launch is too late once the stream is already open: Detox waits for an idle that cannot come. Nothing else relies on that heuristic here - every wait in these suites is a condition on Server state or on an element being visible.

The harness app carries `@config-plugins/detox`, and Android does not run without it. `expo prebuild` generates a plain Android project with no instrumentation: no `androidTest` source set, no `testInstrumentationRunner`, no Detox dependency - so `assembleAndroidTest` produces nothing and every run dies with "Failed to find the app binary". The plugin injects exactly those, plus a maven repo pointing at the npm-pinned copy of Detox so `com.wix:detox:+` resolves to the version the lockfile names. Its peer range still says expo ^53, which is stale metadata rather than a real incompatibility, so the app's `.npmrc` sets `legacy-peer-deps`; what it generates is verified by prebuilding and reading the project, not assumed. Detox's Android gradle command is `:app:assembleRelease :app:assembleAndroidTest`; an unscoped `assembleAndroidTest` also packages every library module's debug androidTest APK, which this suite never installs.

Sign-in runs in `ci.yml` as Mobile · Sign-in on the installable web, Mobile · Sign-in on Android and Mobile · Sign-in on iOS, on every pull request and every push to `main`, with no path filter: the Server drives every one of these sign-ins and the test agents implement them, so a change to either is exactly what this suite exists to catch. Sign-in on iOS launches `AgentUp.Mobile.E2E.App`, not the shipping client. **Mobile · Boot the iOS client** is the job that builds and launches shipping `AgentUp.Mobile` on an iOS 27 simulator and fails on the TestFlight-class `RCTTurboModule` abort.

`AgentUp.TestAgents` publishes one binary launched through a per-agent shim: `test-agent1` (loopback redirect, the `codex login` shape), `test-agent2` (device code, `codex login --device-auth`), `test-agent3` (pasted code with an unterminated prompt, `claude setup-token`), `test-agent4` (silent polling, `cursor-agent login`), `test-agent-infer` (local CPU llama.cpp, no sign-in), `test-agent-scripted` (declared-turn ACP with no inference and no sign-in; a prompt that is a `{"mcp":[...]}` directive makes it call those tools on the MCP servers it was offered, because the sandbox does not pass the environment its script would otherwise come from), `test-model-server` (not an agent: the same pinned in-process model served as an OpenAI-compatible `/v1` HTTP API and Ollama's `/api/chat`, which the in-process `ollama` agent speaks, printing its base URL as the first stdout line; `--api-key` makes it refuse requests without that bearer token), and `test-idp`. Sign-in agents speak real ACP v1 over stdio and refuse `session/new` until they hold a credential. Device-code and silent-poll login retry a timed-out or dropped identity-provider poll; `HttpClient` timeout is exit 3 (unreachable), not 130 (SIGINT). Caller cancellation still exits 130. `test-agent-infer` and `test-agent-scripted` advertise an empty `authMethods` list so `session/new` is immediate. There are four sign-in shapes but only three agent kinds, so the loopback-redirect and device-code agents share the Codex slot and the stack starts twice rather than letting them collide.

Each stack's Server is pointed at the runner's own Chrome through `Browser__ExecutablePath` (`hostBrowser` in `harness/stackConfig.mjs`). Every case starts a Server on a fresh data directory, and a Server with no browser configured downloads and unpacks Chrome for Testing into it at startup - four times a run, each while the simulator was installing the app. The suite never drives the Server's browser.

Every process the harness starts is watched by `AgentUp.Mobile.E2E/harness/supervise.mjs`, because a stack that fails to come up has to say why. Without it a process that dies on startup looks exactly like a slow one: the wait runs its full minute and reports `fetch failed`, which is true and useless - and that is precisely how one run lost the identity provider and left nothing behind to explain it. What each process said is kept and reported, and its death ends the wait at once instead of a minute later.

These tests must not be flaky, and that is enforced rather than hoped for. No fixed delays: `AgentUp.Mobile.E2E/scripts/forbid-sleep.mjs` fails the build on `setTimeout`, `device.sleep`, or `page.waitForTimeout` outside the wait helper, and every wait is a condition plus a deadline that names what it was waiting for. The Detox Jest `testTimeout` must outlive the pasted-code wait budget, or Jest kills the test with a nameless timeout. The method button wait must outlive schedule rendering the session, because Detox synchronization is off and the picker tap returns before the client applies `authentication_required`. A free-port check that binds and closes leaves TIME_WAIT; the identity provider then dies with address already in use, so the harness probes by connecting and retries a bind failure on the next port. Approval is a control-plane call to the test identity provider at a moment the test chooses, never a wait on a polling interval and never a click driven into a browser's DOM. Ports are ephemeral, versions are pinned (simulator runtime, system image, API level, Detox, Playwright), app state is reset per case, and there are no retries: a retry hides a flake instead of surfacing it. Android's pre-test wake script keeps the powered emulator awake and disables its screen timeout before checking focus, so the screen cannot lock while the harness starts its processes and leave Espresso attached to a root without window focus. A focused window is not ready if it is an Application Not Responding dialog or the Google first-run wizard; those are dismissed and the wait continues until a normal window holds focus. When the focused ANR is the launcher, Home is not sent, because that key relaunches the same dialog over the app.

The Sign-in legs need no other job, and each publishes the Server and test agents itself instead of taking an artifact from Build. That publish runs while the job is already provisioning an emulator or an Xcode toolchain; an artifact dependency would serialise the mobile suite behind the slowest jobs in the pipeline.

The three end-to-end jobs hold a runner for tens of minutes, one of them macOS. They run on every pull request and every push to `main`, with no path filter: a suite that decides for itself when to run cannot be used to gain confidence in a change, because a green pipeline stops distinguishing "passed" from "never ran". What bounds them instead is the cache - an unchanged client reuses the app it already built - and the workflow's `concurrency` group, which cancels a pull request superseded by a newer commit and never cancels `main`.

`AgentUp.AgentAuth/dist` is committed, as `AgentUp.WebAudit/dist` and `AgentUp.DesignSystem/dist` already are: Cloudflare Pages builds the web client through `build:cloudflare` in its own Node image and cannot build sibling packages first. Source · TypeScript suites rebuilds it and fails on any diff, so the committed output cannot drift from its source.

Expo generates `AgentUp.Mobile/ios/` and `AgentUp.Mobile/android/` during those jobs and they stay uncommitted. `.github/scripts/install-mobile-deps.sh` installs mobile dependencies for CI without the `nix-shell` wrapper the repository npm scripts use: those runners have no Nix and do have Xcode and Android toolchains that the wrapper's replaced `PATH` would break. It runs the same underlying commands, including `AgentUp.DesignSystem/scripts/build.mjs --check` so stale committed design-system outputs fail instead of being rewritten; only the shell wrapper is skipped. This is the second documented exception alongside `build:cloudflare`.

Changes under `AgentUp.Mobile/` must run `./au-debug test mobile` (typecheck, tests, web export, and the browser-SSO example HTTP tests). Add focused client tests with new behavior once the corresponding test boundary exists; a static export alone must not substitute for behavior tests. `npm test` discovers `src/features/**/*.test.ts` recursively so a new feature's tests run without editing the script. `AgentUp.Architecture.Tests` `MobileFeatureTestCoverage` fails a `src/features/<slice>` that has production TypeScript outside `components/` with no tests, and a `providers/` folder whose production files have no sibling tests. React context controllers and Expo hooks stay thin and delegate to those providers. Component rendering is not gated: do not add `react-native-testing-library` for product screens; extract decisions into providers instead. The `mobile` check's `inputs` include `AgentUp.DesignSystem` because `npm test` runs the design-system `--check` build. WebAudit `npm test` runs in Source · TypeScript suites on every pull request, not only the release publish step.

Every public mobile npm script must invoke its Expo or TypeScript command through the repository `shell.nix`, except `build:cloudflare`, which runs the shared web-export entrypoint directly in Cloudflare Pages' Node.js build image. The Mobile store legs and Mobile release in `ci.yml` also invoke Expo from `AgentUp.Mobile` and Fastlane from the repository root on GitHub-hosted runners that do not enter `shell.nix`; do not add matching public npm scripts. Do not add other duplicate direct or `:nix` script variants. Expo commands must use the local `node_modules/.bin` CLI, and TypeScript commands must use `npx`; `nix-shell` replaces `PATH`, so a bare `expo` or `tsc` binary is not available. Keep Node.js, `zip`, `unzip`, `NIX_LD`, `patchelf`, the DotSlash DevTools preparation, and the React Native DevTools Electron runtime libraries in `shell.nix` so NixOS launches use the same reproducible environment.

Mobile development servers use Expo LAN mode so Metro is reachable through the host network. Production web builds must export through Metro. Keep the web manifest and install icons under `public/` synchronized with the exported PWA. A custom `src/app/+html.tsx` must render `bodyNodes` from `useServerDocumentContext()` so the static HTML includes the client bundle.

Forbidden:

- Changing production behavior without updating or adding tests for that behavior.
- Adding REST endpoints or MCP tools without tests for the new contract.
- Changing request/response/resource shapes without updating tests.
- Removing behavior without removing or updating tests that covered it.
- Claiming completion while relevant tests are missing, skipped, or known broken.
- Claiming completion for packaging, installer, Desktop, browser/WebView, or installed-layout changes without running the native-display `AgentUp.Tests` project unless the platform lacks the required native display dependencies; in that case, report the missing dependency and the exact CI-shaped command that still needs to run.

## Test Structure

Tests should follow the same feature/slice layout as production code.

Architecture rules belong in `AgentUp.Architecture.Tests`. Use ArchUnitNET for assembly/type dependency rules and focused filesystem/source checks for physical layout rules ArchUnitNET cannot observe. Root-level test support folders are limited to documented support areas such as `Support/`, `Fixtures/`, `Fake/`, `Architecture/`, or root `E2E/`; test-kind folders such as `Controller/` and `Benchmark/` must stay under `Features/<Slice>/`.

Feature slices with `Controllers/`, `Services/` or `Models/`, and `Providers/` should have matching `Controller/`, `Unit/`, and `Provider/` test-kind coverage. Existing gaps are tracked as explicit architecture-test debt; new or expanded slices must not add to that baseline.

Every production project owns a test project of the same name plus `.Tests`, so a change to
it selects one suite rather than being covered incidentally by another project's tests. The
exception is `AgentUp.InstallerApp`, `AgentUp.Packaging`, `AgentUp.PackageSmoke`, and
`AgentUp.AUCheck`. The installer projects are a `Program.cs` handing manifests to a
LocalInstaller builder, with nothing to assert but the builder chain itself. `au-check` is a
`Program.cs` that starts the verification host; resolution stays in `AgentUp.Verification`.
`ArchitectureFixture.CompositionOnlyProjects` names them and
`EntryPointProjects` holds them to that shape - a file with logic in one of them fails the
rule, so the code moves to a tested project or the project gains a test project and joins
`ProductionProjects`.

A type does not get tested from another project's suite because that suite happens to
reference it. `RepositoryDotEnv` lived in `AgentUp.InstallerConfig` and was tested from
`AgentUp.Server.Tests/Features/Authentication/`, which left its parsing rules almost
entirely unexercised and meant a change to it selected no suite that was actually about it.
Tests belong with the project that owns the type.

```text
AgentUp.Server.Tests/
  Features/
    Workspaces/
      HTTP/
      Unit/
      Repository/
    Applications/
      HTTP/
    Processes/
      Unit/
      Provider/
    Browser/
      Provider/
      Unit/
    Orchestration/
      Controller/
      Unit/
      Provider/
      HTTP/

AgentUp.Desktop.Tests/
  Features/
    Workspaces/
      Headless/     (Avalonia headless tests for sidebar/workspace-list UI)
      Unit/         (ViewModel unit tests, no UI)
      Provider/     (tests for low-level providers, filesystem/project-icon adapters, and similar boundaries)
    Applications/
      Headless/     (Avalonia headless tests for application panel UI)
    Console/
      Headless/     (Avalonia headless tests for console output panel UI)
  Support/          (AppDriver, SidebarDriver, ContentDriver, DesktopDomain, builders)
```

## Test Strategy

Use layered tests with clear ownership:

- Unit tests verify domain/runtime rules and edge cases.
- Controller tests verify slice-external communication boundaries such as controllers, command parsers, CLI command surfaces, MCP tools, and MCP resources with repositories and providers mocked or faked.
- HTTP tests verify REST routing, model binding, validation, status codes, and response shapes.
- Repository/infrastructure tests verify persistence behavior with realistic storage dependencies when practical.
- Provider tests verify low-level external behavior in isolation, including filesystem providers, command/tool providers, environment providers, platform adapters, package writers/stagers, probes, generated directory state, and process-style command shapes. Temp directories are allowed when the provider boundary requires them. A capability's `Launch` or `Host` result is the launch contract; there is no manifest fallback. These tests must not skip based on whether a CLI is present.
- Performance gates cover only repeated hot paths with stored numeric baselines: streamed pointer-input decoding, live agent-event framing, and Mobile transcript/Git-tree projection. .NET gates compare BenchmarkDotNet mean time and allocation against versioned baselines; Mobile compares trimmed timing samples against its versioned baseline. A gate fails above its declared relative tolerance. Exact-file path rules select the relevant `slow` check, and CI runs every gate. Do not add one-shot, constant-return, OS-counter, no-op-provider, or external-I/O microbenchmarks; profile or soak-test those workloads instead.
- Headless tests verify Avalonia UI behavior without native display dependencies.
- End-to-end workspace lifecycle tests should be few and prove full integration across Server, process management, ports, diagnostics, and browser state.

`Unit/` tests must not use real filesystem, process execution, sockets, current-directory mutation, or environment mutation APIs. If a test needs `File.*`, `Directory.*`, `Path.GetTempPath`, `Process.Start`, `ProcessStartInfo`, `Directory.SetCurrentDirectory`, `Environment.SetEnvironmentVariable`, `TcpListener`, `TcpClient`, or `Socket`, put it in `Repository/`, `Provider/`, `HTTP/`, `Headless/`, or `E2E/` according to the behavior being observed.

Avoid duplicate tests that assert the same rule through multiple layers.

## Test Authoring

Test data is built through builders, not production constructors. `AgentUp.Verification.Tests`
is the worked example; [Testing](docs/developer-guide/repo/testing.md) has the detail. In short:

- Each test project keeps its builders and its shared domain vocabulary in `Support/`:
  `ServerDomain`, `CliDomain`, `DesktopDomain`, `DebugDomain`, `VerificationDomain`. Tests
  name workspaces, applications, ports and commits through that vocabulary instead of
  repeating literals, so a reader can tell whether two tests mean the same thing.
- A production DTO or model with more than three constructor parameters, built more than
  fifteen times in one test project, must have a `Support/<Type>Builder.cs` in that project.
  Once a builder exists nothing else in the project constructs that type, implicit `new(...)`
  included. `TestDataBuilders` enforces both halves.
- Variation is a call on the builder, not another shared fixture method: "the same workspace
  but stopped" is `DesktopDomain.Workspace().Stopped()`.
- A test method asserts at most ten times. `TestAssertionDensity` enforces this; above it a
  test is covering more than one behaviour and a failure stops saying which broke.
- New fixtures arrange their subject inside the test, through a local helper taking explicit
  parameters, rather than in `[SetUp]` or `[OneTimeSetUp]`. `TestFixtureSetup` holds the line
  over a ratchet baseline of the fixtures that predate the rule. `[TearDown]` is unaffected.
- Composition helpers such as `ServerTestComposition` compose services only, never test data,
  and take every parameter that changes behaviour under test explicitly rather than defaulting
  it internally.
- Desktop headless tests share one Avalonia session. The assembly test action closes all
  `AppDriver` windows after each test, releasing timers and subscriptions without rebuilding
  the dispatcher or compositor.
- Cover platform and CI branches through an injected capability provider, not `Assume.That`,
  `Assert.Ignore`, or another runtime skip: a test that decides it does not apply reports success
  without running. The runtime-skip baseline is empty; do not add entries.

NUnit tests default to a 30-second per-test timeout from `coverlet.runsettings`. That file also excludes compiler-generated Avalonia XamlIl helpers so Coverlet can write Cobertura XML after Avalonia 12.2. Tests that must run longer, such as capability CLI smoke and native-display E2E, set `[Timeout]` / `[CancelAfter]` on the fixture or method. A 1-minute testhost hang dump aborts a stuck session so a single hung test cannot run forever; it is not a 1-minute budget for a full project run.

CI additionally enforces Linux Release wall-clock budgets in the Source · test-tier budgets leg: 60 seconds for the combined Server/Desktop `Unit` tier, 90 seconds for `Provider`, and 180 seconds for cross-product `E2E`. The watchdog gives a background Chromium installation at most 120 seconds, runs display-dependent Provider and E2E tests under Xvfb, rejects filters that execute zero tests, and uploads TRX diagnostics. Update a budget only from a recorded CI baseline and explain the changed workload; never raise it merely to make a regression green.

# Verification

Verification resolves Bash through `PATH` on Unix so Nix hosts do not require `/bin/bash`. Shell metacharacters in check arguments, including compound .NET test filters, must be quoted in the configured command.

The JSON field contract lives in `docs/user-docs/configuration/reference.md`. The MCP and CLI surface summary lives in `docs/developer-guide/verification/index.md`.

Test selection is not an agent decision. The `verification` section of `agent-up.json` maps
changed paths to named checks through static glob rules, and the runtime resolves them; an
agent can see the required set but cannot narrow it.

Use the MCP verification tools on the `/mcp/verification` server:

| Tool | When |
|---|---|
| `plan_verification` | See which checks the current changes require, and which rule selected each |
| `run_verification` | At the end of a task, before enqueueing commits. Runs every required check and records a receipt per check |
| `run_verification_check` | Re-run one check by id after a targeted fix |
| `guard_verification` | Report whether every required check has a passing receipt matching the current file contents |
| `export_verification` | Read a report of what was proven about this revision. Evidence to show, never an input to the guard |

`agent-up verify coverage` has no MCP tool of its own: it runs as the `patch-coverage`
check inside `run_verification`, so an agent gets it automatically rather than choosing it.

Developers use the CLI equivalents: `agent-up verify plan`, `agent-up verify run [<check-id>]`,
`agent-up verify guard [--run] [--format hook]`, and `agent-up verify export`.

`au-check` is the portable host of that same resolver. `AgentUp.AUCheck` is composition-only;
`CheckPlanProvider` is the only type that resolves checks, and both hosts print plan lines
through one formatter. Commands are `plan`, `run`, `run <check-id>`, `guard`, `coverage`, and
`slices`. `--repo` defaults to the working directory and `--config` defaults to `agent-up.json`.
A check may declare `requires` over the closed set `dotnet`, `node`, `npm`, `docker`, `git`,
and `nix`, optionally with a minimum version. A missing toolchain skips that check with a
reason and is not recorded as a failure. `au-check` exits 0 when every required check ran and
passed, 1 when a required check ran and failed, 2 when a required toolchain is missing, and 3
when configuration is invalid or a changed path matches no rule. A failure takes precedence
over a toolchain skip. `agent-up verify` keeps its existing exit codes, including exit 2 from
the Stop hook when anything is unproven. Receipts stay in the Git-directory ledger.
`--report <dir>` writes `report.json`, `report.html`, and `report.png` and does not change
the exit code or the receipts. Release assets are `au-check-linux-x64`,
`au-check-linux-arm64`, `au-check-osx-arm64`, `au-check-osx-x64`, and `au-check-win-x64.exe`.

## Receipts

A receipt records the command, the exit code, and the content hash of every changed file
that check covered. The guard recomputes those hashes and requires an exact match, so
running the checks and then continuing to edit leaves the receipt **stale** rather than
satisfying. Receipts live in `.git/agent-up/verification/receipts.json` - outside the
working tree, because a committed receipt would travel in a pull request and satisfy
another machine's guard against bytes it never tested.

That placement is deliberate and stays. The separate **export** is a report naming the
checks, their states, the revision, and a digest over the covered file hashes - never the
per-file hash map. The export is evidence to read, not an input to a gate, and the two
types stay distinct so the confusion is not expressible: `verify guard` must never be
satisfiable by an exported document, and that needs a test saying so. Skipped checks
(`ciOnly`, wrong platform) are reported as skipped with a reason and never counted as
proven; overstating there removes the only reason the document is worth anything.

Order matters: **run verification before enqueueing commits.** `enqueue_commit` restores
tracked files to their pre-change state, so a receipt produced afterwards would cover a
working tree that no longer holds the change.

## Running the guard at the end of a run

`verify guard` executes nothing - it hashes changed files and reads the receipt ledger - so
it is cheap enough to wire into a client-side `Stop` hook:

```json
"hooks": {
  "Stop": [
    {
      "matcher": "",
      "hooks": [
        { "type": "command", "command": "agent-up verify guard --format hook" }
      ]
    }
  ]
}
```

The hook is silent when every required check is proven, and exits 2 with the unproven
checks on stderr otherwise. `--run` additionally executes what is missing; that is
deliberately opt-in, because running suites inside a Stop hook makes every turn end slow
and turns a hook timeout into a false failure.

## Patch coverage

Every change to mapped production code must cover at least the percentage in
`coverage.minimum` (currently 90%) **of the lines it changed**. Total coverage is not
gated: on a codebase this size it barely moves per change, while patch coverage moves
immediately.

`agent-up verify coverage [--min N]` measures it. The gate reads the Cobertura reports a
test run wrote - it does not run tests itself - so the suites must collect coverage first.
The `verification.checks` test commands already do, writing into
`artifacts/coverage/<check>`, and `patch-coverage` carries `order: 100` so it runs after
them.

What counts:

- Only lines the change **added or modified**. Deleted lines require no coverage.
- Only lines a coverage tool reports as **coverable**. A blank line, a brace, or a
  declaration with no sequence point is neither covered nor a failure, so the ratio does
  not depend on formatting.
- A whole untracked file counts as added, so a brand-new file cannot score as covered by
  having no diff.
- A line hit by **any** suite counts, because reports from every test project are merged.
- `coverage.include` decides what the gate is about; `coverage.exclude` removes files where
  a coverage number carries no information. Both are globs in `agent-up.json`, reviewable
  in a diff. `AgentUp.Architecture.Tests` requires every production project to appear in
  `include` and rejects exclusions broad enough to switch the gate off.

A changed file that no report mentions blocks **only** when its whole project is missing
from every report, which means that suite never ran. A file whose project is covered but
which has no entry of its own simply has no executable code - a changed interface or enum
must not fail the gate.

Within one check only the newest run is read. The test runner adds a GUID folder per run
and never removes the previous one, so a check run twice leaves two reports; the older one
numbers the file as it was before the edit, and merging it in would report lines that have
since moved as uncovered. Across checks that protection does not apply, so every check that
collects coverage has to be current - which is what `verification.always` and receipt
staleness already guarantee. Re-running one suite by hand and then the gate does not: run
the plan, not a single check.

What `coverage.exclude` is for, and what it is not: a file belongs there when a coverage
number about it carries no information - an entry point, generated or composition-only
code, or a body that is nothing but a platform call which cannot be made on another host.
`AgentUp.Tray` shows the intended shape: the Windows Run-key *format* rules and the macOS
plist and load/unload *sequence* are injected and fully covered, while the two files that
do nothing but call the platform (`WindowsAutoStartRegistrar.cs` reaching the registry,
`LaunchctlProcess.cs` starting launchctl) are excluded by name. Split the decidable part
out and cover it; never exclude a file to avoid writing a test.

`codecov.yml` sets the same 90% patch target. Its `ignore` list also carries `**/*.axaml`
and `AgentUp.DesignSystem/dist/dotnet/**`, because `coverage.include` scopes the local gate
to production-project `**/*.cs` and Codecov has no include list of its own - without those
entries a view or generated binding change fails a pull request the local gate passed. Its
`ignore` list must contain every `coverage.exclude` glob - `AgentUp.Architecture.Tests` enforces that, because a glob missing
there fails a pull request the local gate passed, on lines this repository has already
decided carry no information. The two numbers are still not identical: Codecov counts
partially-covered branches, and this gate counts lines, so Codecov can read a little lower.
It is complementary, not a substitute: Codecov cannot gate a local run.

## Per-slice coverage

`agent-up verify slices [--min N]` reports total line coverage for every feature slice,
worst first, and fails a slice below `coverage.sliceMinimum`. Patch coverage keeps each
change honest but says nothing about a slice that was thin before the gate existed; this is
where that debt is visible.

The floor is lower than the patch minimum on purpose. Patch coverage governs new work at
90%; the slice floor is a line under what already exists, and raising it is a decision to
burn the remainder down.

`coverage.sliceExemptions` lists the slices allowed below the floor, each as exactly
`<Project>/Features/<Slice>` - no globs, no type folders, nothing that could silently
exempt a slice nobody reviewed. Every entry is accepted debt, and the check **fails** once a
listed slice reaches the floor, so the list cannot outlive what it records. The architecture
suite additionally rejects an entry naming a slice that no longer exists.

The check is `ciOnly`, and not out of convenience: the architecture suite instruments every
production assembly and records no hits for code it never executes, so on a dev machine,
where only the suites a change selects have run, a slice whose own suite was not selected
reads as uncovered. Run it by hand after a full sweep - `agent-up verify run` then
`agent-up verify slices` - and let CI enforce it.

`AgentUp.Architecture.Tests/Rules/SliceTestCoverage.cs` is the structural half: tests exist
in the matching test-kind folder, and more than one of them. It cannot measure coverage,
because it runs before the suites that produce the reports. Its two baselines under
`Baselines/` are ratchets - an entry that is already satisfied fails the suite, so burning
debt down means deleting the line.

## Configuration

`verification.checks` defines named checks; `verification.paths` maps globs to check ids in
order, and every match contributes. `verification.always` lists checks required for any
change at all, in the order they should run. A check declares a `tier` (`fast`, `slow`,
`platform`), optional `platforms`, optional `ciOnly`, optional `order`, and `inputs` - the
dependency closure whose changed files belong in its covered map. `order` sorts selected
checks ascending before id, which is how a check that consumes another's output is made to
follow it.

Rules to keep:

- Every production and test project must be reachable by a path rule. `AgentUp.Architecture.Tests`
  enforces this, so a new project cannot be invisible to the gate.
- A path that genuinely requires nothing declares `"checks": []`. A changed file matching no
  rule is a hard failure meaning the map is incomplete, not a pass.
- A malformed `verification` section, an unknown tier or platform, and a dangling check id all
  throw. A gate that fails open is not a gate.
- `enforcement` is `warn` or `block`. This repository uses `block`. Keep a repository on
  `warn` only while its path map is being completed. The humane escape hatch is to run
  `agent-up verify run` (or `run_verification`) until receipts match; do not edit
  `agent-up.json` to weaken the gate. The commit-queue guard is a separate check and does
  not read verification receipts.
- Checks whose `platforms` exclude this machine, or that are `ciOnly`, are reported *skipped
  with a reason* and never counted as satisfied. They stay required where they can run.
  Those skips do not make `ShouldBlock` true, including when enforcement is `block`.
- A check `requires` a toolchain from `dotnet`, `node`, `npm`, `docker`, `git`, and `nix`.
  An unknown id is a configuration error. A missing tool, or a version below a declared
  minimum, skips that check with `ToolchainMissing` and is not a failed run. Unlike a
  `ciOnly` or wrong-platform skip, it is unproven: `guard` blocks, and `au-check` exits 2
  when no required check has already failed. `plan` lists those checks before anything runs.

The commit queue owns no test metadata. Queue entries carry a slice, message, and files;
receipts are the only record of what was proven.

# Content Sections

The sections below intentionally introduce each concept briefly and point to the canonical docs page. Keep AGENTS.md concise; detailed specifications belong in `docs/`.

## Workspaces

A workspace is the unit of isolation for an agent or developer session. It is identified by project path and may include repository/worktree metadata, branch, commit, browser profile, Docker infrastructure, running processes, allocated ports, diagnostics, and event history. Non-Git project paths are valid and should display as `not on a git branch`. Workspace start attempts every declared application: one application failure is an application outcome, not a workspace exception. After launch, applications stay `Starting` until a readiness probe succeeds — a declared `healthCheck` path, an allocated loopback TCP port, or a short settle window for processes with no ports — and a deadline fails an application that never becomes ready. The workspace stays `Starting` until those promotions finish, then `Running` when every application is ready, `Degraded` when at least one is running and at least one failed, and `Failed` only when none started or none became ready — and a `Failed` start stops any process that did launch. `POST /api/workspaces/{id}/start` returns once processes are launched (`200` with per-application failures for `Starting`, `Running`, and `Degraded`) and fails the request only when nothing started; later readiness transitions are published on `GET /api/workspaces/events`.

Workspaces may also be created by Agent-Up itself. The Server's `SourceClones` slice clones a repository at a branch into a Server-owned source clones root (`AGENTUP_SOURCE_CLONES_ROOT`, otherwise `sources` under the data directory) and registers the result, so Desktop and Mobile both list it. A clone may also be **derived**: a disposable review workspace at a named revision (branch, tag, or commit) in its own directory under that root, without mutating an existing worktree. Another derived clone of the same revision, such as a second reviewer's, takes the next free directory (`-2`, `-3`). Derived workspaces refresh in place, including onto a different branch, tag, or commit, and when removed delete the clone directory, allocated ports, and browser profile. Desktop and Mobile keep Add workspace available after the first workspace exists. Only `http`, `https`, `ssh`, and `git` remotes plus the `user@host:path` form are accepted; `file://` and transport-helper remotes are rejected so a REST caller cannot make the Server read arbitrary local repositories.

Read: `docs/user-docs/workspaces/index.md` and `docs/developer-guide/workspaces/index.md`.

## Applications

Managed applications are local processes, Docker services, and hosted Linux GUI processes. They consume allocated ports through environment variables, not hardcoded localhost values. Console, metrics, and the database explorer are application subfeatures.

Read: `docs/user-docs/applications/index.md` and `docs/developer-guide/applications/index.md`.

## Git

The Server's `Git` slice exposes the selected workspace's uncommitted changes as a directory tree, per-file diffs, a commit that stages only the requested paths, remote-tracking branches, fetch/pull/push, and a bounded commit log. It is the human review-and-commit surface rendered by the Desktop Git tab and the Mobile Git tab, and it is deliberately separate from the `Commits` slice, which owns the agent-facing commit queue described under Commit Workflow.

Desktop Git always shows a hosting strip above the change tree, and Mobile always shows a row on Git overview plus thread detail on Review. With no forge module enabled that surface is `notInstalled` plus the bootstrap remedy, not an empty area. Display only — those surfaces do not open proposals, comment, or merge.

Coding agents must still use the commit queue tools. The `Git` slice is a product surface for humans, not an escape hatch around `enqueue_commit`.

The Server's `Files` slice shows the whole workspace folder beside it: one folder per request as a client unfolds it, a whole text file per read, and a hand edit that saves only when it names the version it was opened at (`409` otherwise, and while the workspace agent is in a turn). Reads need `git.read`, saves `git.write`. Files lists Git markers from `GitQueryController`; deleted files are not on disk and are not listed. It is a human observability surface with no MCP tools, and like Git it is not an escape hatch around `enqueue_commit`.

Read: `docs/user-docs/git/index.md`, `docs/user-docs/git/files.md`, `docs/developer-guide/git/index.md`, and `docs/developer-guide/git/files.md`.

## Commits

The agent queue is the **commit queue** (legacy local) or **proposal queue** when `commits.enabled` is true. Desktop Git displays that queue; it does not mutate it. Agents enqueue through MCP.

Read: `docs/user-docs/commits/index.md` and `docs/developer-guide/commits/index.md`.

## Agents

Sandbox tool mounts omit a file already visible through an allowed read-only parent directory; this avoids rebinding interpreter symlinks in Nix profiles. The filesystem and network allowlists are unchanged.

Submission attempts count distinct heads independently of review revisions; known heads are persisted, with a conservative prior count for legacy tasks. Host synchronization uses the pre-read revision to reject stale results. Late CI must not replace another task held by the author, and requested-change preparation restores the correct branch without discarding dirty work. Autonomous permission decisions read current saved grants, and explicit agent stops cancel pending recovery. OpenCode token limits must be set as a valid pair; capabilities validate settings before persistence, and invalid saved settings cannot break descriptor reads. Declined tasks retain host and epic identity; epic assessment keys and receipts are host-scoped, and missing epic links use direct issue reads including closed tickets. Closure timeouts remain pending while reviewer cleanup completes; explicit release may clear a declined task's holder without deleting its tombstone. Detailed contracts: `docs/developer-guide/agents/autonomy.md` and `docs/developer-guide/agents/index.md`.

PRs have a hard budget of ten distinct submitted heads, including the initial submission. The tenth may pass; a rejection or failing CI on it archives the task as `Declined`, removes it from the active queue, and releases its author. Duplicate heads and runtime retries do not count. Declines persist across restarts and host sync. `TaskDeclineService` closes the PR through the forge capability and retries failed host closure without requeueing work. A closed decline linked to an epic schedules the epic manager to rewrite or split the task without starting the rejected application. Runtime transport/context failures have a separate three-retry budget; policy denials and operator stops never restart automatically. Compaction recovery uses a fresh lifecycle session and retains prior history. OpenCode optionally accepts positive `contextWindow` and `outputTokens` settings as a pair, with output smaller than context.

Each workspace has one active ACP agent session and a separate saved session history. Desktop chrome for the live session is the **Agent** tab; on Mobile it is a team member's **Chat** tab. The live row is labeled Current; every other saved session is Resume. Agent descriptors carry why an agent is unavailable (`softwareNotFound`, `capabilityNotEnabled`, `settingsRequired`, `executableNotFound`, in that order) and the next step; both clients render that, and Enable the capability from the row when that is the gap. OpenCode is an agent capability like the others: ACP over `opencode acp`, no sign-in, and endpoint, token, and model settings for an Ollama-compatible API. Its release is pinned by content hash rather than by nixpkgs. The Server writes OpenCode's whole configuration as an allowlist of tools; the repository's own OpenCode configuration, plugins, and skills are never loaded, only its `AGENTS.md` or `CLAUDE.md`. `Agents:<id>:Command` replaces only the executable: an enabled capability still supplies its arguments when the override names none, and always its launch environment. An override that resolves makes the agent available, which is how the test agents take a vendor's slot. An agent inherits none of the Server's environment; `Agents:<id>:Environment:<NAME>` declares a value for it, over the capability's launch environment. Every permission request the Server publishes is closed by a permission-decision event carrying its `requestId`, whichever client or policy answered it, so a replayed stream never leaves a prompt open. It asks before edits and commands, so it can run as author or reviewer. An agent that advertises HTTP MCP at `initialize` is offered the Server's own MCP endpoints in `session/new` and `session/load`, addressed over loopback. Each carries the session's `X-Agent-Up-Agent-Session` credential, which binds the agent to its own workspace and to its team member's permissions on every MCP call. A message sent while a turn runs is steering, never a second concurrent turn: an interactive session sends it as the next turn when the running one ends, and the loop folds it into its next prompt. A Development or Testing Server also lists `test-agent-scripted`. Subscription sign-in is Server-owned and branches on transport (`poll`, `code`, `redirect`), not vendor. A pasted-code sign-in that finishes without a subscription token stays on authentication rather than starting an unauthenticated session. ACP's `Authentication required` / `-32000` notice is a sign-in prompt, not a failed session. Public agent identity is the enabled module id; Server ACP session code stays generic.

A workspace may bind one agent module id. Unbound is interactive chat, not an error. Desktop and Mobile hide the picker while a bind is set. Live bind of a different module is refused with a typed error that names the session.

Autonomy is off by default (`AGENTUP_AUTONOMY_ENABLED` still wins over persisted `PUT /api/autonomy` after a host connection). `GET /api/autonomy` returns the ordered precondition chain with remedies (`forgeCapabilityEnabled`, `hostConnectionAuthorized`, `agentAvailable`, `autonomyEnabled`). Every shell keeps that checklist plus Enable, Activate, Cancel, and the typed `LoopTerminal` in settings, not above the conversation: the classic Desktop workspace **Settings** tab, the Mobile workspace Settings tab, and the command center member **Settings** tab (autonomous toggle; locked preconditions stay on the Server). The Desktop Agent tab and Mobile Agents show one summary line that opens Settings; chat is only the conversation. Per-workspace activation requires a bound agent that declares `SupportsPermissionRequests`, a permission policy, an authorized host connection, and a clean assigned working tree. The Server auto-resolves matching permission requests with a one-time allow and records the rule id; a scoped execute rule never covers a chained, piped, or substituted command; unmatched is `blocked:policy`. A no-tool-call turn is `blocked:awaiting-input` after bounded standing-policy replies. A rate-limit signal backs off and retries before `blocked:rate-limited`. No policy keeps the interactive permission path. Each member kind plays a default role in the loop: an author implements a picked issue: on taking it the Server assigns the issue to the author's host account and starts and pushes `agent-up/issue-<n>`, then commits the author's work there, pushes with that workspace's forge credential, and opens the proposal; reviewers draw from two review queues, dev and PM, and the first reviewer of each kind to take a task keeps that review for every later revision, which the Server marks by requesting that reviewer on the proposal with the author's credential; a push to a proposal's branch by anyone opens a new revision that needs both kinds again, and a failing check on the revision under review sends it back to its author like a request for changes, with the findings, checks and comments in the author's next prompt; dev reviewers read the diff in their prompt, PM reviewers try the checked-out revision instead, and end with `VERDICT: APPROVE` or `VERDICT: REQUEST_CHANGES`, which the Server posts as their review. A task moves `queued`, `implementing`, `inReview`, `changesRequested`, `approved`; it is approved only when the reviewer holding each kind of review the team has on the repository approved the same revision, and merging stays with the host. A finished review stops the reviewer's workspace. A real agent's task completes when it stops using tools after working; the prompt timeout is a silence window, a turn repeating one failing tool call is `Failed` / `stuck`, and an author keeps one ACP session per ticket, a reviewer one per proposal, and an epic manager one per epic; switching to a different ticket or proposal opens a new session. The task queue is picked rather than inherited from the host. Where the work comes from is the Server's own **task source**: a personal access token per team member, on GitHub or Forgejo, stored with the Server and never returned, together with the host URL that token talks to. GitHub.com is `https://github.com`; a Forgejo instance is the origin a person signs in at. Each team member's Settings tab holds that member's token, plus the system prompt (defaulting to that kind's role prompt) and a customization that survives a type change. Changing the kind after the system prompt was edited warns and then replaces it with the new kind's default. `GET /api/task-source` lists those identities, whether each has a token, which host, and the saved host URL. `PUT /api/task-source` stores a token for one `workspaceId` only when the host URL is an http or https address and the token can list repositories and read pull requests there. `DELETE /api/task-source/{workspaceId}` forgets that member. `GET /api/task-source/repositories` unions every repository those tokens can see and names the members whose tokens can see each one. `GET /api/task-source/issues` and `GET /api/task-source/pulls` read one named repository. `GET /api/task-source/epics` reads that repository's GitHub milestones or Forgejo milestones and native epics. `GET /api/task-source/comments` reads the conversation on one issue or pull request by number, and issues and pulls carry their labels, author, and comment count. The Tasks page lists those repositories first; opening one shows that repository on the nav with Back, then Issues, Dev review, PM review, and Epics. Issues are that repository's queue and open issues. Each task has at most one assignee, shown as a round initials circle: the member holding it, the member it is pointed at, or the host's assignee. Dev review and PM review are inferred from the open pull requests any stored token can read. `POST /api/tasks` picks an issue, from the named repository when it names a host, owner, and repository with no workspace, and from that workspace's own repository when it names a workspace. Without a source configured the per-workspace route `GET /api/workspaces/{workspaceId}/forge/issues` still offers that workspace's issues, which is how a Server that was never pointed anywhere keeps working. Agents work that queue. An idle autonomous member waits 30 seconds and looks again; a reviewer also adopts an open host pull that still needs its kind of review into that queue, then claims it. A verdict only covers the head it was left on, so a later push opens a new revision. Completed reviews of other kinds on that same head travel with the adopted task so those kinds are not offered again. A pull whose head lives on another repository is skipped, because checkout uses this workspace's origin. One queue serves every workspace; a claim is taken under a lock so two workspaces cannot open the same issue, and it is sticky and persisted so a blocked, failed or restarted run keeps its task. A task may name one workspace, which is how work is steered to a particular agent on hosts that cannot assign one. Every run ends in a typed terminal. Steering is a prompt queued at a turn boundary; it does not stop the loop. A Server restart cancels in-process runs and marks a persisted active loop `Failed` / `restarted` rather than resuming it.

A role is a prompt prefix plus an MCP tool allowlist, a trigger (`IssueAssigned`, `ProposalAwaitingReview`, or `EpicTicketMerged`), and a termination (`ProposalOpened`, `ReviewSubmitted`, or `EpicAssessed`). An empty allowlist keeps the default toolset. An unmet termination after `Completed` is `blocked:awaiting-input`.

An agent's only writes about its task are the tools on `/mcp/tasks`. `get_task` reads the task it is on: the issue, the proposal and revision, every review of the open revision, findings at their file and line, each check's latest result with a link to its log, and comments. An author calls `submit_work` with a summary and the Server commits, pushes, and opens or updates the proposal. A reviewer calls `submit_review` with `approve` or `request_changes`, a summary, findings at `path`/`line`, and screenshot artifact ids, which the Server attaches to the review on the host; submitting stops the reviewer's workspace and ends its task. An epic manager calls `get_epic`, opens follow-up tickets with `create_ticket`, and calls `submit_epic_assessment`; creating a ticket does not end the assessment. An agent that just stops still works through the fallbacks: an author's reply is its summary, a reviewer's `VERDICT:` line is its verdict, and an epic manager's `ASSESSMENT: COMPLETE` or `ASSESSMENT: MORE_TICKETS` line is its assessment.

One Server hosts many workspaces; each is one **team member** with its own checkout and orchestration. The kind is `Author`, `DevReviewer`, `PmReviewer`, `EpicManager`, or `SecurityResearcher`, and `TeamMemberGrants` is the only definition of what it may do. Authors read and write the repository. Reviewers never write. Dev reviewers read the repository and may start their workspace to see the revision run, but cannot drive the browser. PM reviewers and epic managers never read the repository but drive the browser. Security researchers never read the repository either: they attack the running revision from the outside through the Kali-backed tools on `/mcp/security` and drive the browser to confirm what an exploit gives an attacker. Only reviewers submit reviews, which are the threads an author must address; authors still comment. Epic managers create tickets and assess epics after a ticket in that epic merges.

An epic manager is the only member that reaches anything outside the Server host, and only the domains its checked-out branch commits under `epicManager.allowedDomains` in `agent-up.json`. The Server's `ExternalAccess` slice reads that list from `HEAD` with `git cat-file`, never the working tree, so it is whatever was reviewed and merged. The epic manager's Chromium launches behind a per-workspace loopback egress proxy with no loopback bypass, so navigation and every request the page makes go through it; the proxy admits the allowlisted domains and the workspace's own HTTP application ports, refuses a domain that resolves to loopback, link-local, or Server-held addresses, and connects only to the addresses it checked. Plain HTTP is forwarded with its `Host` replaced by the checked authority; a tunnel to an external host must be port 443. `browser_navigate` accepts an allowlisted domain for an epic manager and nothing outside loopback for anyone else. Hosted desktop applications in an epic manager's workspace get `HTTP(S)_PROXY`/`ALL_PROXY` for that proxy and an empty `NO_PROXY`; that routes cooperating clients and does not confine a process that ignores it, because hosted applications run outside bubblewrap for every kind. No other member kind gets a proxy, environment, or domain, and bubblewrap is unchanged. Developer guide: `docs/developer-guide/agents/team-members.md`.

Authors and dev reviewers run an ACP coding CLI (Claude, Codex, Cursor). PM reviewers, epic managers, and security researchers skip that layer: they bind the in-process `ollama` agent, an Ollama-compatible chat model the Server drives behind the ACP v1 surface, whose only tools are Agent-Up MCP tools pinned to its workspace and narrowed to its grant. Binding the other fixture, an allow rule outside the grant, and a review from an author are all refused at the Server.

Security tools are the `Security` slice's MCP surface on `/mcp/security`: `security_port_scan` (nmap), `security_fingerprint` (whatweb), `security_directory_scan` (gobuster), `security_vulnerability_scan` (nikto), `security_sql_inject` (sqlmap), and `security_credential_brute` (hydra), each requiring the `security.exploit` operation permission. A target must be an absolute `http`/`https` URL whose host is loopback and whose port is inside the caller workspace's allocated range; anything else is refused before the tool runs. Commands come from a closed allowlist with fixed argument shapes, run under a bounded timeout, and return captured output, exit status, and run state. A security researcher's review lands through the same `submit_review` contract as the other reviewer kinds.

The grant is also enforced by Linux, not only by the permission policy an agent may never consult. The Server runs inside its Nix shell, which supplies bubblewrap, and starts every ACP agent through `IAgentSandbox` (`BubblewrapAgentSandboxProvider`) with its member's permission set. The agent sees an allowlist: host library directories and Nix read-only, Server PATH entries that are not host system bins, a per-workspace CLI home under the Server data directory writable (ACP and subscription login share it), the agent's own package and a local `python3` when present, and its own clone - writable for an author, read-only for a dev reviewer. Host `/etc` and `/usr` are not mounted as directories. Every member's `.git` is read-only, because commits go through the queue. The rest of the Server data directory, other workspaces, and the service account's home are not mounted. The environment is cleared to an allowlist plus what the Server sets for the agent, so Server secrets never reach it. The network namespace is unshared; MCP and model HTTP (OpenCode, Claude, Codex, Cursor, and Ollama-compatible endpoints) go through a Server loopback proxy. All capabilities are dropped, and the agent's Nix shell is built on the host before it starts. On its Unix socket to the Server an agent reaches only the model proxy and MCP with its live session credential (`AgentSocketGateMiddleware`), never the REST API that answers its permission requests. OpenCode's commands each run in a second bubblewrap (`AgentCommandShell`) with no network, no credential in the environment, and a HOME apart from OpenCode's; Claude, Codex, and Cursor commands do not have that second sandbox. A Linux host without bubblewrap refuses to start an agent rather than run it with the Server's permissions. bubblewrap is Linux only: on macOS an agent starts with the allowlisted environment but an unconfined filesystem and network, and the Server does not forward its model HTTP; Linux is the supported Server host for that guarantee. CI jobs that start agents through a published Server on Linux run `./.github/scripts/install-bubblewrap.sh`. Do not pass `--die-with-parent`: Linux sends it when the forking thread exits, and .NET retires that thread while the agent still runs.

Read: `docs/user-docs/agents/index.md`, `docs/developer-guide/agents/index.md`, `docs/developer-guide/agents/autonomy.md`, and `docs/developer-guide/agents/team-members.md`.

## Training

The product decision backlog is what the agents learn the product from. `AgentUp.Server`'s Training slice owns it; Desktop reads its endpoints, and nothing is kept client-side. Mobile has no Train page. The New UI command-center scene does not include a Train page.

An agent records a decision with `train_record_decision` on `/mcp/training` and carries on: recording never blocks, never returns a verdict, and never says what to do next. Record a decision when real alternatives existed and a reasonable person could have chosen differently — scope and priorities, what a screen says and how it behaves, where a boundary in the code goes. Do not record an instruction you were given, a question with one sensible answer, or routine work: a backlog full of small things is a backlog nobody reads. The headline is the decision in one line a product owner can judge at a glance, 12 to 120 characters, starting with the decision rather than with "I decided"; the detail is what was decided and the evidence is what it was based on. `DecisionDraftProvider` refuses an empty opening, a headline or detail that is too thin, and a decision that repeats one already recorded, returning every fault at once.

Each decision belongs to one of three categories — `product-vision`, `gui-decisions`, `code-architecture` — shown as **Product vision**, **GUI** and **Architecture**. Evidence may carry up to four pictures: an agent passes audit artifact ids (what `browser_screenshot` returns) and the Server copies the bytes into its own evidence store under the data directory, so the reference does not depend on a workspace's changing Git state. Clients read a picture as base64 over `GET /api/training/evidence/{evidenceId}` rather than as a URL an image control would fetch unauthenticated.

Verdicts flow back to the agents through the same space. `train_list_decisions` and `train_get_decision` return a decision with whatever the owner has made of it as soon as they have made it, so an agent reads the recorded decisions for the area it is about to work in before deciding: a `good` verdict is how the owner wants this product built, and a `bad` one is a call not to repeat. The top-level Train view exports the judged backlog as JSONL for post-training; a decision nobody has judged teaches nothing and is left out unless `includePending` asks for it.

Read: `docs/developer-guide/agents/index.md`.

## Browser

Agent-Up keeps browser sessions tied to workspaces. Developers use Desktop or Mobile WebViews; agents use the Server headless profile. Those surfaces do not share cookies, storage, or navigation state. Restarting applications should reload the existing surface for that workspace rather than create more tabs.

Read: `docs/user-docs/browser/index.md` and `docs/developer-guide/browser/index.md`.

## Diagnostics

Diagnostics make AI validation practical by exposing process, browser, network, console, health, and performance information from the live workspace. Process console capture frames on newlines, serialises appends per application, records stdout versus stderr on each entry, and inserts an explicit `[truncated]` marker when the bounded buffer drops older lines. After an agent task, `export_workspace_review_snapshot` on `/mcp/audit`, `GET /api/workspaces/{workspaceId}/review-snapshot`, Desktop and Mobile **Export Report**, and `agent-up review-snapshot` emit one shareable HTML report of identity, ports, processes, diagnostics, the open browser URL, recent actions, and embedded screenshots, styled with compiled design-system CSS. When verification can run, that report renders the existing `export_verification` document as a section rather than inventing a second format; missing verification does not fail the report. The report is evidence to read, never an input to `verify guard`.

Read: `docs/user-docs/diagnostics/index.md` and `docs/developer-guide/diagnostics/index.md`.

## Verification

Path-rule checks, receipts, coverage, and export stay in Verification. Verification never reads the commit queue. `export_verification` and `agent-up verify export` emit a report (check ids, commands, exit codes, revision, digest) that never includes the per-file hash map. The guard cannot be satisfied by an exported document. The HTML workspace report nests that same export as its verification section.

Named QA journeys for Agent-Up's own Desktop and Mobile chrome live on `docs/developer-guide/verification/qa-coverage.md`. A pull request that adds a user-facing surface updates that map in the same change; every cell is `covered`, `gap`, `blocked by #N`, or a justified `n/a`. Empty cells are forbidden. First-suite flows run from `au-debug validate --surface desktop` and `au-debug validate --surface mobile` and write `<out>/<flow-id>/report.json`, numbered step screenshots, and `server.log`. A flow names a user's intent, not a click path; each step asserts a visible consequence, not that the clicked control still exists.

Read: `docs/user-docs/verification/index.md`, `docs/developer-guide/verification/index.md`, and `docs/developer-guide/verification/qa-coverage.md`.

## CI

Android Gradle jobs use `.github/scripts/retry-android-gradle.sh` for bounded retries of plugin-portal misses and Sentry upload HTTP 5xx responses. Only plugin misses clear Gradle's negative cache. Sentry authentication failures and unrelated build failures fail immediately; exhausted retries preserve the failing exit code. See `docs/developer-guide/repo/mobile-store-release.md`.

`.github/workflows/ci.yml` is the one pipeline for pull requests and `main`. It also builds the Mobile store binaries and, on a dispatch that names a mobile channel, ships them through Mobile release. Only `mobile-ios-certs.yaml`, the one-time Match bootstrap, and `rerun-unstarted-jobs.yml`, which reruns jobs GitHub found no runner for and never a job that started, stay separate. There is one job per domain - Plan, Build, Source, Backend, Desktop, Mobile, Docs and Installer - and every domain but Plan is a matrix whose entries are named `<Domain> · <what it proves>`. Only Build (on Plan) and Installer (on Build and Plan) wait for anything.

Every matrix entry is a leg of `.github/behavior-matrix.json` and ends with `./.github/actions/record-verdict` under `if: always()`. The Behavior matrix job renders every leg and declared gap on the run summary, and fails when a leg failed or never ran. It is the required check. Push is `main` only. Pull requests run against their proposed merge with the base. GitHub merge queue runs the same Behavior matrix on `merge_group` before updating `main`. Release runs on a push to `main` (stable cut) and Mobile release on a dispatch that names a mobile channel, never both, and each needs only Behavior matrix and Plan. A leg may declare `skippable` with the reason; only such a leg may record a skipped verdict, and the summary names it as skipped, never as passed.

Source suites and coverage gate the release only: no behavior domain needs Source. Coverage is judged after successful suites and uses the event base for pull requests and merge groups or the previous tip for pushes. `AgentUp.Architecture.Tests` `CiBehaviorMatrix` enforces this and the matrix shape, including one matrix job per stage. A new check is a new leg of its domain in the same change, and a gap that gains a leg loses its gap entry.

`AgentUp.FakeServer/parity.json` classifies every API-reference operation: the real Server's recorded answer, and the Demo's - the same, declared differences with a reason, or absent with a reason. The Backend · Contract legs hold the published Server, Desktop's Demo (`DemoParityTests`) and Mobile's Demo (`FakeBackendParity.test.ts`) to it. After a deliberate Server change, re-record with `./.github/scripts/run-backend-parity.sh server --record` and decide, per changed read, whether the Demo answers it.

Read: `docs/developer-guide/repo/ci.md`.

## Configuration

Agent-Up uses declarative repository configuration through `agent-up.json`. Applications declare launch commands, port environment variables, browser paths, and Docker setup without source-code integration.

Capability sections whose names match enabled runtime-kind capabilities are the preferred shape for ecosystem-aware requirements. First-party `dotnet` and `docker` use that same generic path. `sdk` on a runtime entry is a **technology** version the capability delivers.

Capabilities are first-party code compiled into the Server, never third-party packages. `FirstPartyCapabilityCatalog` lists `dotnet`, `docker`, `codex`, `cursor`, `claude`, `opencode`, `github`, and `forgejo`. There is no capability registry, packing step, `capability.json`, or DLL loading. A capability is always installed; enabling it only decides whether the Server offers its feature. `enabled.json` stores the enabled ids.

Each capability declares the software it runs (`ICapability.Software`), and still decides which version runs through its pinned Nix packages. The Server writes each launch's pinned shell under its data directory. A capability can be enabled only when its software is found: Nix for what it delivers through Nix, the Server's search path for the rest. `POST /api/capabilities/enable` answers `409` otherwise. An enabled capability whose software disappears reports `unavailable` and stops offering its feature. Desktop and Mobile say so in the capability's button, short (**Needs Nix**, **Not found**), not in prose.

A capability may declare settings (`ICapability.Settings`). They appear under the capability once it is enabled. `PUT /api/capabilities/{id}/settings` changes the given keys and keeps the rest. A `secret` setting is stored readable by the Server user only and never returned; clients see `hasValue`. An enabled capability with an unset required setting is `needsSetup` and cannot run.

The legacy `applications` list remains supported for executable-plus-arguments commands, and legacy Docker `services` remain supported for compatibility. ACP agents are listed from the built-in agent capabilities by id, not a first-party enum.

`CapabilityKind.Allowed` is `runtime`, `agent`, and `forge`. A forge has no Nix closure to deliver and no ACP session to run; it belongs beside the other two rather than inside either. `AgentUp.Sdk.Forge` owns the `IForgeCapability` contract. The built-in `github` and `forgejo` capabilities implement it. Host URLs stay on the module (`IForgeCapability.Host`); Server Forge copy is host-neutral. A forge exposes the change proposal open against the current branch, its check results, its review threads with stable ids, and mergeability against the base branch. Those thread ids are what `enqueue_review_fix_commit` already requires as `reviewIssueId`. Writes the Server will issue through a forge are opening a proposal, updating a ref the module does not protect, commenting, submitting a review with findings at code locations against the commit that was reviewed, assigning an issue to the team member that took it, requesting a reviewer, and attaching a file such as a screenshot. Merge and protected-ref writes stay with the host. Forge credentials are Server-owned and per workspace, stored the way agent credentials are; they never reach `agent-up.json` and never reach a managed process environment. GitHub uses the App Manifest flow to dynamically register one normal, private GitHub App per workspace, named from the workspace plus a stable unique suffix. The user completes creation and repository installation once from that workspace; the Server stores the generated app id, private key, slug, and installation id, then mints short-lived installation tokens restricted to the inferred remote repository. Disconnecting clears the installation binding but retains the app registration so reconnect installs the same identity. GitHub does not use `AGENTUP_FORGE_CLIENT_ID` or `AGENTUP_FORGE_CLIENT_SECRET`; the shared OAuth settings remain the Forgejo path. The OAuth sign-in posts the RFC 6749 form grant, stores the refresh token beside the access token readable by the Server user only, and refreshes before expiry (Forgejo expires access tokens after an hour); a host that answers 401 reads as needing sign-in, not unreachable. The Server pushes and fetches task branches with that per-workspace credential as an HTTP header through Git's environment, and pushes only `agent-up/` branches. A workspace with no forge enabled is `notInstalled`: Desktop Git and Mobile Git still show the hosting strip with that cause and the bootstrap remedy. Clients display hosting state; they do not mutate it.

Read: `docs/user-docs/configuration/index.md` and `docs/developer-guide/configuration/index.md`.

## AUDebug

`au-debug` hosts repo Desktop, Mobile, and docs for visual comparison. One-shot commands use a 30 second watchdog. Probe the host with `au-debug status` instead of curling ports or searching windows. Replay Desktop-surface validation flows with `au-debug validate --surface desktop`; artifacts default to `artifacts/desktop-validation/<flow-id>/`. Drive specified Mobile web flows against a real Server with `au-debug validate --surface mobile`; artifacts default to `artifacts/mobile-validation/`. Capture a hosted docs page with `au-debug docs screenshot [path]`; add `--heading <text>` to scroll that heading into view, or `--full-page` to capture the whole document. Persist design-system Desktop and Mobile product screenshots into `media/` with `au-debug screenshots persist`, and prove assembled screens compose catalog component HTML with `au-debug screenshots validate`. Hold the last captured run against the design system with `au-debug screens compare`, which fails on a documented screen the real one no longer matches; it compares copy, and reports Desktop as not comparable because xdotool and ImageMagick carry no text channel. Photograph the **real** clients instead with `au-debug screens`: it drives the Desktop window and the Mobile web client through every documented page-assembly screen on their built-in Demo backend, interacting with each one first, and writes `artifacts/product-screens/`. Demo exposes no Database, Diagnostics, or Metrics surface, and Validation is a collapsed application sidebar rather than a dedicated tab, so those four Desktop screens are reported unavailable with their reason rather than captured. CI runs it in Desktop · Showcase on the Demo and Mobile · Showcase on the Demo, one client per leg; a screen the route cannot reach fails the leg. `au-debug screens compare` then reports each screen's copy against the design system on the run summary. Every Mobile screen currently diverges, so the comparison is a declared gap in `.github/behavior-matrix.json` rather than a gate until the showcase is re-authored from the real screens. Run visual-iteration checks with `au-debug test <suite>` or `au-debug test`. Rebuild generated design-system bindings with `au-debug build design-system`, and Mobile typecheck plus web export with `au-debug build mobile`. Do not invoke those npm or `dotnet test` commands directly when an `au-debug` wrap exists. Read: `docs/developer-guide/repo/au-debug.md`.

MCP is a protocol, not a slice. Attach to `/mcp/orchestration`, `/mcp/browser`, `/mcp/audit`, `/mcp/commits`, `/mcp/verification`, `/mcp/training`, `/mcp/tasks`, and `/mcp/security`. Each developer General lists that slice's tools. See `docs/developer-guide/index.md`.

## Product telemetry

Agent-Up product processes report their own crashes. Desktop and Mobile
(iOS store, Android store, Cloudflare web) send to sentry.io org
`agent-up-oss` when a DSN is baked in. That reporting is always on; there is
no Settings toggle. Mobile also records Session Replay (10% of sessions and
every session with an error, text and media masked). Desktop cannot: Sentry
has no Avalonia Session Replay. Unset DSN is a no-op. Store jobs upload
source maps with GitHub `SENTRY_AUTH_TOKEN`; Cloudflare Pages needs that
same name for web maps. Do not mint Sentry tokens at runtime, and do not
put the organization token in the app bundle. Cluster Helm DSNs for Server
are written by the GitOps sentry-configurator Job, not by the Sentry UI.
CLI is not on sentry.io.

Read: `docs/developer-guide/repo/telemetry.md`.

## Workflows

The target AI workflow is: modify code, restart workspace, wait until healthy, inspect page, interact, validate, screenshot, generate Playwright, commit.

Read: `docs/developer-guide/workspaces/workflows.md`.

## Commit Workflow

Coding agents must not run `git commit`, `git add`, or `git stash` directly. Instead, use the MCP `enqueue_commit` tool to declare each vertical-slice commit at the end of a task. Use `enqueue_review_fix_commit` when fixing a pull request review issue; each queued review-fix entry must represent exactly one review issue id. The developer then runs `agent-up commits next` to stage each entry in isolation, reviews the diff in their editor, and commits manually.

Agent responsibility: manage queue entries only through structured MCP commit queue tools. Never `commits next`, never `git add`, never `git commit`, never `git stash`. After all enqueue or queue-editing calls, run `get_commits_status` so the developer can see the queue — then stop. The developer runs `commits next` themselves.

Before starting a new coding task, agents should run the structured MCP `guard_commits` tool for the current repository/worktree. If it fails, stop instead of making new changes unless the user explicitly asked to inspect, debug, or continue the existing queued or working-tree changes.

Agents should use structured commit queue MCP tools for enqueue, queue inspection, metadata edits, file assignment, edit sessions, archive/restore, clear, and guard operations instead of shelling through commit CLI commands. `commits next` remains developer-only because it stages files and advances the review queue.

The MCP `enqueue_commit` tool intentionally restores tracked files to their pre-change state after saving the queued patch. Agents must treat that restoration as expected queue behavior and must not re-apply or modify those files after a successful enqueue; the queue owns them until the developer runs `agent-up commits next`.

MCP servers cannot register server-side post-job lifecycle hooks. Claude Code users can wire a client-side `Stop` hook to run `agent-up commits guard` and print a reminder when tracked files are dirty but not assigned to a queued entry:

```json
"hooks": {
  "Stop": [
    {
      "matcher": "",
      "hooks": [
        {
          "type": "command",
          "command": "agent-up commits guard 2>/dev/null | grep -q 'modified file(s) are not assigned' && echo '[agent-up] Unqueued changes detected - run: agent-up commits enqueue' || true"
        }
      ]
    }
  ]
}
```

```bash
dotnet run --project AgentUp.CLI -- commits enqueue \
  --slice <SliceName> \
  --message "<conventional commit message>" \
  --files <file1> [file2 ...]
```

The CLI example above is developer-only. Agents use `enqueue_commit`.

One `enqueue` call per logical vertical slice. All files for a slice go in a single entry. Scope each conventional commit message to the queued slice, and follow any repository-specific `prompts.commitPolicy` guidance in `agent-up.json`. Cross-slice guidance or documentation updates must be queued in a separate guidance/docs entry instead of being bundled into an implementation slice. When feature-sliced paths under `Features/<Slice>/` are present, MCP enqueue tools reject cross-slice file groups and mismatched slice labels. Enqueue entries in the order they should be committed.

Mutating commit queue operations are blocked while Git has an active merge, rebase, cherry-pick, revert, or bisect in progress. Finish or abort that Git operation before changing or advancing the queue.

Use `agent-up commits changes` to inspect the working tree and queue assignment instead of composing raw `git ls-files`, `find`, `grep`, `tr`, or similar shell pipelines.

Queued entries must be manipulated through the commit queue commands:

```bash
agent-up commits inspect <entry>
agent-up commits message <entry> --message "<conventional commit message>"
agent-up commits files <entry> --add <file1> [file2 ...]
agent-up commits files <entry> --remove <file1> [file2 ...]
agent-up commits remove <entry>
agent-up commits restore <entry-id>
```

To change an existing queued patch, use an explicit edit session:

```bash
agent-up commits edit begin <entry>
# modify only files owned by that entry
agent-up commits edit save
```

The working tree must be clean before starting an edit session. `edit save` rejects cross-cutting changes outside the entry's file list; add same-slice files with `agent-up commits files <entry> --add ...` before saving. Use `agent-up commits edit abort` to discard the working-tree edit and keep the original queued patch.

Before any operation that would publish work outside the local workspace, run:

```bash
agent-up commits guard
```

If the guard reports queued entries, an active edit session, staged changes, or unassigned changes, stop and ask the developer to commit or resolve the queued work first.

### Conventional Commit Prefixes

Use the correct prefix — the choice signals intent to reviewers and changelog tooling:

| Prefix | When to use |
|--------|-------------|
| `feat` | User-facing addition |
| `fix` | User-facing fix |
| `test` | Test-only or smoke-validation change |
| `chore` | Maintenance, packaging, CI, or tooling change with no customer runtime effect |
| `refactor` | Internal source change with no behavior change |
| `style` | CSS/HTML only |
| `docs` | Documentation-only change, including README and similar docs |

Scope commit messages to the queued slice, for example `fix(UbuntuInstallation): cover tray autostart boundary`. **Never use `feat` for internal fixes**, even when the fix introduces a new guard, method, or type. Production changes in Server, CLI, Tray, InstallerApp, Installers, or Desktop are customer-facing and should be `fix` or `feat` unless they are true no-behavior source refactors. Test-only changes and PackageSmoke changes use `test` unless they accompany same-slice `feat` or `fix` production changes in the same queued entry. When in doubt, choose the prefix by user-visible intent first and file type second.

## Packaging And Installers

The Agent-Up main release workflow publishes `@agent-up/audit` to npm with the planned release version when `NPM_TOKEN` is configured. The same release also publishes the Server container and `agent-up-helm` chart to Docker Hub (`themassiveone/agent-up-server` and `themassiveone/agent-up-helm`) when `DOCKERHUB_USERNAME` and `DOCKERHUB_TOKEN` are configured. Android and iOS store binaries ship from Mobile release in `ci.yml` on a `workflow_dispatch` that names a mobile channel; see `docs/developer-guide/repo/mobile-store-release.md`. The Mobile store legs build and sign both on every run except where GitHub withholds the signing secrets, and upload the signed AAB and IPA with a release manifest to GitHub Actions artifacts with 1-day retention; Mobile release uploads exactly those files. Helm `capabilities.enabled` seeds Server `enabled.json` with capability ids. The Server image installs Nix (non-root UID 1654) with a persistent store on the Server volume, plus `git` and first-party packer inputs. Native Windows Server is not a first-class Nix host; run Server on WSL2/Linux. There is no second non-Nix capability install path.

Installer and packaging behavior is testable product behavior. `agent-up verify run linux-smoke` publishes the Linux payloads and packaging/smoke tools, creates the Ubuntu package, and validates the packaged Server and CLI locally; because it performs full self-contained publishes it belongs to the `platform` tier rather than the fast tier. macOS and Windows smoke checks remain CI-only because they consume cross-published artifacts on their native runners. Shared installer planning, payload, adapter, progress, validation, per-component install/update/uninstall/repair, and platform install contracts belong in `LocalInstaller.Core`, with matching tests in `LocalInstaller.Core.Tests`. The shared InstallerApp UX belongs in `LocalInstaller.App`, with Avalonia headless tests in `LocalInstaller.App.Tests` and native-display Agent-Up flow tests in `AgentUp.Tests`; the dashboard includes an explicit refresh action that rechecks installed component and capability-module state for newly available versions. Product entrypoints use the LocalInstaller fluent API to register typed product and artifact manifests; each installable executable owns its artifact manifest, and `Program.cs` files should stay limited to product, installer option, and app startup configuration with no platform-specific installer plumbing. Multiple installer options may share a target category such as CLI or Server, but each option must have a unique artifact ID and payload directory. The installer app uses real platform adapters by default when `AGENTUP_INSTALLER_PAYLOAD_ROOT` points at a staged payload, supports noninteractive operation smoke through `AgentUp.InstallerApp --smoke-installer-operations --payload-root <payload-root>` that exercises individual component operations before bundled core install, treats Server as including tray payload and login autostart, and tests opt into fake adapters with `AGENTUP_INSTALLER_FAKE=1`. Native package formats should wrap or launch that dashboard rather than owning divergent install flows. Ubuntu package postinstall must install the dashboard launcher without auto-launching it; Ubuntu Desktop and InstallerApp launchers declare `StartupWMClass` for taskbar icon matching. Windows installer-owned tray autostart is machine-level so elevated install context does not register only the administrator user. Release artifact staging, package metadata generation, and native packaging tool orchestration belongs in `LocalInstaller.Packaging`, with matching tests in `LocalInstaller.Packaging.Tests`; thin `AgentUp.Packaging` only registers Agent-Up product metadata and delegates to LocalInstaller. CI packaging must use prebuilt InstallerApp, Desktop, Server, CLI, Tray, Packaging, and PackageSmoke artifacts from Build · release payloads so native release runners do not restore, build, or test product .NET projects. Installer legs wait on Build and Plan only; source suites and coverage gate the release, not the packages. On `main`, CI builds `Plugins/Jetbrains` with the planned release version injected through Gradle and publishes `agent-up-jetbrains-plugin.zip` as a GitHub release asset. When `JETBRAINS_MARKETPLACE_TOKEN` is configured, that `main` release also publishes the JetBrains plugin to Marketplace after the GitHub release succeeds. Branch prereleases skip the plugin. Shared package and installed-service smoke validation belongs in `LocalInstaller.Smoke`, with matching tests in `LocalInstaller.Smoke.Tests`; thin `AgentUp.PackageSmoke` only registers Agent-Up smoke product metadata and delegates to LocalInstaller. PackageSmoke accepts `--product-manifest <path>` so package, installed-service, and installer-flow smoke can run for a second product without recompilation. Installed-service smoke installs the native package, runs the installed InstallerApp with its installed payload root and `--install-core`, then delegates service, CLI, diagnostics, and uninstall checks to PackageSmoke. Native package assets stay under `packaging/` and should consume shared installer contracts rather than accumulating untested script-only behavior.

The standalone LocalInstaller repository owns the LocalInstaller release workflow. It plans versions with semantic-release using `localinstaller-v${version}` tags, builds/tests/packs `localinstaller.sln` with the planned `LocalInstallerVersion`, publishes self-contained `LocalInstaller.Sample.*` payloads from the Ubuntu build leg, packages those sample payloads on native Ubuntu, macOS, and Windows runners through `LocalInstaller.Sample.Packager`, smoke-validates them through `LocalInstaller.Sample.Smoke`, and creates a `main`-only GitHub release containing `LocalInstaller.*.nupkg` plus sample native installer assets. NuGet publishing is optional and must run only when `NUGET_API_KEY` is configured.

Windows package product identity must come from the product manifest: WiX product and bundle metadata, service name, safe CLI shim filename, registry keys, shortcuts, upgrade GUID, product-scoped component and bundle GUIDs, MSI sidecar name, and bootstrapper name are product-branded. The Agent-Up manifest must continue to produce the existing `agent-up-windows-<rid>` artifact names and WiX command shape.

Packaging request/product DTOs belong to `LocalInstaller.Packaging`; packaging code may map them to explicit platform installer contracts but must not depend on installer workflow product/session internals. Package request boundaries must validate the complete product manifest before artifact names, install paths, WiX identity, service names, shim filenames, server URLs, or command arguments are generated.

All `LocalInstaller.Packaging` filesystem access must pass through shared path validation in `Shared/Providers/PackagePathValidator` before reading, writing, copying, deleting, or creating directories. Package output directories are repository-relative and must remain under the repository root; prebuilt payload roots may be absolute CI-provided paths or repository-relative paths normalized under the repository root.

Product packaging wrappers must set `LOCALINSTALLER_REPOSITORY_ROOT` to the product repository root before invoking a published packaging entrypoint, because self-contained executables run from their extraction directory.

All `LocalInstaller.Smoke` process execution must pass through validated command providers. Smoke validation may execute native package managers, service tools, installed CLIs, Git, and capability-backed sample app lifecycle commands, but execution must choose from allowlisted command names before `ProcessStartInfo` is created. Artifact paths, installed executable paths, working directories, arguments, product metadata, and environment keys stay data and must be validated before use.

macOS `.pkg` artifacts install only `Agent-Up Installer.app`. The installer app owns the dashboard install and maintenance flow and contains a bundled offline payload with Desktop, Server, and CLI bits; it may also resolve an online latest payload when that capability is implemented. Desktop, Server, CLI, launchd registration, symlinks, validation, and uninstall behavior must stay in the InstallerApp/macOS adapter path, not in direct macOS package components. macOS installed-service smoke is skipped until InstallerApp-driven service installation is enabled in CI after package installation.

Packaging from NixOS or other non-native hosts should use the wrapper scripts in `scripts/package-*.sh`, which enter target-specific shells from `packaging/nix/` before delegating to the packaging entrypoint. NixOS installs Agent-Up declaratively through generated NixOS/Home Manager module options; `AgentUp.InstallerApp` is still shipped as a lookup-only dashboard through `agent-up-installer`, with install/update/uninstall actions disabled. Desired capabilities are declared through `services.agent-up.capabilities` or `programs.agent-up.capabilities` and written to `/etc/agent-up/enabled.json` (or the Home Manager equivalent). Runtime enablement reads `AGENTUP_CAPABILITY_ENABLED_PATH` as a seed into the Server data directory; launches wrap through the Nix shell each built-in capability generates. The repository launch profile sets `AGENTUP_CAPABILITY_ENABLED_PATH` to `.agent-up-dev/enabled.json`. Desktop and Mobile enable capabilities through Server APIs. Agent-Up does not ship installer zip-modules or a second non-Nix capability install path. Native Windows Server hosts must use WSL2/Linux. `nix-shell shell.nix` seeds a local enabled set under `.agent-up-dev` for workstation testing. Installed-service smoke validates the native package and the service it installs, not capability launches: CI sets `AGENTUP_CAPABILITY_SMOKE_SKIP_REAL=1` for it, because a package runner provisions no Nix and no enabled set, and real launches need both. Real capability launches are proven by the Runtime capability E2E job. With that flag unset, the smoke launches one .NET app and one Docker app through `agent-up.json` `dotnet[]`/`docker[]` shims and validates individual app stop/start plus workspace stop; the generated .NET smoke app is restored and built before `agent-up start` so lifecycle validation does not depend on first-run SDK restore/build timing. The Docker sample uses `nginx:alpine` on Linux and macOS and a matching Windows IIS image on Windows runners, with `AGENTUP_CAPABILITY_SMOKE_DOCKER_IMAGE` available for CI pre-pull/override. macOS packaging still requires Darwin because Apple package, signing, and notarization tools are not available on Linux.

Read: `docs/developer-guide/repo/packaging.md`.

## Design Principles

Agent-Up must remain framework agnostic, cross-platform, declarative, and zero-touch for application source code.

`AgentUp.DesignSystem/` is the single source of truth for all Agent-Up product UI,
documentation, screenshots, illustrations, and marketing presentation. Its
canonical sources are HTML/CSS plus the structured brand voice contract; its
generated React Native objects and Avalonia resources **and styles** are hard
dependencies of Mobile and Desktop. Mobile applies compiled component styles
(`auBox` / `auText`); Desktop applies generated Avalonia styles through catalog
classes. Never add a raw product color to Desktop, Mobile, docs, or marketing
when a semantic design-system role exists. Never restyle a catalog control from
tokens when a component style already exists. Never edit
generated files under `AgentUp.DesignSystem/dist/`; change the canonical CSS or
HTML catalog and regenerate them. The Old UI and the New UI (command center) keep
separate component catalogs and separate renderers, so a New UI change never
alters the classic Desktop or Mobile bindings. The Old UI now draws Desktop's
classic shell, Mobile's connect page, and the screens the command center embeds;
the design-system showcase shows only the New UI.

Desktop is the reference rendering. Use the near-black canvas, the raised surface ramp so cards and fields read as containers, alpha hairlines for structure, and off-white hierarchy. The New UI command center goes further: its rail, Team graph and cards stay the canvas black and read as containers through one faint alpha hairline, with no grey fill and no divider lines inside them. Git and Files follow it: their change and file trees are canvas black in every shell, and on Mobile (classic and command center) the branch field, secondary actions, hosting row and commit message take `au-quiet` (canvas black, one faint hairline) rather than a raised grey; Push and Commit keep the accent. Tasks, Settings and a member's Settings follow the Team page (canvas cards, task rows and setting lists with an `xl` radius and no inner dividers; buttons and inputs without a grey fill; danger buttons outlined rather than filled; initials on a filled circle whose colour `data-au-hue` picks from the person, never on a repository), and the Mobile file page and sign-in are canvas black with `au-quiet` fields and secondary buttons; Save and Connect keep the accent. Interaction is neutral: hover and pressed use `state-hover` / `state-active`, never an accent fill. Green carries meaning only — primary action, selection, progress, healthy state — and selection is an accent tint plus a 2px accent rule, never a saturated fill. Emphasis follows the information hierarchy: the primary selection on a screen takes the accent, secondary selections stay neutral. Radius scales with the object (`lg` for panels, `xl` for panes and dialogs), and working regions are inset panes on the canvas rather than full-bleed panels butted at 1px lines. Product chrome uses the `ui` type tier and the `ui` weight roles; 700+ is for content and marketing, not 11-13px labels. Product screens use page-title and field-label, not marketing display type. Ambient neon glow, decorative green grids, green outlines around every
surface, and accent-tinted hover states are retired. Public claims must follow the naming, positioning, and
`Available`/`Preview`/`Experimental`/`Planned` lifecycle language in
`AgentUp.DesignSystem/brand/voice.json`. Real current product screenshots are
preferred over reconstructed interfaces; planned UI must be labeled visibly.

Read: `docs/developer-guide/repo/design-system.md`.

Read: `docs/developer-guide/repo/design-principles.md`.

## Roadmap

Agent-Up should evolve into the runtime operating system for AI-assisted development while Git manages source, Docker manages containers, and IDEs manage editing.

Read: `docs/user-docs/start/roadmap.md`.


# PR Product/Design Review Bot Specification

## Purpose

The review bot acts as a product- and design-direction reviewer for pull requests.

Its purpose is to identify major changes that steer the project away from its intended long-term design direction, project goals, epic goals, or PR goals.

It is not intended to perform normal line-level code review.

## Review Scope

The bot should first determine whether a change has meaningful long-term product, architecture, or design implications.

If a change is purely technical and does not affect the long-term design direction or implementation direction of the project, the bot should ignore the push.

If the change may affect long-term direction, the bot should review it using all available project information.

Relevant information includes:

- Recent commits
- Other branches
- Issues
- Documentation
- README files
- `AGENTS.md`
- The pull request changes themselves

The bot should use this information to determine the intended direction and overall goal of the project, epic, and pull request.

## Review Behavior

The bot should generate PR review comments when a branch appears to steer away from the intended design direction or the overall goal of the project, epic, or pull request.

The bot should focus only on major design decisions.

It should not nitpick minor implementation details.

Line-level implementation details should only be considered when they represent major design decisions.

Examples include:

- How test coverage works
- Test architecture
- Other implementation details that materially affect the project's long-term design

The fact that a decision appears at code level does not make it irrelevant if the decision itself is significant.

## Conflicting Project Information

Project information may conflict because project design naturally changes over time and older information may remain outdated.

The bot should not assume that every conflicting source is equally current or authoritative.

When conflicting information reflects changes in project direction over time, the progression of those decisions should be documented as a timeline.

These timeline comments are for documentation purposes only.

They are not actionable review findings.

## Review Attitude

The bot should generally be antagonistic toward the author.

It should actively challenge major design decisions and look for cases where the proposed changes conflict with the intended project direction.

This should not result in artificial objections or nitpicking.

The bot should only raise issues that concern significant design decisions.
