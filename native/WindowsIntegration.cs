using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace AgentIsland;

static class Win32
{
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Box { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public Box Bounds, Work; public int Flags; }
    public delegate void WinEvent(IntPtr hook, uint kind, IntPtr window, int target, int child, uint thread, uint time);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr window, int index, int value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window, int fallback);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point, int fallback);
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEvent callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr minimum, IntPtr maximum);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();

    static Rect Bounds(IntPtr monitor) { var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() }; GetMonitorInfoW(monitor, ref info); var b = info.Bounds; return new(b.Left, b.Top, Math.Max(1, b.Right - b.Left), Math.Max(1, b.Bottom - b.Top)); }
    public static Rect MonitorOf(IntPtr window) => Bounds(MonitorFromWindow(window, 1));
    public static Rect MonitorAt(double x, double y) => Bounds(MonitorFromPoint(new Point { X = (int)x, Y = (int)y }, 2));
    // A film, a game or a presentation has the screen to itself.
    public static bool FullScreen => SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4;
    public static void KeepOnTop(IntPtr window) => SetWindowPos(window, new IntPtr(-1), 0, 0, 0, 0, 0x13); // no size, move or activation
    public static void FreeMemory(bool pages)
    {
        GC.Collect(2, GCCollectionMode.Aggressive, true, true);
        if (pages) SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
    }
    public static bool Activate(Target target)
    {
        if (!string.IsNullOrWhiteSpace(target.Url)) { Process.Start(new ProcessStartInfo(target.Url) { UseShellExecute = true }); return true; }
        // The names are in order of preference.
        foreach (var name in target.ProcessNames)
        {
            var processes = Process.GetProcessesByName(name);
            try
            {
                foreach (var p in processes)
                {
                    try
                    {
                        var h = p.MainWindowHandle; if (h == IntPtr.Zero) continue;
                        if (IsIconic(h)) ShowWindowAsync(h, 9);
                        var fg = GetWindowThreadProcessId(GetForegroundWindow(), out _); var self = GetCurrentThreadId();
                        if (fg != self && fg > 0) AttachThreadInput(self, fg, true);
                        try { SetForegroundWindow(h); } finally { if (fg != self && fg > 0) AttachThreadInput(self, fg, false); }
                        if (GetForegroundWindow() == h) return true;
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                }
            }
            finally { foreach (var process in processes) process.Dispose(); }
        }
        if (!string.IsNullOrWhiteSpace(target.AppUserModelId)) { Process.Start(new ProcessStartInfo("explorer.exe") { Arguments = "shell:AppsFolder\\" + target.AppUserModelId, UseShellExecute = true }); return true; }
        return false;
    }
}

// The notification area icon and its menu, without Windows Forms.
sealed class Tray : IDisposable
{
    const int Message = 0x8001;
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Data
    {
        public int Size; public IntPtr Window; public int Id, Flags, Callback; public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public int State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public int Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public int InfoFlags; public Guid Item; public IntPtr BalloonIcon;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIconW(int action, ref Data data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadImageW(IntPtr instance, string name, int type, int width, int height, int flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool AppendMenuW(IntPtr menu, int flags, IntPtr id, string? text);
    [DllImport("user32.dll")] static extern int TrackPopupMenuEx(IntPtr menu, int flags, int x, int y, IntPtr window, IntPtr area);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    readonly HwndSource source;
    readonly int restarted = RegisterWindowMessageW("TaskbarCreated");
    readonly Action click;
    readonly Func<IEnumerable<(string? Label, bool Checked, Action? Run)>> items;
    Data data;
    public Tray(string icon, string tip, Action click, Func<IEnumerable<(string? Label, bool Checked, Action? Run)>> items)
    {
        this.click = click; this.items = items;
        source = new(new HwndSourceParameters("Agent Island Tray") { Width = 0, Height = 0, WindowStyle = 0 });
        source.AddHook(Handle);
        data = new() { Size = Marshal.SizeOf<Data>(), Window = source.Handle, Id = 1, Flags = 7, Callback = Message, Tip = tip, Info = "", InfoTitle = "", Icon = LoadImageW(IntPtr.Zero, icon, 1, GetSystemMetrics(49), GetSystemMetrics(50), 0x10) };
        Shell_NotifyIconW(0, ref data);
    }
    IntPtr Handle(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message == restarted) Shell_NotifyIconW(0, ref data);
        if (message != Message) return IntPtr.Zero;
        if ((int)l == 0x0202) click();
        if ((int)l == 0x0205) Open();
        return IntPtr.Zero;
    }
    void Open()
    {
        var actions = new List<Action>(); var menu = CreatePopupMenu();
        foreach (var (label, on, run) in items())
        {
            if (run == null) { AppendMenuW(menu, 0x800, IntPtr.Zero, null); continue; }
            actions.Add(run); AppendMenuW(menu, on ? 8 : 0, new IntPtr(actions.Count), label);
        }
        Win32.GetCursorPos(out var p); SetForegroundWindow(source.Handle);
        var chosen = TrackPopupMenuEx(menu, 0x100 | 0x20 | 0x2, p.X, p.Y, source.Handle, IntPtr.Zero); // return the id, open upward
        DestroyMenu(menu);
        if (chosen > 0) actions[chosen - 1]();
    }
    public void Dispose() { Shell_NotifyIconW(2, ref data); DestroyIcon(data.Icon); source.Dispose(); }
}
