---
title: Team members
---

# Team members

The sandbox omits redundant file binds beneath an allowed read-only directory. This keeps interpreter symlinks in Nix profiles usable without expanding filesystem or network access.

<DocWhat>
One Server hosts many workspaces, and each workspace is one team member with its own checkout and its own orchestration. The member kind fixes what that workspace's agent may read, write, drive, and raise. This page is the contract for that matrix and for the in-process agent PM reviewers, epic managers, and security researchers run on.
</DocWhat>

<DocFacts>
<DocFact label="Read">{'GET /api/workspaces/{id}/agent/member'}</DocFact>
<DocFact label="Change">{'PUT /api/workspaces/{id}/agent/member'} with `{ "kind": "Author" | "DevReviewer" | "PmReviewer" | "EpicManager" | "SecurityResearcher", "systemPrompt"?, "customizationPrompt"? }`</DocFact>
<DocFact label="Default">`Author`</DocFact>
<DocFact label="Definition">`TeamMemberGrants` in the Server Agents slice</DocFact>
</DocFacts>

## Matrix

| Kind | Reads repository | Writes repository | Starts its workspace | Drives browser | Submits reviews | Fixture |
|---|---|---|---|---|---|---|
| `Author` | yes | yes | yes | yes | no | ACP coding CLI |
| `DevReviewer` | yes | no | yes | no | yes | ACP coding CLI |
| `PmReviewer` | no | no | no, the Server starts it | yes | yes | in-process |
| `EpicManager` | no | no | no, the Server starts it | yes | no | in-process |
| `SecurityResearcher` | no | no | no, the Server starts it | yes | yes | in-process |

Authors and dev reviewers work on code, so they run an ACP coding CLI against their checkout: Claude, Codex, or Cursor today. PM reviewers, epic managers, and security researchers have nothing to do with code and skip that layer.

Each kind also has a default unattended role: authors take picked issues and end with a proposal, reviewers take proposals awaiting their review and end with a verdict, and epic managers wake when a ticket in their epic merges and end with an assessment. The Server commits, pushes, and posts for them under the member's own forge account; see [Team pipeline](/developer-guide/agents/autonomy#team-pipeline). `GET` returns that kind's default `systemPrompt` until a Settings save stores a different one, plus `defaultSystemPrompt` so a client can tell they differ, and `customizationPrompt` when one is set. Changing `kind` without `systemPrompt` replaces a stored system prompt with the new kind's default and keeps customization. Command-center member Settings warn before that overwrite only when the draft system prompt is not the current default.

A review raises threads another member must address, so only reviewers submit one, through `submit_review` on `/mcp/tasks`. Authors still post plain proposal comments, and address threads through `enqueue_review_fix_commit`.

## Enforcement

Every enforcement point reads `TeamMemberGrants`; none restates the rule.

- **Binding.** Binding, scheduling, or resuming an agent of the other fixture is refused with a typed error naming the member kind.
- **Permission policy.** `PUT .../agent/policy` refuses an allow rule outside the grant. A member that cannot write may allow only named `Execute` commands, because an unscoped command can write the worktree. A PM may allow only `Network`.
- **Forge reviews.** `ForgeService.SubmitReviewAsync` refuses an `Author` workspace; `POST .../forge/reviews` answers `403`. REST, an in-process agent, and any later caller meet the same check.
- **MCP.** A session pinned to a workspace by a `workspace` claim is narrowed to the member's operation permissions after the token, workspace, and role narrowings. Each narrowing only removes. An ACP agent is pinned the same way through the session credential its offered MCP servers carry, which also carries the member's permissions for the endpoint floors.
- **Changing kind.** Refused while autonomy is active, while the bound agent is the wrong fixture, or while a stored policy rule exceeds the new grant.
- **Linux.** Every ACP agent starts inside bubblewrap through `IAgentSandbox`, so the grant holds even for an agent that never asks permission. See below.

## Agent sandbox

The Server runs inside its Nix shell, which supplies bubblewrap. `BubblewrapAgentSandboxProvider` wraps each ACP launch, and `AgentSandboxLayout` decides the view from the member's grant. The view is an allowlist; anything not listed is absent.

