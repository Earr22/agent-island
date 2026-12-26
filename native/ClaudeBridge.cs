using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace AgentIsland;

// Claude Code in a VM, WSL or container cannot reach the loopback API. The
// agent-island-bridge mod there writes state files to a shared folder instead:
// usage.json (plan limits) and session-<id>.json (one session's task state).
sealed class ClaudeBridge : IDisposable
{
    sealed class Session
    {
        public long Stamp;
        public DateTime Written;
        public string Project = "", Prompt = "", Status = "idle", WaitingFor = "", TurnId = "", Reason = "", Answer = "";
        public string NotifiedTurn = "";
        public DateTime? WaitingSince, Since;
        public double Seconds;
        public bool WaitNotified;
        // The mod rewrites a busy file every 30 s; silence means its machine stopped.
        public bool Live(DateTime now) => now - Written < TimeSpan.FromSeconds(100);
    }
    static readonly TimeSpan Kept = TimeSpan.FromHours(12), WaitGrace = TimeSpan.FromSeconds(6);
    readonly Dictionary<string, Session> sessions = new();
    readonly string root;
    readonly CancellationTokenSource stop = new();
    Usage? usage;
    long usageStamp;
    bool started;
    string signature = "";
    // State, limits, and whether any session there is open.
    public event Action<TaskState, Usage?, bool>? Changed;
    public event Action<JsonObject>? Notified;
    public ClaudeBridge(string root) => this.root = root;
    readonly SemaphoreSlim signal = new(0);
    FileSystemWatcher? watcher;
    public void Start() => _ = Task.Run(async () =>
    {
        while (!stop.IsCancellationRequested)
        {
            try { Watch(); Poll(DateTime.UtcNow); } catch (Exception ex) { Diagnostics.Log("claude-bridge", ex.Message); }
            // Changes wake it; the clock is only for a wait or a heartbeat running out.
            var rest = sessions.Values.Any(s => s.Status is "busy" or "waiting") ? 5000 : 60000;
            try { await signal.WaitAsync(rest, stop.Token).ConfigureAwait(false); await Task.Delay(100, stop.Token).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
            while (signal.CurrentCount > 0) signal.Wait(0);
        }
        watcher?.Dispose();
    });
    void Watch()
    {
        if (watcher != null || !Directory.Exists(root)) return;
        watcher = new(root, "*.json") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
        void Wake() => signal.Release();
        watcher.Changed += (_, _) => Wake(); watcher.Created += (_, _) => Wake(); watcher.Renamed += (_, _) => Wake(); watcher.Deleted += (_, _) => Wake();
        watcher.Error += (_, _) => { watcher?.Dispose(); watcher = null; Wake(); };
        watcher.EnableRaisingEvents = true;
    }
    internal void Poll(DateTime now)
    {
        var folder = new DirectoryInfo(root);
        if (!folder.Exists) return;
        var recent = folder.EnumerateFiles("session-*.json").Where(f => now - f.LastWriteTimeUtc < Kept).ToDictionary(f => f.Name);
        foreach (var gone in sessions.Keys.Where(k => !recent.ContainsKey(k)).ToArray()) sessions.Remove(gone);
        foreach (var (name, file) in recent) ReadSession(name, file, now);
        ReadUsage(new FileInfo(Path.Combine(root, "usage.json")));
        started = true;
        foreach (var session in sessions.Values) Notify(session, now);
        Emit(now);
    }
    void ReadSession(string name, FileInfo file, DateTime now)
    {
        var known = sessions.TryGetValue(name, out var session);
        session ??= new();
        if (known && session.Stamp == file.LastWriteTimeUtc.Ticks) return;
        if (Load(file) is not { } p) return;
        session.Stamp = file.LastWriteTimeUtc.Ticks; session.Written = file.LastWriteTimeUtc;
        session.Project = p.Text("project"); session.Prompt = p.Text("prompt");
        var before = session.Status; session.Status = p.Text("status", "idle");
        // Seen beginning, or the length is unknown.
        if (session.Status is not ("busy" or "waiting")) session.Since = null; else if (started && before is not ("busy" or "waiting")) session.Since = now;
        session.WaitingFor = p.Text("waitingFor");
        var done = p["completed"];
        session.TurnId = done.Text("turnId"); session.Reason = done.Text("reason"); session.Answer = done.Text("answer"); session.Seconds = done.Number("durationMs") / 1000;
        if (session.Status != "waiting") { session.WaitingSince = null; session.WaitNotified = false; }
        else session.WaitingSince ??= now;
        // What finished before the island opened is history, not news.
        if (!started) { session.NotifiedTurn = session.TurnId; session.WaitNotified = session.Status == "waiting"; }
        sessions[name] = session;
    }
    void ReadUsage(FileInfo file)
    {
        if (!file.Exists || usageStamp == file.LastWriteTimeUtc.Ticks || Load(file) is not { } p) return;
        usageStamp = file.LastWriteTimeUtc.Ticks;
        var windows = new List<QuotaWindow>();
        foreach (var (id, name, minutes) in new[] { ("five_hour", "primary", 300), ("seven_day", "secondary", 10080) })
        {
            var w = (p["windows"] as JsonArray)?.FirstOrDefault(x => x.Text("id") == id);
            if (w?["usedPercent"] == null) continue;
            var used = Math.Clamp(w.Number("usedPercent"), 0, 100);
            double? resets = DateTimeOffset.TryParse(w.Text("resetsAt"), out var at) ? at.ToUnixTimeSeconds() : null;
            windows.Add(new(name, used, 100 - used, minutes, resets));
        }
        if (windows.Count > 0) usage = new("claude", "Claude", true, windows.ToArray(), p.Text("updatedAt", Json.Now), "claude-bridge");
    }
    static JsonNode? Load(FileInfo file)
    {
        try
        {
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return stream.Length > 64 * 1024 ? null : JsonNode.Parse(stream) as JsonObject;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return null; } // Read again on the next poll.
    }
    void Notify(Session s, DateTime now)
    {
        // Idle, not merely a finished turn: background agents may still be running.
        if (s.Status is "idle" or "ended" && s.TurnId.Length > 0 && s.TurnId != s.NotifiedTurn)
        {
            s.NotifiedTurn = s.TurnId;
            if (s.Reason != "aborted") Raise(s, s.Reason == "answer" ? "success" : "error", s.Reason == "answer" ? "任务完成" : "任务中断", s.Answer.Length > 0 ? s.Answer : s.Prompt);
        }
        if (s.WaitingSince is { } since && !s.WaitNotified && s.Live(now) && now - since >= WaitGrace)
        {
            s.WaitNotified = true;
            Raise(s, "warning", s.WaitingFor == "permission prompt" ? "等待授权" : "等待你回复", s.Prompt);
        }
    }
    void Raise(Session s, string type, string title, string message) => Notified?.Invoke(new JsonObject
    {
        ["source"] = "claude", ["type"] = type, ["title"] = title, ["taskId"] = "bridge:" + sessions.First(x => x.Value == s).Key,
        ["message"] = string.Join(" · ", new[] { s.Project, message }.Where(t => t.Length > 0)),
        ["context"] = new JsonObject { ["bridge"] = true, ["seconds"] = type == "warning" ? 0 : s.Seconds }
    });
    void Emit(DateTime now)
    {
        var live = sessions.Values.Where(s => s.Live(now)).OrderByDescending(s => s.Written).ToArray();
        var waiting = live.FirstOrDefault(s => s.Status == "waiting"); var busy = live.Where(s => s.Status == "busy").ToArray();
        var current = waiting ?? busy.FirstOrDefault();
        string About(Session s) => string.Join(" · ", new[] { s.Project, s.Prompt }.Where(t => t.Length > 0));
        // In an order that stays put: whoever waits, then the one at it longest.
        var tasks = live.Where(s => s.Status is "waiting" or "busy").OrderBy(s => s.Status == "waiting" ? 0 : 1).ThenBy(s => s.Since ?? DateTime.MinValue).ThenBy(s => s.Project, StringComparer.Ordinal)
            .Select(s => new TaskLine(sessions.First(x => x.Value == s).Key, s.Project, s.Prompt, s.Status == "waiting" ? "waiting" : "working", s.Since)).ToArray();
        var state = current == null ? new TaskState("idle", "空闲", "Claude 当前空闲", "当前没有活动任务")
            : waiting != null ? new TaskState("waiting", "等待处理", "Claude 等待处理", About(current), ActiveCount: busy.Length) { Tasks = tasks }
            : new TaskState("working", "工作中", $"Claude 正在处理 {busy.Length} 个任务", tasks.Length == 1 ? About(current) : "", ActiveCount: busy.Length) { Tasks = tasks };
        // Past its reset time a reading is known to be out of date; the next response brings a new one.
        var limits = usage == null ? null : usage with { Windows = usage.Windows.Select(w => w with { Reset = w.ResetsAt < new DateTimeOffset(now).ToUnixTimeSeconds() }).ToArray() };
        var open = live.Length > 0 && sessions.Values.Any(s => s.Status != "ended") || sessions.Values.Any(s => s.Status == "idle" && now - s.Written < TimeSpan.FromMinutes(10));
        var next = Json.Write(new { state, limits, open });
        if (signature == next) return;
        signature = next;
        Changed?.Invoke(state, limits, open);
    }
    public void Dispose() { stop.Cancel(); }
}
