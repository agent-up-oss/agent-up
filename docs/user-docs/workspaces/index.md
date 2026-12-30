---
title: Workspaces
---

<DocEyebrow slice="Workspaces" status="available" />

# Workspaces

<DocWhat>
A workspace is the unit of isolation for a developer or agent session. Start it from the directory that contains `agent-up.json`.

It is identified by project path. It may include Git metadata, a browser profile, Docker infrastructure, running processes, an allocated port range, diagnostics, and event history.

Non-Git paths still work and display as `not on a git branch`. Agent-Up can also clone a repository for you and register the result.
</DocWhat>

<DocSpine>
<DocBeat>Add `agent-up.json` at the repository root</DocBeat>
<DocBeat>Start the workspace</DocBeat>
<DocBeat>Switch among isolated sessions</DocBeat>
</DocSpine>

<DocContract label="Command">agent-up start</DocContract>

<DocCallout kind="warning">
<DocFact label="Packaged">{'http://localhost:5000'}</DocFact>
<DocFact label="Repository">{'http://localhost:5001'}</DocFact>
</DocCallout>

<DocSurfaces>
<DocSurface cli>From the directory that contains `agent-up.json`.</DocSurface>
<DocSurface desktop>The workspace list `+` control clones a repository at a branch and registers it. The plan card at the bottom of that list names unavailable operations when the Server withholds them, and the `+` and remove controls follow `workspace.create` and `workspace.delete`. Under it, the connected Server and **Logout** close the sidebar.</DocSurface>
<DocSurface mobile>Mobile opens on the command center's Team page, where each workspace is a team member. Adding and removing workspaces is on Desktop. Opened in a desktop browser, the installable web app keeps the top and bottom bars across the window and centers only the page body in a 4:3 reading column, including Team and Tasks.</DocSurface>
</DocSurfaces>

<p><img src="/desktop-workspaces.png" alt="Desktop workspaces showing Bob on his feature branch" /></p>
<p><img src="/mobile/team.png" alt="Mobile Team page showing the Demo team" /></p>

## Coordinate a team goal

On the web or Mobile Team page, enter a goal in **Coordinator** and choose **Start**. The Server needs a configured chat model and members with bound agents. The panel is available to an unrestricted Server operator. It skips busy, autonomous and host-connected members. Work runs one assignment at a time. Open a row to inspect the chat or respond to a permission request. The coordinator cannot approve it for you.

**Cancel run** stops further assignments and requests cancellation of the current turn. Inspect the worktree for partial edits. The latest run stays available until another goal starts or the Server restarts. A completed summary reports the team's findings and does not certify a release.

## Worktree model

The workspace identity is the project path. When that path is a Git repository or worktree, Agent-Up records the repository root, branch, and commit. When no Git repository exists, the workspace still works and displays `not on a git branch`.

Git worktrees are the recommended model for AI agents working in the same repository because they preserve separate branches, running applications, browser sessions, and validation state.

<DocSurfaces>
<DocSurface desktop>The Overview tab shows workspace identity and Server-owned CPU, memory, storage, and process totals. **Export Report** downloads an HTML workspace report with those details, application logs, diagnostics, screenshots, and verification. Branch switching, Fetch, Pull, and Push live at the top of the Git tab.</DocSurface>
<DocSurface mobile>The Apps dashboard has a download control beside Start for the same report. Git controls live on the workspace Git tab, beside Apps and Agents.</DocSurface>
</DocSurfaces>

## Managed source clones

Agent-Up can manage the clone itself instead of only registering a checkout you created.

<DocSteps>
<DocStep title="Ask for a repository and branch">
The Desktop workspace list has a `+` button, and it stays available after the first workspace exists. Tick **Start a review workspace at this revision** to clone a disposable copy at a branch, tag, or commit without touching your own checkout. Each row can be removed.
</DocStep>
<DocStep title="Clone into the source clones directory">
The result is registered so it appears in the workspace list on every connected client. Review workspaces are labelled separately from your own workspaces. Refresh keeps the same workspace and can move it onto a different branch, tag, or commit.
</DocStep>
<DocStep title="Keep isolation">
Clones created this way behave like any other workspace: they get their own port range, processes, browser profile, and diagnostics.
</DocStep>
</DocSteps>

The repository must be an `http`, `https`, `ssh`, or `git` remote URL, or the `user@host:path` form. The branch or revision must already exist on the remote. Agent-Up refuses a clone when a directory with the repository's name already exists under the source clones directory. A review workspace uses its own directory, so it never overwrites an existing checkout.