| Path | Author | Dev reviewer |
|---|---|---|
| `/lib*` | read-only | read-only |
| `/nix` | read-only, daemon socket writable | read-only, daemon socket writable |
| Server PATH entries, capability shells, `DOTNET_ROOT`, the agent's package, local `python3` | read-only | read-only |
| Per-workspace agent CLI home under the data directory (ACP and subscription login) | writable | writable |
| Its clone | writable | read-only |
| Its `.git` (both directories of a linked worktree) | read-only | read-only |
| Host `/etc`, `/usr`, the rest of the data directory, other clones, the service account's home | absent | absent |

`/nix` is read-only on every host, because the store holds the bubblewrap the Server starts the next agent with. A single-user Nix install has no daemon, so an agent cannot add packages there. The Server looks for the daemon's socket file, not its directory, which installers leave on single-user hosts too.

The agent is executed by the path found on `PATH`, not the symlink's target, and the target's directory is mounted beside it. Some tools are links to a multi-call binary that reads its mode from `argv[0]`, so following the link would run the wrong one. The agent also gets a private `/tmp`, its own PID, IPC, UTS, and network namespaces, and no capabilities. A Server that runs as root maps the agent to an unprivileged user in its own user namespace. It has no route to the host network. MCP and model HTTP for OpenCode, Claude, Codex, Cursor, and Ollama-compatible endpoints are forwarded by the Server over that loopback; OpenCode's stored token never enters the jail. Its environment is cleared to a short allowlist (locale, certificate, and Nix variables, `PATH`, `DOTNET_ROOT`) plus what the Server sets for it, so `AGENTUP_ADMIN_PASSWORD` and other Server secrets never reach it.

The agent reaches the Server over a Unix socket. `AgentSocketGateMiddleware` answers `404` there for everything except the model proxy and MCP with a live session credential, so an agent cannot call the REST API that answers its own permission requests.

### OpenCode commands

OpenCode's process holds its model key, its MCP credential, and its saved approvals, and a command it starts would inherit all of it. The Server therefore writes a shell for OpenCode (`AgentCommandShell`) that starts every command in a second bubblewrap:

- its own process and network namespaces, with loopback only: a command reaches neither the Server nor the network,
- a cleared environment with tool variables only, and a HOME under `agent-commands/` that is separate from OpenCode's,
- the same view of the clone as the agent, without the agent's home, and with the Nix daemon's socket directory empty.

Of `Agents:opencode:Environment`, only the tool variables `AgentCommandShell` names, such as `PATH` and the certificate paths, reach commands, so never put a secret in one of those. A background process does not outlive its command. bubblewrap itself is started with an empty environment, because a command can read the environment of the supervisor process in its own sandbox. Claude, Codex, and Cursor run commands in the agent's sandbox, without this second one.

A Linux host without bubblewrap fails the session start with that cause. bubblewrap is Linux only; on macOS the agent starts with the cleared environment but its filesystem and network are not confined, and the Server does not forward its model HTTP, so the clone-level and network guarantees hold only on a Linux Server. Running the agent with the Server's own permissions instead would let a reviewer write the clone. In a container, bubblewrap needs unprivileged user namespaces; Ubuntu 24.04 hosts may need `kernel.apparmor_restrict_unprivileged_userns=0`.

## In-process agent

The `ollama` agent runs inside the Server against an Ollama-compatible `/api/chat` endpoint with tool calling. It is listed only when `AGENTUP_OLLAMA_MODEL` is set. `AGENTUP_OLLAMA_URL` defaults to `http://127.0.0.1:11434`. Use a vision-capable model so screenshots carry information.

It answers ACP v1 (`initialize`, `session/new`, `session/prompt`, `session/cancel`), so scheduling, the event stream, permission decisions, the loop kernel, and both clients treat it like any other agent. It has no process, no filesystem, and no shell.

Its tools come from the Server's own `/mcp/tasks`, `/mcp/browser`, `/mcp/security`, and `/mcp/orchestration` over loopback, through `LoopbackMcpClientProvider`. `AGENTUP_INPROCESS_MCP_URL` overrides the dialed listener. `InProcessAgentToolService` narrows them three ways, each only removing:

