using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace AgentIsland;

sealed class Backend : IDisposable
{
    readonly object gate = new();
    readonly CancellationTokenSource stop = new();
    readonly SemaphoreSlim rescan = new(0);
    readonly Dictionary<string, (TaskState State, DateTime At)> hookStates = new();
    readonly Dictionary<string, bool> parentTasks = new();
    readonly Dictionary<string, int> childTasks = new();
    readonly Dictionary<string, Decision> decisions = new();
    readonly Dictionary<string, DateTime> focused = new();
    readonly List<IslandEvent> history = new();
    static readonly TaskState Idle = new("idle", "空闲", "", "");
    Dictionary<string, int[]> running = new();
    SessionMonitor? sessions;
    ClaudeBridge? bridge;
    NotificationMonitor? notifications;
    TaskState codexState = Idle, claudeState = Idle;
    Usage? codexUsage, claudeUsage;
    bool claudeOpen, fixtures;
    public string NotificationAccess { get; private set; } = "未启动";
    public readonly Settings Settings;
    public readonly string DataPath;
    public LocalApi Api { get; }
    public event Action? Changed;
    public event Action<IslandEvent>? Published;
    public Backend(string dataPath, Settings settings) { DataPath = dataPath; Settings = settings; Api = new(this); }
    public void Start(bool diagnostic, bool startApi = true)
    {
        if (startApi) Api.Start(Settings.Port);
        if (diagnostic)
        {
            fixtures = true; running = new() { ["codex"] = Array.Empty<int>(), ["claude"] = Array.Empty<int>() };
            codexState = new("working", "工作中", "验证发布包", "整理测试用例，检查发布包", "demo-turn", "demo-session", 1) { Tasks = new TaskLine[] { new("demo-session", "", "整理测试用例，检查发布包", "working", DateTime.UtcNow.AddMinutes(-4)) } };
            codexUsage = Sample("codex", "Codex", 23, 37); claudeUsage = Sample("claude", "Claude", 58, 12);
            return;
        }
        StartBridge();
        if (Settings.CaptureWindowsNotifications) StartNotifications();
        _ = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try { Scan(ProcessTable.Agents()); WatchMemory(Computer.Read(), DateTime.UtcNow); WatchLimits(DateTime.UtcNow); } catch (Exception ex) { Diagnostics.Log("process-monitor", ex.Message); }
                try { await rescan.WaitAsync(10000, stop.Token).ConfigureAwait(false); await Task.Delay(250, stop.Token).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
                while (rescan.CurrentCount > 0) rescan.Wait(0);
            }
        });
    }
    // --- said unasked: memory or a limit is about to run out, or a limit is back -------------
    DateTime lowSince, lowTold;
    bool lowKnown;
    internal void WatchMemory(Machine machine, DateTime now)
    {
        if (!machine.Low) { lowSince = default; if (machine.Recovered) lowKnown = false; return; }
        if (lowSince == default) lowSince = now;
        // Once for each shortage that lasts, not for every dip, and at most every quarter of an hour.
        if (!Settings.WarnLowMemory || lowKnown || now - lowSince < TimeSpan.FromSeconds(20) || now - lowTold < TimeSpan.FromMinutes(15)) return;
        lowKnown = true; lowTold = now; var heaviest = Heaviest(2);
        Tell("system", "电脑", "warning", "内存快用完了", $"还剩 {machine.Free:0.0} GB" + (heaviest.Length > 0 ? "，占用最多：" + string.Join("、", heaviest.Select(h => $"{h.Name} {h.Size:0.0} GB")) : ""), "memory", new() { ["icon"] = "memory", ["url"] = "taskmgr.exe" });
    }
    // A limit that ran low, and when it starts over. What was low before the island opened is no news.
    readonly Dictionary<(string Agent, string Window), double> lowLimits = new();
    readonly HashSet<string> metered = new();
    internal void WatchLimits(DateTime now)
    {
        var unix = new DateTimeOffset(now).ToUnixTimeSeconds();
        foreach (var usage in Usage)
        {
            var first = metered.Add(usage.AgentId);
            foreach (var w in usage.Windows)
            {
                if (w.RemainingPercent > 10 || w.ResetsAt is not { } at || at <= unix) continue;
                var key = (usage.AgentId, w.Id); if (lowLimits.TryGetValue(key, out var known) && Math.Abs(known - at) < 1800) continue;
                lowLimits[key] = at; if (first || !Settings.WarnLowLimits) continue;
                Tell(usage.AgentId, usage.Label, "warning", $"{Span(w.Id)}额度只剩 {w.RemainingPercent:0}%", Meter.When(at) + " 恢复", $"limit:{key}", new() { ["window"] = w.Id, ["island"] = true });
            }
        }
        foreach (var (key, at) in lowLimits.Where(x => x.Value <= unix).ToArray())
        {
            lowLimits.Remove(key); if (!Settings.WarnLowLimits || unix - at > 3600) continue;
            Tell(key.Agent, AgentCatalog.Find(key.Agent)?.Label ?? key.Agent, "success", $"{Span(key.Window)}额度已恢复", "可以继续用了", $"limit:{key}", new() { ["window"] = "", ["island"] = true });
        }
        static string Span(string window) => window == "secondary" ? "本周" : "5 小时";
    }
    void Tell(string source, string label, string type, string title, string message, string task, JsonObject context) =>
        Publish(new JsonObject { ["source"] = source, ["sourceLabel"] = label, ["type"] = type, ["title"] = title, ["message"] = message, ["taskId"] = task, ["context"] = context });
    public Machine Machine => fixtures ? new(1.6, 15.8, 6.4, 82, true) : Computer.Read();
    public Load[] Heaviest(int count) => fixtures ? new Load[] { new("Edge", 3.2), new("微信", 1.1) }.Take(count).ToArray() : Computer.Heaviest(count);
    // Fixtures for the pictures and checks: several conversations of one agent at once.
    internal void Pretend(params TaskLine[] tasks)
    {
        claudeState = tasks.Length == 0 ? Idle : new(tasks.Any(t => t.Status == "waiting") ? "waiting" : "working", "", "", tasks[0].Text, ActiveCount: tasks.Length) { Tasks = tasks };
        hookStates.Remove("claude"); Changed?.Invoke();
    }
    internal void Limit(string agent, double used, DateTime resets)
    {
        var next = new Usage(agent, "Codex", true, new[] { new QuotaWindow("primary", used, 100 - used, 300, new DateTimeOffset(resets).ToUnixTimeSeconds()) }, Json.Now); if (agent == "codex") codexUsage = next; else claudeUsage = next;
    }
    static Usage Sample(string id, string label, double five, double week) => new(id, label, true, new[]
    {
        new QuotaWindow("primary", five, 100 - five, 300, DateTimeOffset.UtcNow.AddHours(3).ToUnixTimeSeconds()),
        new QuotaWindow("secondary", week, 100 - week, 10080, DateTimeOffset.UtcNow.AddDays(2).ToUnixTimeSeconds())
    }, Json.Now);
    // The person switched windows, or is about to look: an agent may have come or gone.
    public void Refresh() { if (rescan.CurrentCount == 0) rescan.Release(); }
    public void Focused(int process)
    {
        lock (gate) foreach (var (id, ids) in running) if (ids.Contains(process)) focused[id] = DateTime.UtcNow;
        Refresh();
    }
    internal void Scan(Dictionary<string, int[]> next)
    {
        lock (gate)
        {
            var same = running.Count == next.Count && running.All(x => next.TryGetValue(x.Key, out var ids) && ids.SequenceEqual(x.Value));
            if (same) return;
            running = next;
            if (fixtures) { }
            else if (next.ContainsKey("codex")) WatchCodex();
            else { sessions?.Dispose(); sessions = null; codexState = Idle; codexUsage = null; hookStates.Remove("codex"); }
        }
        Changed?.Invoke();
    }
    // Codex's session files are read only while Codex runs.
    void WatchCodex()
    {
        if (sessions != null) return;
        var home = Environment.GetEnvironmentVariable("CODEX_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        var next = sessions = new(Path.Combine(home, "sessions"));
        next.Changed += (state, u) =>
        {
            lock (gate)
            {
                if (sessions != next) return;
                if (codexState.TaskId != state.TaskId || codexState.Status != state.Status) hookStates.Remove("codex");
                codexState = state; if (u != null) codexUsage = u;
            }
            Changed?.Invoke();
        };
        next.Start();
    }
    // Also called when the tray changes the folder; an empty one turns the bridge off.
    public void StartBridge()
    {
        bridge?.Dispose(); bridge = null;
        lock (gate) { claudeOpen = false; claudeUsage = null; claudeState = Idle; }
        if (Settings.ClaudeBridgeDirectory.Length > 0)
        {
            var next = bridge = new(Environment.ExpandEnvironmentVariables(Settings.ClaudeBridgeDirectory));
            next.Changed += (state, u, open) => { lock (gate) { if (bridge != next) return; claudeState = state; claudeUsage = u; claudeOpen = open; } Changed?.Invoke(); };
            next.Notified += e => { if (bridge == next) Publish(e); };
            next.Start();
        }
        Changed?.Invoke();
    }
    bool Hosted => bridge != null && AgentCatalog.Hosts.Any(running.ContainsKey);
    // Only what is running now: a process, a live session in the shared folder, or an agent that is
    // reporting work through a hook. Whoever needs the person comes first, then whoever works,
    // then the one used last.
    public Agent[] Agents
    {
        get
        {
            lock (gate)
            {
                var list = new List<Agent>();
                foreach (var kind in AgentCatalog.Kinds)
                {
                    var ids = running.GetValueOrDefault(kind.Id); var remote = kind.Id == "claude" && (claudeOpen || Hosted);
                    var hook = Hook(kind.Id);
                    if (ids == null && !remote && hook == null) continue;
                    var state = kind.Id == "codex" && hook?.Status != "waiting" && sessions != null ? codexState : kind.Id == "claude" && (remote || fixtures && claudeState.Tasks.Length > 0) ? claudeState : hook ?? (kind.Id == "codex" ? codexState : Idle);
                    var focus = remote ? AgentCatalog.Hosts.Append("claude").ToArray() : kind.Focus;
                    if (remote && ids == null) ids = AgentCatalog.Hosts.SelectMany(h => running.GetValueOrDefault(h) ?? Array.Empty<int>()).ToArray();
                    list.Add(new(kind.Id, kind.Label, kind.Glyph, ids ?? Array.Empty<int>(), focus, state));
                }
                foreach (var id in hookStates.Keys.Where(id => AgentCatalog.Find(id) == null))
                    if (Hook(id) is { } state) list.Add(new(id, history.Find(e => e.Source == id)?.SourceLabel ?? id, "AI", Array.Empty<int>(), Array.Empty<string>(), state));
                return list.OrderBy(a => a.TaskState.Status switch { "waiting" => 0, "working" => 1, _ => 2 }).ThenByDescending(a => Last(a.Id)).ToArray();
            }
        }
    }
    DateTime Last(string id) => AgentCatalog.Hosts.Append(id).Where(k => k == id || id == "claude").Max(k => focused.GetValueOrDefault(k));
    TaskState? Hook(string id) => hookStates.TryGetValue(id, out var known) && known.State.Status != "idle" && DateTime.UtcNow - known.At < TimeSpan.FromMinutes(30) ? known.State : null;
    public Usage[] Usage { get { lock (gate) return new[] { codexUsage, claudeUsage }.OfType<Usage>().ToArray(); } }
    public Usage? UsageOf(string id) => Array.Find(Usage, u => u.AgentId == id);
    public IslandEvent[] History { get { lock (gate) return history.ToArray(); } }
    public Decision[] Pending { get { lock (gate) return decisions.Values.Where(d => d.Status == "pending").ToArray(); } }
    public object State => new { name = "Agent Island", version = "0.13.0-native", listening = Api.Port != 0, address = $"http://127.0.0.1:{Api.Port}", activeAgents = Agents, agentUsage = Usage, windowsNotifications = new { access = NotificationAccess }, pendingDecisions = Pending, latestEvent = History.FirstOrDefault() };
    public void SaveSettings() => Json.AtomicWrite(Path.Combine(DataPath, "settings.json"), Settings);
    static string[] AppHints(string app) => app switch
    {
        "ChatGPT" => new[] { "ChatGPT" }, "Microsoft Outlook" or "Outlook" => new[] { "OUTLOOK", "olk" },
        "Teams" or "Microsoft Teams" => new[] { "ms-teams", "Teams" }, "微信" => new[] { "Weixin", "WeChat" },
        "QQ" => new[] { "QQ" }, "Notion" => new[] { "Notion" }, _ => new[] { app, app.Replace(" ", "") }
    };
    public Target TargetOf(IslandEvent e) => new(
        e.Context.Bool("capturedFromWindows") ? AppHints(e.SourceLabel) : Agents.FirstOrDefault(a => a.Id == e.Source)?.FocusProcessNames ?? AgentCatalog.Find(e.Source)?.Focus ?? Array.Empty<string>(),
        AppUserModelId: e.Context.Text("appUserModelId"), Url: e.Context.Text("url") is { Length: > 0 } u ? u : null);
    // What is worth rereading: one line for each task, newest first.
    public IslandEvent[] Recent => History.Where(e => !e.Context.Bool("presenceOnly") && e.Type is not ("working" or "progress") && GetDecision(e.Id)?.Status != "pending").DistinctBy(e => e.TaskId.Length > 0 ? e.TaskId : e.Id).Take(20).ToArray();
    public IslandEvent Publish(JsonNode payload)
    {
        var e = Normalize(payload);
        lock (gate)
        {
            history.Insert(0, e); if (history.Count > 60) history.RemoveRange(60, history.Count - 60);
            if (e.Source != "system" && !e.Context.Bool("bridge") && !e.Context.Bool("island")) // Those two are not the agent speaking.
            {
                var hook = e.Context.Text("hookEventName");
                var status = e.Type is "working" or "progress" ? "working" : e.Type is "warning" or "decision" ? "waiting" : e.Type is "success" or "error" ? "idle" : "";
                if (hook == "SubagentStart") childTasks[e.Source] = childTasks.GetValueOrDefault(e.Source) + 1;
                else if (hook == "SubagentStop")
                {
                    childTasks[e.Source] = Math.Max(0, childTasks.GetValueOrDefault(e.Source) - 1);
                    status = parentTasks.GetValueOrDefault(e.Source) || childTasks.GetValueOrDefault(e.Source) > 0 ? "working" : "idle";
                }
                else if (status == "working") parentTasks[e.Source] = true;
                else if (status == "idle") { parentTasks[e.Source] = false; childTasks[e.Source] = 0; }
                if (status.Length > 0) hookStates[e.Source] = (new(status, status == "working" ? "工作中" : status == "waiting" ? "等待处理" : "空闲", e.Title, e.Message, e.TaskId), DateTime.UtcNow);
            }
        }
        Changed?.Invoke(); Published?.Invoke(e); return e;
    }
    static IslandEvent Normalize(JsonNode p)
    {
        var s = p.Text("source", "generic");
        var kind = AgentCatalog.Find(s);
        var type = p.Text("type", "notification");
        type = type switch { "running" or "started" or "thinking" => "working", "complete" or "completed" or "done" => "success", "failed" => "error", "approval" or "permission" => "decision", _ => type };
        var e = new IslandEvent { Id = p.Text("id", Guid.NewGuid().ToString()), Source = s, SourceLabel = p.Text("sourceLabel", kind?.Label ?? (s == "system" ? "Windows" : "Agent")), SourceGlyph = p.Text("sourceGlyph", kind?.Glyph ?? "AI"), Type = type, Title = p.Text("title", "通知"), Message = p.Text("message", p.Text("body")), Detail = p.Text("detail"), TaskId = p.Text("taskId", p.Text("task_id")), Silent = p.Bool("silent"), Context = p["context"]?.DeepClone() as JsonObject ?? new() };
        if (p["actions"] is JsonArray actions)
            foreach (var a in actions.Take(5)) e.Actions.Add(a is JsonValue ? new(a!.ToString(), a.ToString()) : new(a.Text("id", "choice"), a.Text("label", "选项"), a.Text("style", "secondary")));
        return e;
    }
    public void DeleteEvent(string id) { lock (gate) { var task = history.Find(e => e.Id == id)?.TaskId; history.RemoveAll(e => e.Id == id || !string.IsNullOrEmpty(task) && e.TaskId == task); } Changed?.Invoke(); }
    public void ClearEvents() { lock (gate) history.RemoveAll(e => GetDecision(e.Id)?.Status != "pending"); Changed?.Invoke(); }
    public Decision Ask(JsonNode payload)
    {
        var p = payload.DeepClone(); p["type"] = "decision";
        if (p["actions"] is not JsonArray { Count: > 0 }) p["actions"] = new JsonArray(new JsonObject { ["id"] = "allow", ["label"] = "允许" }, new JsonObject { ["id"] = "deny", ["label"] = "拒绝" });
        p["id"] ??= Guid.NewGuid().ToString();
        // Known before it is announced, so the card already has its buttons.
        var d = new Decision { Event = Normalize(p) };
        lock (gate) decisions[d.Id] = d;
        var e = Publish(p); d.Event.Timestamp = e.Timestamp;
        _ = Task.Run(async () => { try { await Task.Delay((int)Math.Clamp(payload.Number("timeoutMs", payload.Number("timeout_ms", 600000)), 5000, 900000), stop.Token); lock (gate) { if (d.Status != "pending") return; d.Status = "expired"; d.RespondedAt = Json.Now; d.Completion.TrySetResult(d); } Changed?.Invoke(); } catch (OperationCanceledException) { } });
        return d;
    }
    public Decision? GetDecision(string id) { lock (gate) return decisions.GetValueOrDefault(id); }
    public bool Respond(string id, string choice)
    {
        lock (gate)
        {
            var d = decisions.GetValueOrDefault(id); var action = d?.Event.Actions.Find(a => a.Id == choice);
            if (d == null || d.Status != "pending" || action == null) return false;
            d.Choice = action.Id; d.Label = action.Label; d.Status = "answered"; d.RespondedAt = Json.Now; d.Completion.TrySetResult(d);
            parentTasks[d.Event.Source] = choice == "allow";
            hookStates[d.Event.Source] = (new(choice == "allow" ? "working" : "idle", choice == "allow" ? "工作中" : "空闲", d.Event.Title, d.Event.Message), DateTime.UtcNow);
        }
        Changed?.Invoke(); return true;
    }
    public JsonNode Hook(JsonNode p, string source)
    {
        var name = p.Text("hook_event_name", p.Text("type", "Notification"));
        var presence = name == "SessionStart";
        var type = name switch { "PermissionRequest" or "approval-requested" => source == "claude" ? "decision" : "warning", "UserPromptSubmit" or "SubagentStart" or "TaskCreated" => "working", "Stop" or "SubagentStop" or "TaskCompleted" or "agent-turn-complete" or "SessionStart" => "success", "StopFailure" or "PostToolUseFailure" => "error", _ => "notification" };
        if (name == "Notification") type = p.Text("notification_type") switch { "permission_prompt" or "agent_needs_input" or "elicitation_dialog" => "warning", "agent_completed" => "success", _ => type };
        var title = type switch { "decision" => p.Text("tool_name", "工具") + " 需要授权", "warning" => "等待你处理", "success" when name is "Stop" or "agent-turn-complete" or "agent_completed" => "任务完成", "error" when name == "StopFailure" => "任务中断", "working" => "工作中", _ => name };
        return new JsonObject { ["source"] = source, ["type"] = type, ["taskId"] = p.Text("session_id", p.Text("thread-id", p.Text("thread_id"))), ["title"] = title, ["message"] = p.Text("prompt", p.Text("last_assistant_message", p.Text("last-assistant-message", p.Text("message", p["tool_input"]?.ToJsonString() ?? "")))), ["silent"] = presence || type == "working", ["context"] = new JsonObject { ["hookEventName"] = name, ["presenceOnly"] = presence, ["cwd"] = p.Text("cwd") } };
    }
    public void StartNotifications()
    {
        if (notifications != null) return;
        var next = notifications = new(() => Settings.DismissCapturedNotifications);
        next.Access += access => { NotificationAccess = access; Changed?.Invoke(); };
        next.Received += e => { if (notifications == next) Publish(e); };
        next.Start();
    }
    public void StopNotifications() { notifications?.Dispose(); notifications = null; NotificationAccess = "未启动"; }
    public void Dispose() { stop.Cancel(); Api.Dispose(); sessions?.Dispose(); bridge?.Dispose(); StopNotifications(); }
}
