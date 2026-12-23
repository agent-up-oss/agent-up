---
title: Agents
---

<DocEyebrow slice="Agents" status="preview" />

# Agents

<DocWhat>
Each workspace keeps its own saved ACP sessions and has one active session at a time. Sign in with that agent's subscription, never an API key.

Desktop chrome for the live session is the **Agent** tab. On Mobile the session and its agent picker are a team member's **Chat** tab. Agent-Up does not collect API keys.
</DocWhat>

<DocSpine>
<DocBeat>Pick an available agent to bind it to the workspace</DocBeat>
<DocBeat>Complete subscription sign-in if the agent asks</DocBeat>
<DocBeat>Prompt in the live session, or watch an unattended loop</DocBeat>
</DocSpine>

<DocContract label="Chrome">Desktop Chat · Mobile Chat</DocContract>

<DocSurfaces>
<DocSurface desktop>The Agent tab lists saved sessions and streams the selected workspace session. The live session is labeled Current; every other row is Resume. Once an agent is bound, the picker hides and the tab shows that agent. When a pasted-code sign-in is waiting, the tab collects the code and sends it to the Server. The agent picker, saved sessions, and the unattended loop checklist, Enable autonomy, Activate, Cancel, and typed terminal are on the workspace **Settings** tab; the Agent tab keeps one summary line with a **Settings** button. A message sent while the agent is working steers its next turn instead of stopping it, and is marked **Steering · next turn**. Replies are formatted text with tables and highlighted code blocks you can copy, and each tool the agent used is one line you can open to see what went in and what came back. An edit opens to the lines it changed and shows how many it added and removed. Each turn says how long the agent worked.</DocSurface>
<DocSurface mobile>Agents shows the workspace's bound agent and opens its chat as an inner page. An unbound workspace shows a + action whose creation page lists agent capabilities already enabled on the Server. The unattended loop checklist, Enable autonomy, Activate, Cancel, and typed terminal are on the workspace Settings tab; Agents shows one summary line that opens it. Chat scrolls as one column, and the message box follows the transcript. While the agent is working, **Send** becomes **Steer**: the message is read on the next turn. Replies, work sections, edits, and timings read the same as on Desktop. Tapping a single tool call, edit, or thought opens it in a sheet from the bottom on a phone: drag it up to read it full screen, drag it down to close it. On a wider web window the same tap unfolds it in place, as on Desktop. Work sections still open in place. The tab bar stays.</DocSurface>
</DocSurfaces>

<p><img src="/desktop-agents.png" alt="Desktop Agent tab showing the agent bound to Bob's workspace" /></p>
<p><img src="/mobile/chat.png" alt="Mobile team member Chat tab talking to Codex" /></p>

## Workspace agent CLIs

Saved sessions from every enabled ACP agent appear together within the current workspace. Each row shows the agent, the agent-generated short description, and the branch last associated with the session. The live session is labeled Current. Select any other row to resume it. Sessions from another workspace never appear in this list.

Workspace agent chat uses the ACP agents built into the Server: Codex, Cursor, Claude, and OpenCode. The picker lists each one, enabled or not. The Server wraps those launches in Nix. Enable an agent from its row, Desktop capability chrome, or Mobile Settings. An agent whose software the Server cannot find cannot be enabled.

## OpenCode

OpenCode runs against a model served by an Ollama-compatible API instead of a subscription, so it has no sign-in. Once it is enabled, its Settings card expands with these fields:

- **Endpoint** — the API's base URL, such as `http://localhost:11434`. A bare host gets `/v1` added; an endpoint that already names a path is used as written.
- **Token** — optional, for a hosted endpoint. It is stored on the Server and never shown again; leave the field empty to keep it.
- **Model** — the model name the endpoint serves, such as `qwen2.5-coder:7b`.
- **Context window (tokens)** and **Maximum output (tokens)** — optional positive token counts. Set both together or leave both empty; output must be smaller than context. Use the limits your model can serve.

Agent-Up gives OpenCode its own tools - workspaces, commits, verification, the browser, diagnostics, and decisions - so it can start and inspect the workspace it works in.

Until Endpoint and Model are set, the OpenCode row reads **Needs setup**. OpenCode asks before every edit and command, so it can be bound as an author or a reviewer and run unattended under a permission policy like the other agents.

OpenCode follows your repository's `AGENTS.md`, or `CLAUDE.md` when there is none. It does not load the repository's own OpenCode configuration, plugins, or skills. On a Linux Server, the commands it runs have no network access, so install dependencies through your application's `install` command or on the workspace before asking OpenCode to build.

## Subscription sign-in

Sign in with the corresponding CLI's subscription login from Desktop or Mobile when the agent asks. Agent-Up runs that vendor's no-browser or device-code flow on the Server, shows the sign-in link (and Codex device code) in the client, and then starts ACP. An unavailable agent shows why: a disabled capability offers Enable on the row, missing software names what to install, and missing settings point to Settings.

## Workspace-bound agent

Choosing an agent on Desktop binds that module to the workspace, then starts the session. On Mobile, the Agents + action opens a creation page of enabled modules; a successful start creates the bind, while a failed start stays on that page without leaving a stale bind. A workspace with no bound agent is normal, not an error.

## Unattended loop