1. Tools that name their workspace through `workspaceId`. That parameter and `worktreePath` are removed from the schema the model sees and supplied by the host.
2. Tools whose `McpToolPermissionMap` permission the member grant holds.
3. The one workspace the agent belongs to.

Two host tools sit beside them; they are not MCP tools. **Submit review** goes through the forge review check and records `ReviewSubmitted` for the role termination. **Complete task** ends the loop task.

Every tool call except Complete task is first sent as ACP `session/request_permission` with tool kind `fetch`, which `DeclaredPermissionPolicy` classifies as `Network`. A PM's autonomy policy is therefore one `Network` allow rule, and without a policy a person approves each call.

## Security researcher

A security researcher is an autonomous workspace with role trigger `ProposalAwaitingReview` and termination `ReviewSubmitted`. Like a PM reviewer it tries the running revision, but it attacks from the outside: it never reads the repository, and it holds `security.exploit` where the other kinds hold `git.read` or browser control alone.

The tools are the `Security` slice's MCP surface on `/mcp/security`. Each of the six requires `security.exploit`, and the commands are a closed allowlist:

| Tool | Command | What it answers |
|---|---|---|
| `security_port_scan` | nmap | which ports in the workspace range actually listen, and what answers |
| `security_fingerprint` | whatweb | the framework and version surface of the target |
| `security_directory_scan` | gobuster | unlinked paths and files reachable through a wordlist |
| `security_vulnerability_scan` | nikto | known weaknesses matched against the fingerprint |
| `security_sql_inject` | sqlmap | whether a query parameter is injectable and what it yields |
| `security_credential_brute` | hydra | whether the login form falls to the wordlist |

- **Targets.** Each tool takes an absolute `http`/`https` URL whose host is loopback and whose port is inside the caller workspace's allocated range; anything else is a refusal before a process starts. `security_port_scan` takes any loopback URL of the application and scans the whole workspace range on that host.
- **Arguments.** Tool parameters choose only options: a form path, field names, failure text, file extensions, an explicit username. No parameter becomes an executable path or is spliced unvalidated into the command line.
- **Wordlists.** `security_directory_scan` and `security_credential_brute` consume SecLists through `AGENTUP_SECLISTS_ROOT`; without that root the two wordlist tools fail with a `not installed` remedy rather than an empty scan reading as a clean result.
- **Execution.** Tools run on the Server host under a per-tool timeout (60 to 240 seconds, 420 for a `deep` sqlmap run) and return captured output, exit status, and run state. A missing Kali binary surfaces in the tool result, not as a crash.
- **Review.** Findings land through the same `submit_review` contract as the other reviewer kinds, with browser screenshots as artifacts to show what an exploit actually gave an attacker.

## Epic manager loop

An epic manager is an autonomous workspace with role trigger `EpicTicketMerged` and termination `EpicAssessed`. Its ACP session is keyed to the epic, not to one loop attempt, so a later merge in the same epic resumes that conversation. `create_ticket` opens a follow-up issue on the epic and does not terminate; only `submit_epic_assessment` or `ASSESSMENT: COMPLETE` / `ASSESSMENT: MORE_TICKETS` does. The Server starts the workspace on the default branch so the manager can try the product, the way a PM reviewer tries a revision. Team cards and the Apps workspace both name that default branch and link the epic the manager holds.

## Epic manager external access

A deployed default branch, such as a staging environment on a cluster, lives outside the Server host. An epic manager may reach it, and only an epic manager. The Server's `ExternalAccess` slice owns the rule.

