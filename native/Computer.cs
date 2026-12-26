using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace AgentIsland;

// What the computer itself has left, in GB. Commit is what programs may still ask Windows for;
// when it runs out they fail, even with some memory free.
sealed record Machine(double Free, double Total, double Commit, int? Battery, bool PluggedIn)
{
    public bool Low => Free < .5 || Commit < 1;
    public bool Recovered => Free > 1.2 && Commit > 2;
}
sealed record Load(string Name, double Size);

static class Computer
{
    [StructLayout(LayoutKind.Sequential)] struct Memory { public int Size, Used; public ulong Total, Free, CommitLimit, CommitFree, Virtual, VirtualFree, Extended; }
    [StructLayout(LayoutKind.Sequential)] struct Power { public byte Line, Flag, Percent, Saver; public int Left, Full; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory memory);
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out Power power);
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int kind, IntPtr data, int size, out int needed);

    const double GB = 1024.0 * 1024 * 1024;
    public static Machine Read()
    {
        var memory = new Memory { Size = Marshal.SizeOf<Memory>() }; GlobalMemoryStatusEx(ref memory);
        var known = GetSystemPowerStatus(out var power);
        // 128: no battery, 255: unknown. Without either, treat the computer as plugged in.
        int? battery = known && (power.Flag & 128) == 0 && power.Percent <= 100 ? power.Percent : null;
        return new(memory.Free / GB, memory.Total / GB, memory.CommitFree / GB, battery, battery == null || power.Line == 1);
    }

    // Who holds the most memory, one entry for a program however many processes it has: the
    // private working set, the number Task Manager shows. One system call for all of them.
    public static Load[] Heaviest(int count)
    {
        var size = 1 << 19;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var data = Marshal.AllocHGlobal(size);
            try
            {
                var status = NtQuerySystemInformation(5, data, size, out var needed);
                if (status == unchecked((int)0xC0000004)) { size = Math.Max(size * 2, needed + 65536); continue; }
                if (status != 0) break;
                var sizes = new Dictionary<string, double>();
                for (var entry = data; ; )
                {
                    var next = Marshal.ReadInt32(entry); var length = (ushort)Marshal.ReadInt16(entry, 56); var name = Marshal.ReadIntPtr(entry, 64);
                    if (length > 0 && name != IntPtr.Zero && Label(Marshal.PtrToStringUni(name, length / 2)) is { } label) sizes[label] = sizes.GetValueOrDefault(label) + Marshal.ReadInt64(entry, 8) / GB;
                    if (next == 0) break; entry += next;
                }
                // A guest machine counts towards the program that runs it.
                if (sizes.Keys.FirstOrDefault(k => AgentCatalog.Hosts.Contains(k, StringComparer.OrdinalIgnoreCase)) is { } host && sizes.Remove(Guest, out var guest)) { sizes.Remove(host, out var own); sizes[AgentCatalog.Hosts.First(h => h.Equals(host, StringComparison.OrdinalIgnoreCase))] = own + guest; }
                return sizes.OrderByDescending(x => x.Value).Take(count).Select(x => new Load(x.Key, x.Value)).ToArray();
            }
            finally { Marshal.FreeHGlobal(data); }
        }
        return Array.Empty<Load>();
    }
    const string Guest = "虚拟机";
    static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["msedge"] = "Edge", ["msedgewebview2"] = "WebView2", ["chrome"] = "Chrome", ["firefox"] = "Firefox", ["Code"] = "VS Code", ["explorer"] = "资源管理器",
        ["Weixin"] = "微信", ["WeChat"] = "微信", ["WeChatAppEx"] = "微信", ["wps"] = "WPS", ["wpp"] = "WPS", ["et"] = "WPS", ["wpscloudsvr"] = "WPS",
        ["WINWORD"] = "Word", ["EXCEL"] = "Excel", ["POWERPNT"] = "PowerPoint", ["MsMpEng"] = "Windows 安全中心", ["dwm"] = "桌面窗口管理器",
    };
    // Null for what is not a program: the kernel and its compressed pages.
    public static string? Label(string process)
    {
        var name = process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? process[..^4] : process;
        if (name is "System" or "Registry" or "Secure System" or "Memory Compression" or "Idle") return null;
        if (name.StartsWith("vmmem", StringComparison.OrdinalIgnoreCase) || name.StartsWith("qemu-", StringComparison.OrdinalIgnoreCase)) return Guest;
        return Names.GetValueOrDefault(name) ?? name;
    }
}
