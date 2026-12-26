# Agent Island

**Your AI coding agents, in a Windows Dynamic Island.**

[Download for Windows](https://github.com/Earr22/agent-island/releases/latest) · [中文说明](README.zh-CN.md) · [Report a bug](https://github.com/Earr22/agent-island/issues/new/choose) · [Discussions](https://github.com/Earr22/agent-island/discussions)

See which agent is running, what it is doing and how much of its limits is left. Get told the moment a task is done. At rest it is a thin line that uses no CPU.

![Agent Island opening from a thin line to the running agents with their limits, a finished-task notice, and a simulated Claude Code permission request](docs/images/demo.gif)

*Real native UI with simulated tasks, quota, and permission requests. All demo captions are bilingual (Chinese / English); the actual app interface is shown unchanged in Chinese, with an English control legend. [Watch or download the 15-second video](https://github.com/Earr22/agent-island/raw/refs/heads/main/docs/images/demo.mp4). No personal desktop or account data is recorded.*

Native WPF/.NET 8 · Windows 10/11 x64 · Portable · MIT · No telemetry

## Try it in three steps

1. **[Download the complete Windows ZIP](https://github.com/Earr22/agent-island/releases/download/v0.13.0/Agent-Island-Native-0.13.0-win-x64-self-contained.zip)** and its [SHA-256 checksum](https://github.com/Earr22/agent-island/releases/download/v0.13.0/Agent-Island-Native-0.13.0-win-x64-self-contained.zip.sha256). This is the recommended package; the .NET desktop runtime is included.
2. Verify the checksum and extract the **whole ZIP** into a writable folder. Keep the DLLs, runtime files, and tray icon alongside the executable.
3. Run `AgentIsland.Native.exe`. Move the pointer to the line at the top of the screen to open the island; click it for reset times and recent notices.

No installer or administrator access is required. Codex Desktop monitoring works from local session records; Claude Code permission handling requires the [hook setup below](#claude-code). Other agents need their integration or the local API—process detection alone does not provide full task status.

**Safety:** release builds are not code-signed, so Windows SmartScreen may show an “Unknown publisher” warning. Verify the checksum before running; you can also [build from source](#run-from-source).

Already have the .NET 8 Desktop Runtime (x64)? The [smaller framework-dependent ZIP](https://github.com/Earr22/agent-island/releases/download/v0.13.0/Agent-Island-Native-0.13.0-win-x64-framework-dependent.zip) and both checksums are available in [Releases](https://github.com/Earr22/agent-island/releases/latest).

## What it looks like in use

### Only the agents that are running now

Each running agent gets one line with its own icon: what it is doing, and what is left of its 5-hour and weekly limits. Close the agent and its line goes away. Whoever needs you comes first, then whoever is working. When Claude (through the bridge plugin) or Codex has several tasks at once, each gets its own line with how long it has been running and which one is waiting for you. Values come from each agent's own records, never from an estimate; an agent that keeps none locally says so.

![Running agents, a line for each parallel task, remaining limits and free memory](docs/images/quota.png)

### Know the moment a task is done

The pixel companion slides out holding the agent's icon, with the first words of the result; for Claude through the bridge plugin it also says how long the task took. Click it to jump to that agent's window; this does not guarantee the exact terminal tab.

![A finished-task notice from Claude](docs/images/notice.png)

### Answer Claude Code permission requests from the island

With the Claude Code permission hook configured, choose Allow or Deny in the panel and send the response back to Claude Code. **Codex approvals still need to be handled in Codex.**

![Agent Island with a simulated Claude Code permission request and Allow and Deny buttons](docs/images/decision.png)

### Click for the details

The panel adds when each limit starts over and keeps recent notices. Click one to open its app, right-click to remove it.

![The open panel with limits, reset times and recent notices](docs/images/work.png)

### Told without asking

- Once when a limit is down to 10%, with the time it starts over, and again when it is back.
- When memory is about to run out, with the programs that hold the most; click to open Task Manager. The open card also shows free memory, and the battery while unplugged.

Both are on by default and can be switched off in the tray menu.

### Light enough to forget

Measured on one Windows 10 PC with a 143 Hz display: about 20 MB of private memory at rest, against 226 MB for v0.12.2 with its notification helper, and animation at the display's own refresh rate. At rest the window draws nothing. The line's colour carries the state: the agent's colour while it works, amber when it needs you, grey when idle.

- A pixel companion has its own place on the card and acts out the first agent: it hops while work runs, claps when you are needed, and naps when idle. It moves only while you can see it.
- Top, bottom, left, right, or free placement, with edge snapping. Drag the open card anywhere, or the panel by its top grip.
- Optional Windows notification capture, off by default, read inside the app without a helper process.
- Steps aside for full-screen apps; notices still appear.

## Compatibility

| Tool | What is available | Setup |
| --- | --- | --- |
| Codex | Running/idle, visible task text, 5-hour and weekly limits | Automatic while Codex runs; optional lifecycle hooks |
| Claude Code | Hook-driven work events and permission decisions | Configure the Claude Code hooks |
| Claude in a VM, WSL or container | Tasks, notices, 5-hour and weekly limits | [Bridge plugin](#claude-in-a-vm-wsl-or-container) and a shared folder |
| Gemini, WorkBuddy, Cursor, Windsurf | Shown while running, with jump-back; no local limits to read | Automatic |
| OpenCode | Events through the example plugin | Install the example plugin |
| Other local agents | Events through the REST API | Send events through an integration or script |

See [Agent integrations](#agent-integrations) for setup. Agent Island is an independent community project, not affiliated with or endorsed by OpenAI, Anthropic, Google, Tencent, Cursor, OpenCode, or Microsoft. Agent icons identify those products and belong to their owners.

## Privacy at a glance

| Capability | Default | Storage / network behavior |
| --- | --- | --- |
| Windows notification capture | Off | When enabled, reads visible toast text locally |
| Remove captured notifications | Off | Must be enabled separately |
| Running agents | On | Reads process names, and the command line of `node` and `bun` processes, to tell agents apart; nothing is stored |
| Codex session monitoring | Only while Codex runs | Reads lifecycle events, prompt text, 5-hour and weekly quota/rate-limit fields locally; reasoning records are not parsed or displayed |
| Local event API | On | Binds to `127.0.0.1:17321`; browser cross-origin access is disabled |
| Telemetry / analytics | None | No usage analytics, tracking SDK, or cloud account |

The Codex prompt body is visible by default because it identifies the active task. Settings stay at `%APPDATA%\agent-island`. Read [PRIVACY.md](PRIVACY.md) for the complete data boundary.

Other local programs can read event/task text and submit decision responses through the API. Loopback-only access is not an authentication boundary.

## Upgrade from v0.12

Version 0.13.0 does one job. Todos and clipboard history are gone; an existing `todos.json` is left untouched in `%APPDATA%\agent-island`, and Windows has its own clipboard history (Win+V). Settings carry over. The notification helper script is no longer used.

## Upgrade from Electron

Version 0.12.0 rebuilds the application with native WPF and .NET 8. The released application no longer embeds Electron or Chromium. The previous Electron implementation remains in `src/` for reference and rollback.

Exit the Electron application before starting the native version; both use port 17321 and the same settings directory. If an old shortcut or startup entry still launches Electron, update it to the native executable. The native tray menu can configure startup. The previous [v0.11.3 release](https://github.com/Earr22/agent-island/releases/tag/v0.11.3) remains available for rollback; exit the native app first.

The native version removes Send to Notion and currently shows quota windows without the previous Credits/context tooltip fields. Notification capture does not suppress Windows toast banners; configure Windows notification settings if you want island-only reminders.

## Run from source

Install the .NET 8 SDK on Windows, then:

```powershell
git clone https://github.com/Earr22/agent-island.git
cd agent-island
.\native\build.ps1
.\dist\native\AgentIsland.Native.exe
```

Development and validation:

```powershell
.\dist\native\AgentIsland.Native.exe --self-test --output=artifacts/native-self-test
.\dist\native\AgentIsland.Native.exe --diagnose --output=artifacts/native-diagnostics
.\native\build.ps1 -SelfContained -OutputDirectory artifacts/native-self-contained
```

The default build is framework-dependent and writes to `dist/native/`. See [native/README.zh-CN.md](native/README.zh-CN.md) for details. Node.js and Electron are needed only for optional icon regeneration and the legacy implementation.

### Reproduce the public demo

The screenshots and animation are rendered from the real WPF visual tree using synthetic fixtures, not a desktop recording. The renderer does not start session monitoring, Windows notification capture, or an HTTP listener, and does not load normal settings.

With .NET 8 SDK and Python with Pillow installed:

```powershell
.\scripts\render-showcase.ps1
```

Pass `-Dotnet` or `-Python` to select an existing runtime. MP4 encoding is optional: install `imageio-ffmpeg` in your chosen Python environment or pass `-Ffmpeg` with an existing encoder. Temporary frames and synthetic data stay in ignored `artifacts/`; only the reviewed media under `docs/images/` is public. Do not publish diagnostic logs or real session captures.

## Send an event in 30 seconds

With Agent Island running:

```powershell
.\scripts\agent-island.ps1 -Source codex -Type progress -Title "Checking the project" -Message "7 of 10 checks complete" -Progress 70
```

Or send JSON to the loopback API:

```http
POST http://127.0.0.1:17321/v1/events
Content-Type: application/json

{
  "source": "cursor",
  "type": "progress",
  "title": "Refactoring authentication",
  "message": "Running tests",
  "progress": 68,
  "taskId": "auth-refactor",
  "systemNotify": false
}
```

Supported event types are `working`, `progress`, `success`, `error`, `warning`, `notification`, and `decision`. The service keeps at most 60 recent events in memory and accepts request bodies up to 512 KB.

## Agent integrations

### Codex

Agent Island incrementally scans local Codex Desktop session files for lifecycle and quota records. `task_started` starts the work state and `task_complete` returns it to idle. Prompt text is used as the visible task label. `token_count` records provide the 5-hour and weekly quota windows and reset times. Reasoning records are ignored. The latest quota snapshot is also included in the loopback-only `/v1/state` response.

For lifecycle hooks, copy [`integrations/codex.hooks.example.json`](integrations/codex.hooks.example.json) to `~/.codex/hooks.json`, replace `PROJECT_PATH`, and trust it from Codex. Codex approval requests currently direct you back to Codex; Agent Island does not claim an approval it cannot send back.

### Claude Code

Merge the hooks from [`integrations/claude.settings.example.json`](integrations/claude.settings.example.json) into `~/.claude/settings.json` or a project `.claude/settings.json`. A `PermissionRequest` can wait for a decision in Agent Island and return the result to Claude Code.

#### Claude in a VM, WSL or container

There `127.0.0.1` is the guest, so the hooks above cannot reach the island. Install the bridge plugin in the guest instead and give it a folder both sides can open:

```bash
claude plugin marketplace add ./integrations/claude-code-bridge
claude plugin install agent-island-bridge@agent-island --config bridgeDir=/path/to/shared/folder
```

Then choose the same folder from the tray menu, **共享文件夹中的 Claude**. The island shows running tasks, announces each finished one, and displays Claude's 5-hour and weekly limits next to Codex's. The limits follow Claude's own responses: they move while Claude works and read 已重置 (reset) once a window's reset time has passed. Permission requests are announced but answered in Claude.

### OpenCode and other agents

Copy [`integrations/opencode-plugin.example.js`](integrations/opencode-plugin.example.js) to your OpenCode plugin directory. Any local tool that can make an HTTP request can use the same API; see [`scripts/agent-island.ps1`](scripts/agent-island.ps1) for a minimal client.

## Roadmap

- Easier one-click integration setup.
- More explicit per-source privacy controls.
- Signed Windows releases when sustainable.
- Richer multi-agent timelines and decision routing.

Ideas and real-world integration reports are welcome in [Discussions](https://github.com/Earr22/agent-island/discussions).

## Contributing and security

Read [CONTRIBUTING.md](CONTRIBUTING.md) before opening a pull request. Please report vulnerabilities privately through [GitHub Security Advisories](https://github.com/Earr22/agent-island/security/advisories/new), not through a public issue.

## License

[MIT](LICENSE). Third-party runtime notices are described in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