- **Allowlist.** `epicManager.allowedDomains` in `agent-up.json`, read with `git cat-file` from the workspace's `HEAD`, never the working tree. An epic manager cannot write the repository, so the list is what was reviewed and merged. Entries are exact host names; a scheme, port, path, wildcard, IP address, or loopback name drops the entry and is reported.
- **Browser.** `browser_navigate` accepts an allowlisted domain for an epic manager. The epic manager's Chromium launches behind a per-workspace loopback egress proxy with `--proxy-bypass-list=<-loopback>`, so page fetches, XHR, and WebSockets meet the same rule. The proxy admits the allowlisted domains plus this workspace's own HTTP application ports, and answers anything else `403`. A browser launched before the kind changed is relaunched on its next use.
- **Addresses.** The proxy resolves the name on the Server host and refuses a domain that resolves to loopback, unspecified, link-local, or multicast addresses, or to an address one of the Server host's own interfaces holds (`IServerAddressProvider`), then connects to exactly the addresses it checked. Private ranges stay allowed, because a cluster ingress usually lives there.
- **Requests and tunnels.** Plain HTTP is forwarded as a request whose `Host` header is replaced by the authority that was checked (RFC 9112 §3.2.2), so a shared edge that routes by Host cannot be steered elsewhere. A `CONNECT` tunnel to an external host must be port 443; the proxy does not decrypt TLS, so on a shared edge it holds the connection to the checked name and address, not to the SNI or Host inside it. A client that stops sending after its request still receives the whole answer.
- **Approvals.** A `browser_navigate` to an external host carries the proxy it was approved under (`BrowserCommandDto.RequiredProxy`). The dispatcher refuses it if the session that would run it was relaunched without that proxy, so an approval cannot outlive a change of member kind.
- **Desktop applications.** Hosted desktop applications in an epic manager's workspace start with `HTTP_PROXY`, `HTTPS_PROXY`, `ALL_PROXY` (and lower-case forms) pointing at that proxy and `NO_PROXY` empty. This routes clients that honor proxy variables. It does not confine a process that ignores them: hosted applications run outside bubblewrap for every member kind.
- **Prompt.** The epic manager's turn names its allowed domains, so it knows where the deployment is.
- **Every other member kind** gets no proxy, no environment, and the loopback-only `browser_navigate`, exactly as before. bubblewrap is unchanged for every kind; the epic manager runs in process and was never inside it.

`ExternalAccessE2E` proves this against a real nginx edge; see [Testing](/developer-guide/repo/testing).

## PM review loop

A PM reviewer is an autonomous workspace with role trigger `ProposalAwaitingReview` and termination `ReviewSubmitted`. Its prompt names the proposal id, title, and URL. An unmet termination after `Completed` still stops as `blocked:awaiting-input`.

```json
{
  "prompt": "Review the running product against the proposal. Report what a user would notice.",
  "tools": [],
  "trigger": "ProposalAwaitingReview",
  "termination": "ReviewSubmitted"
}
```

## Tests

`TeamMemberGrantsTests` holds the matrix. `AutonomyHttpTests` covers the member routes, fixture refusal, and policy refusal. `ForgeServiceTests` covers the review gate. Provider tests cover the chat request shape, loopback MCP sessions, schema pinning, and the ACP emulation with a scripted model. `SecurityTargetValidator` and the catalog builders hold the loopback-and-range rule and the closed command shapes; `SecurityToolsAttackE2ETests` (`Category=SecurityToolsE2E`, CI leg Backend · Security tools) drives all six tools against a real vulnerable app, including a real sqlmap extraction.

<DocNext href="/developer-guide/agents/sign-in" title="Sign-in">
Subscription sign-in transports for ACP coding CLIs.
</DocNext>

## Coordinator

The Team page uses GET and POST on `/api/coordination` and DELETE on `/api/coordination/{id}`. An authenticated principal needs all Server operations and no tenant or workspace binding. The owner alone can inspect or cancel the latest run. One in-memory run per Server serializes up to eight distinct members, with a 45 minute deadline. Restarting does not replay assignments.

The configured in-process chat model plans and reconciles without tools. The scheduler checks the existing binding, role, branch and availability before dispatch. It holds the chat prompt gate for one turn and never puts an assignment into the interactive steering queue. A BLOCKED reply permits one follow-up in the same session. During each delegated turn the session credential cannot open MCP endpoints. The in-process tool host also checks a read-only subset on both listing and invocation. The normal permission request flow remains interactive. Logs correlate the operator and run with workspace sessions. Existing chat events carry prompts and responses.
