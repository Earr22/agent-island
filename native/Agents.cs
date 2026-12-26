using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace AgentIsland;

// What the island knows about each agent: how its processes look, which window to bring forward.
sealed record AgentKind(string Id, string Label, string Glyph, string Accent, string[] Processes, string? Script, string[] Focus);

static class AgentCatalog
{
    static readonly string[] Terminals = { "WindowsTerminal", "powershell", "pwsh", "cmd" };
    // Script matches the command line of an agent that runs inside node or bun.
    public static readonly AgentKind[] Kinds =
    {
        new("claude", "Claude", "CL", "#E08B6B", new[] { "claude" }, @"@anthropic-ai[\\/]claude-code|claude-code[\\/]cli", new[] { "claude", "WindowsTerminal", "powershell", "pwsh", "cmd" }),
        new("codex", "Codex", "CX", "#8FA6FF", new[] { "codex", "ChatGPT" }, @"@openai[\\/]codex", new[] { "ChatGPT", "codex" }),
        new("gemini", "Gemini", "GM", "#6AA5FF", new[] { "gemini" }, @"@google[\\/]gemini-cli|gemini-cli[\\/]", new[] { "gemini", "WindowsTerminal", "powershell", "pwsh", "cmd" }),
        new("workbuddy", "WorkBuddy", "WB", "#1FD6A8", new[] { "WorkBuddy" }, null, new[] { "WorkBuddy" }),
        new("cursor", "Cursor", "CU", "#C9D2E3", new[] { "Cursor" }, null, new[] { "Cursor" }),
        new("opencode", "OpenCode", "OC", "#C9D2E3", new[] { "opencode" }, @"opencode-ai[\\/]", new[] { "OpenCode", "WindowsTerminal", "powershell", "pwsh", "cmd" }),
        new("windsurf", "Windsurf", "WS", "#7FE0D0", new[] { "Windsurf" }, null, new[] { "Windsurf" }),
    };
    // Windows programs that hold a guest machine; its agents are reached through their window.
    public static readonly string[] Hosts = { "Cage" };
    public static AgentKind? Find(string id) => Array.Find(Kinds, k => k.Id == id);
    public static string Accent(string id) => Find(id)?.Accent ?? "#9FB2D8";
}

// One snapshot of the process table, without opening a handle to each process.
static unsafe class ProcessTable
{
    struct Entry { public int Size, Usage, Id; public IntPtr Heap; public int Module, Threads, Parent, Priority, Flags; public fixed char File[260]; }
    [StructLayout(LayoutKind.Sequential)] struct UnicodeString { public ushort Length, Maximum; public IntPtr Buffer; }
    [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(int flags, int id);
    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW")] static extern int First(IntPtr snapshot, Entry* entry);
    [DllImport("kernel32.dll", EntryPoint = "Process32NextW")] static extern int Next(IntPtr snapshot, Entry* entry);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int id);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr process, int kind, IntPtr data, int length, out int needed);
    static readonly Dictionary<int, string?> scripts = new();
    static readonly (string Name, string Key)[] names = AgentCatalog.Kinds.SelectMany(k => k.Processes.Select(p => (p, k.Id))).Concat(AgentCatalog.Hosts.Select(h => (h, h))).ToArray();

    // Agent id (or host name) to the ids of its processes.
    public static Dictionary<string, int[]> Agents()
    {
        var found = new Dictionary<string, int[]>(); var alive = new HashSet<int>();
        void Add(string key, int id) => found[key] = found.TryGetValue(key, out var ids) ? ids.Append(id).ToArray() : new[] { id };
        var snapshot = CreateToolhelp32Snapshot(2, 0);
        if (snapshot == new IntPtr(-1)) return found;
        try
        {
            Entry entry; entry.Size = sizeof(Entry);
            for (var more = First(snapshot, &entry); more != 0; more = Next(snapshot, &entry))
            {
                var name = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(entry.File);
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
                foreach (var (known, key) in names) if (name.Equals(known, StringComparison.OrdinalIgnoreCase)) Add(key, entry.Id);
                if (!name.Equals("node", StringComparison.OrdinalIgnoreCase) && !name.Equals("bun", StringComparison.OrdinalIgnoreCase)) continue;
                alive.Add(entry.Id);
                if (!scripts.TryGetValue(entry.Id, out var agent)) scripts[entry.Id] = agent = Script(CommandLine(entry.Id));
                if (agent != null) Add(agent, entry.Id);
            }
        }
        finally { CloseHandle(snapshot); }
        foreach (var gone in scripts.Keys.Where(id => !alive.Contains(id)).ToArray()) scripts.Remove(gone);
        return found;
    }
    public static string? Script(string command) => command.Length == 0 ? null : Array.Find(AgentCatalog.Kinds, k => k.Script != null && Regex.IsMatch(command, k.Script, RegexOptions.IgnoreCase))?.Id;
    static string CommandLine(int id)
    {
        var process = OpenProcess(0x1000, false, id);
        if (process == IntPtr.Zero) return "";
        try
        {
            NtQueryInformationProcess(process, 60, IntPtr.Zero, 0, out var size);
            if (size is <= 0 or > 65536) return "";
            var data = Marshal.AllocHGlobal(size);
            try
            {
                if (NtQueryInformationProcess(process, 60, data, size, out _) != 0) return "";
                var text = Marshal.PtrToStructure<UnicodeString>(data);
                return text.Buffer == IntPtr.Zero ? "" : Marshal.PtrToStringUni(text.Buffer, text.Length / 2) ?? "";
            }
            finally { Marshal.FreeHGlobal(data); }
        }
        finally { CloseHandle(process); }
    }
}