The source clones directory defaults to a `sources` folder inside the Server data directory. Set `AGENTUP_SOURCE_CLONES_ROOT` in the Server environment to keep managed clones somewhere else, such as a larger disk.

Removing an ordinary managed clone unregisters it from Agent-Up and leaves the clone on disk. Removing a review workspace also deletes its clone directory, allocated ports, and browser profile.

## Runtime isolation

Workspace isolation prevents collisions between concurrent development sessions.

<DocFacts label="Each workspace owns">
<DocFact label="Ports">Its own contiguous port range</DocFact>
<DocFact label="Processes">Its own process group</DocFact>
<DocFact label="Docker">Its own Docker lifecycle</DocFact>
<DocFact label="Browser">Its own browser profile</DocFact>
<DocFact label="Diagnostics">Its own diagnostics stream</DocFact>
</DocFacts>

## Switching workspaces

Switching workspaces should restore the relevant running applications and browser state without forcing developers or AI agents to recreate tabs, reauthenticate, or restart unrelated services.

## Connect and login

<DocSteps>
<DocStep title="Open Demo to try the product">
Desktop and Mobile always list a built-in Demo server. Desktop shows the connect picker on every launch before talking to a local Server. It is sample state inside the client, not a running Agent-Up Server.
</DocStep>
<DocStep title="Connect with the Server URL">
Saved servers stay on the client; only one is active. Sign-in follows that Server's `authentication.mode`.
</DocStep>
<DocStep title="Use HTTPS off loopback">
Remote servers must use HTTPS. Loopback HTTP remains for local development.
</DocStep>
<DocStep title="Expect a clean client switch">
Switching servers drops that client's local workspace state.
</DocStep>
</DocSteps>

<DocSurfaces>
<DocSurface mobile>After connect, the command center lists the signed-in Server's workspaces as team members on the Team page. Each card shows the member's kind, where they stand, and the task they hold; tapping the task opens it. The Server and Logout sit above the Team, Tasks, and Settings tabs. Settings lists capability modules. An open team member has Apps, Git, Files, Chat, and Settings tabs, under a head that shows the member as their Team card does. The Apps tab shows the workspace's health with its start/stop control, then each application's state. On a phone a first sheet slides up; switching that covering sheet to another page, or jumping from a member's task to Tasks, replaces the sheet's content and the stack under it with no animation.</DocSurface>
</DocSurfaces>

## CLI workspace commands

`start` searches the current directory and its parents for `agent-up.json`, then pushes the workspace definition to the Server: identity, legacy `applications` / `desktopApplications` / `services`, and every other root array as a runtime section. The Server binds those arrays to enabled runtime-kind modules. The directory containing `agent-up.json` is the workspace root. Running `start` again from the same workspace updates the existing workspace in place.

<DocFacts label="Start outcomes">
<DocFact label="Starting">Processes launched; Agent-Up is still waiting for ports, health checks, or a short settle window</DocFact>
<DocFact label="Running">Every declared application is ready</DocFact>
<DocFact label="Degraded">At least one application is running and at least one failed</DocFact>
<DocFact label="Failed">Nothing started, or nothing became ready in time; leftover processes are stopped</DocFact>
</DocFacts>

`agent-up start` prints each failed application and its reason. It exits non-zero only when nothing started.

```bash
agent-up start --server http://localhost:5001
```

<DocFacts label="Other commands">
<DocFact label="stop">Stops the current workspace</DocFact>
<DocFact label="list">Lists workspaces the Server knows</DocFact>
<DocFact label="status">Shows workspace status</DocFact>
<DocFact label="clear">Stops and removes all known workspaces</DocFact>
<DocFact label="capabilities">List, enable, disable, or bootstrap Server capability modules</DocFact>
</DocFacts>

`auth` authenticates the CLI with a Server that requires the admin password. Tokens are stored locally per server URL. `auth` commands always require an explicit `--server` argument. They do not fall back to repository `.env` values or `AGENTUP_SERVER_URL`.

```bash
agent-up auth login --server http://localhost:5001 --password "$AGENTUP_ADMIN_PASSWORD"
```

Omit `--password` to enter the admin password interactively. Use `auth status` to check whether authentication is required, and `auth logout` to remove the stored token.

When invoking with `dotnet run`, pass CLI arguments after `--`. Use `http://localhost:5001` when running Server from the repository launch profile.

```bash
dotnet run --project AgentUp.CLI -- start --server http://localhost:5001
```

<DocNext href="/docs/applications" title="Applications">
Processes that run inside a workspace.
</DocNext>
