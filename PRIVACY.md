# Privacy

Agent Island is designed as a local-first desktop utility. It has no account system, telemetry, analytics SDK, advertising SDK, or built-in cloud sync.

## Data processed locally

### Running agents

To show only agents that are running, Agent Island reads the names of running processes every few seconds, and the command line of `node` and `bun` processes, which is where command-line agents run. It uses them to pick an icon and does not store or log them.

### Memory and power

Agent Island reads free memory every few seconds to warn before it runs out. While a card is open, and for that warning, it also reads the memory use of running programs by name, and the battery level. These values are shown, not logged. A low-memory notice, with the names of the two largest programs, stays in the recent list until you clear it or exit.

### Codex sessions

While Codex is running, Agent Island reads lifecycle records needed to determine whether a task is working or idle. It also reads the current prompt text so the task can be identified in the visible UI. Prompt text is visible by default.

For the quota display, the native application parses local Codex `token_count` records containing the primary and secondary rate-limit windows, usage, remaining percentage, reset time, and record timestamp. These fields are displayed locally and held in process memory. Session files are scanned for relevant records; reasoning records are not parsed or displayed. Agent Island does not upload session or quota data. The previous Electron version also displayed optional Credits, plan, and context-window fields; the native version currently does not.

### Claude through a shared folder

Off by default. When you install the `agent-island-bridge` plugin and choose its folder in the tray menu, the plugin writes to that folder, for each Claude Code session: its id, project folder name, status, the first 120 characters of the latest prompt and the first 160 of the latest answer, plus the account's 5-hour and weekly limits. Agent Island only reads these files. Anyone who can open the folder can read them, so do not choose a synced or public one. Session files older than two days are removed when a new session starts.

### Windows notifications

Windows notification capture is disabled by default. If explicitly enabled, Agent Island can read visible notification fields supplied by the Windows notification API. Removing a captured notification from Windows Notification Center is a separate setting and is also disabled by default.

### Settings

Version 0.13.0 has no todos or clipboard history; a `todos.json` from an earlier version is left where it is and not read. The native and previous Electron versions share `%APPDATA%\agent-island\settings.json`. Previously saved feature choices are preserved during migration. Notification capture and removal are off for a fresh installation.

### Local API

The HTTP API binds only to `127.0.0.1:17321` by default; it is not exposed to the LAN. Event and decision history is held in process memory. `/v1/state` includes agent task labels, the latest quota snapshot, pending decisions, and the latest event; `/v1/history` exposes recent event text and supplied metadata. Browser requests with an Origin header are rejected. There is no local authentication token: other programs on the computer may call a loopback service and read this data or submit events and decision responses.

### Diagnostics

Error logs are written locally under `%LOCALAPPDATA%\AgentIslandNative\diagnostics` unless an output path is supplied. Errors can include local paths, so sanitize logs before sharing. `--self-test` and `--diagnose` use isolated test data and random local ports; diagnostic screenshots use synthetic task/quota fixtures without scanning real Codex sessions, processes or notifications. Reports remain local until explicitly shared.

`--render-showcase` renders the native visual tree with synthetic task, quota, and permission-request fixtures in a fresh isolated data folder. It does not capture the desktop, read normal settings, start session/process monitoring, access Windows notifications, or open an HTTP listener. Public demonstration assets are explicitly labeled as simulated data. Temporary frames, reports, and logs remain in the ignored `artifacts/` directory when using the supplied rendering script.

## User-triggered outbound actions

The native version removes Send to Notion. Clicking a task can focus its application, launch a Windows application, or open a URL supplied by a local integration. Opening a URL uses the default browser and may contact that destination. The project has no automatic remote content upload.

Agent Island does not otherwise send project, prompt, or notification content to a remote service.

## Reports

If you find behavior that does not match this policy, open a public bug report only if it contains no sensitive data. Report security or privacy vulnerabilities privately through [GitHub Security Advisories](https://github.com/Earr22/agent-island/security/advisories/new).