Autonomy is experimental and off by default. Enablement persists on the Server; the environment variable still wins when it is set. The workspace **Settings** tab on Desktop and Mobile shows the ordered Server and workspace precondition checklist, Enable autonomy, Activate, Cancel, and the typed terminal for how the loop stopped. The Desktop Agent tab and Mobile Agents show a one-line summary that opens it. When a workspace has no permission policy, Mobile offers **Configure permissions** for worktree reads, worktree writes, commands, and network access; anything not allowed stays blocked. In the command center, the autonomous toggle lives on that team member's **Settings** tab, and the chat shows only the conversation. A message typed while a turn is running is steering for the next turn; it does not cancel the loop.

## Team members

A PR gets at most ten submissions, counting the initial submission and nine changed revisions. The tenth can still succeed. If it receives a request for changes or fails CI, Agent-Up removes the task from the queue, stops offering it to the author, and closes the PR. Restarts do not bring it back. For a task linked to an epic, the epic manager receives an assessment asking it to rewrite the task or split it into smaller tickets. Repeated notifications and temporary runtime retries do not count as submissions.

Every workspace on a Server is one team member, and each has its own checkout and its own running applications.

- **Author** writes code with Claude, Codex, or Cursor. It can read and change the repository and use the browser.
- **Dev reviewer** reviews code with the same coding agents. It can read the repository and start its workspace to see the change run, but cannot change the code or use the browser. Its checkout is read-only to the agent, so a change fails even if someone allows it.
- **PM reviewer** reviews the product. It never sees the code: it uses the running application through the browser, takes screenshots, and reports what a user would notice.
- **Epic manager** portions work. It never sees the code: when a ticket in its epic merges, it checks the running product against the epic and opens follow-up tickets if more work is needed.
- **Security researcher** attacks the running application from the outside. It never sees the code: it maps the application's surfaces, looks for known weaknesses, tries to exploit what it finds, and reports what an attacker would get. It can only attack applications running in its own workspace on your machine, never anything else on your network.

Coding agents run in a sandbox. They see their own checkout and their tools, never the Server's settings or another workspace. On Linux, they have no general network; the Server forwards their model HTTP so OpenCode, Claude, Codex, Cursor, and Ollama-compatible endpoints still work. The Server needs bubblewrap for this. It is included when the Server runs from its Nix shell, the NixOS module, or the container image. On other Linux hosts, install the `bubblewrap` package. On macOS, agents are not confined to their checkout or network, and the Server does not forward their model HTTP; run the Server on Linux when reviewers must not be able to change code.

The command center's **Tasks** page lists every repository any team member's token can see, and refreshes that list and the open repository every 30 seconds. Each team member's **Settings** tab holds that member's own host URL and personal access token, on GitHub or Forgejo, along with their type, system prompt, customization, autonomous loop, and which agent they run. The system prompt starts as the default for that type; changing the type after you edited it warns that the modified system prompt will be replaced, and customization stays. GitHub.com is `https://github.com`. A Forgejo instance is the origin you sign in at. The instance unions those repositories. Opening a repository puts its name and Back on the nav, then four tabs. **Issues** is that repository's queue. Each task has at most one assignee, shown as a round initials circle: the member holding it, the member it is pointed at, or the host's assignee. **Dev review** and **PM review** are inferred from its open pull requests: those nobody has taken yet, those under review with the reviewer's name, and those already reviewed. The first reviewer of a kind to take a proposal keeps it for every later push, and each push has to be reviewed again. **Epics** lists GitHub milestones and Forgejo milestones or native epics.

On a phone each repository is a card with its counts: **Issues** reads active / queued / open, **Dev** and **PM** read active / required reviews, and **Epics** reads how many are open. Tapping a card opens the repository as a full-screen sheet with Issues, Dev review, PM review, and Epics in a bottom bar. Tapping a task opens it in a sheet stacked on the repository: its labels, who opened it, its description rendered as markdown, and its comments. An epic's description is that same formatted markdown, above its tickets. It lists those tickets (open first) and the epic manager, with in-app jumps and a host link on each; a ticket names its epic so you can jump back. Wider than a phone, the task opens as a page with a back button. Desktop opens the same sheet over the Tasks board. A first sheet slides up. Switching that covering sheet to another page, or jumping from a member's task link to the task under Tasks, replaces the sheet's content and the stack under it with no animation.

Each team member's card shows a pill for the work they hold: repository and number for an issue, **Epic** and number for an epic manager. That pill opens the issue or epic. The member's Apps page repeats it above the workspace, and names the branch the workspace is on. An epic manager works on the default branch, because its tickets land there directly.

When that default branch is also deployed, for example to a staging environment, the epic manager can check the deployment too. List its host names under `epicManager.allowedDomains` in `agent-up.json` and merge that change; see [Epic Manager](/docs/configuration/reference#epic-manager-object). The epic manager's browser then reaches those domains and nothing else outside the workspace. No other team member's browser reaches them.

Desktop applications the epic manager validates receive proxy settings that send them through the same rule. That only steers applications that honor proxy settings: it is not a network boundary, and a desktop application that ignores them can reach other hosts, in any team member's workspace.

Only reviewers submit reviews, so only their comments become threads an author must address. A PM reviewer, epic manager, or security researcher runs on a local Ollama-compatible model the Server talks to directly. Set `AGENTUP_OLLAMA_MODEL` on the Server, and `AGENTUP_OLLAMA_URL` when the model is not at `http://127.0.0.1:11434`, then choose **Ollama (in-process)** for that workspace.

<DocNext href="/docs/configuration" title="Configuration">
How to declare `dotnet[]` and `docker[]` shims.
</DocNext>
