using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Threading;

namespace AgentIsland;

// Windows notifications, read in this process through the WinRT interfaces directly:
// no helper process, and no projection assembly to load. An unpackaged app gets no
// change event from the listener, and asking it takes about 10 ms. So it first reads the
// commit counter of the store Windows keeps notifications in, and asks only when that moved.
unsafe sealed class NotificationMonitor : IDisposable
{
    static readonly Guid Statics = new("ff6123cf-4386-4aa3-b73d-b804e5b63b23"), AsyncInfo = new("00000036-0000-0000-c000-000000000046");
    [DllImport("combase.dll")] static extern int RoInitialize(int type);
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr name, in Guid iid, out IntPtr factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string text, int length, out IntPtr value);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr value);
    [DllImport("combase.dll")] static extern char* WindowsGetStringRawBuffer(IntPtr value, out int length);
    readonly ManualResetEvent stop = new(false);
    readonly Func<bool> remove;
    public event Action<string>? Access;
    public event Action<JsonObject>? Received;
    public NotificationMonitor(Func<bool> remove) => this.remove = remove;
    public void Start() => new Thread(Run, 256 * 1024) { IsBackground = true, Name = "notifications" }.Start();
    void Run()
    {
        try
        {
            RoInitialize(1);
            var name = Text("Windows.UI.Notifications.Management.UserNotificationListener");
            var factory = IntPtr.Zero;
            try { Check(RoGetActivationFactory(name, Statics, out factory)); } finally { WindowsDeleteString(name); }
            var listener = Pointer(factory, 6); Marshal.Release(factory);
            var access = Integer(listener, 7);
            if (access == 0) { var request = Pointer(listener, 6); if (Finish(request)) access = Integer(request, 8); Marshal.Release(request); }
            Access?.Invoke(access == 1 ? "Allowed" : access == 2 ? "Denied" : "Unspecified");
            if (access != 1) return;
            var seen = new HashSet<(uint, long)>(); var first = true; var failures = 0;
            var known = Commits(); var again = false; var quiet = 0;
            do
            {
                try { Look(listener, seen, first); first = false; failures = 0; }
                catch (COMException ex) { if (failures++ == 0) Diagnostics.Log("windows-notifications", ex.Message); }
                if (seen.Count > 4096) { seen.Clear(); first = true; }
            }
            while (Wait());
            bool Wait()
            {
                if (failures > 5) return !stop.WaitOne(60000);
                while (!stop.WaitOne(1000))
                {
                    var now = Commits(); var moved = now != known; known = now;
                    // Once more a second later, in case the commit was only the first half of a notification;
                    // every 30 s regardless; and every other second where the store cannot be read.
                    if (moved || again || ++quiet >= (now == 0 ? 2 : 30)) { again = moved; quiet = 0; return true; }
                }
                return false;
            }
            Marshal.Release(listener);
        }
        catch (Exception ex) { Access?.Invoke("Unavailable"); Diagnostics.Log("windows-notifications", ex.Message); }
    }
    static readonly string Store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Notifications", "wpndatabase.db-shm");
    // The head of SQLite's shared index: a change counter, the last frame and its checksum.
    static long Commits()
    {
        try
        {
            using var file = new FileStream(Store, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            Span<byte> head = stackalloc byte[48]; if (file.ReadAtLeast(head, 48, false) < 48) return 0;
            return (uint)HashCode.Combine(BitConverter.ToInt64(head[8..]), BitConverter.ToInt64(head[16..]), BitConverter.ToInt64(head[24..]), BitConverter.ToInt64(head[32..])) + 1L; // never 0, which means unreadable
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }
    void Look(IntPtr listener, HashSet<(uint, long)> seen, bool first)
    {
        IntPtr request; Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(listener, 10))(listener, 1, &request)); // Toast
        try
        {
            if (!Finish(request)) return;
            var list = Pointer(request, 8);
            try
            {
                var count = Integer(list, 7);
                for (uint i = 0; i < count; i++)
                {
                    var item = At(list, i);
                    try
                    {
                        var id = (uint)Integer(item, 8); long created; Check(((delegate* unmanaged[Stdcall]<IntPtr, long*, int>)Slot(item, 9))(item, &created));
                        // What was there before the island opened is history, not news.
                        if (!seen.Add((id, created)) || first) continue;
                        Received?.Invoke(Read(item));
                        if (remove()) ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Slot(listener, 13))(listener, id);
                    }
                    finally { Marshal.Release(item); }
                }
            }
            finally { Marshal.Release(list); }
        }
        finally { Marshal.Release(request); }
    }
    static JsonObject Read(IntPtr item)
    {
        string app = "Windows", model = ""; var texts = new List<string>();
        try
        {
            var info = Pointer(item, 7);
            try
            {
                model = String(info, 7);
                var display = Pointer(info, 8); try { if (String(display, 6) is { Length: > 0 } label) app = label; } finally { Marshal.Release(display); }
            }
            finally { Marshal.Release(info); }
        }
        catch (Exception ex) when (ex is COMException or NullReferenceException) { } // Some desktop apps have no registered identity.
        var notification = Pointer(item, 6); var visual = Pointer(notification, 8); Marshal.Release(notification);
        var template = Text("ToastGeneric"); IntPtr binding;
        var found = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Slot(visual, 9))(visual, template, &binding);
        WindowsDeleteString(template); Marshal.Release(visual);
        if (found >= 0 && binding != IntPtr.Zero)
        {
            var lines = Pointer(binding, 11); Marshal.Release(binding);
            var count = Integer(lines, 7);
            for (uint i = 0; i < count; i++) { var line = At(lines, i); if (String(line, 6) is { Length: > 0 } text && !string.IsNullOrWhiteSpace(text)) texts.Add(text); Marshal.Release(line); }
            Marshal.Release(lines);
        }
        return new JsonObject
        {
            ["source"] = "system", ["sourceLabel"] = app, ["title"] = texts.Count > 0 ? texts[0] : app + " 通知", ["message"] = string.Join(" · ", texts.GetRange(Math.Min(1, texts.Count), Math.Max(0, texts.Count - 1))),
            ["context"] = new JsonObject { ["capturedFromWindows"] = true, ["appUserModelId"] = model }
        };
    }
    bool Finish(IntPtr operation)
    {
        Check(Marshal.QueryInterface(operation, in AsyncInfo, out var info));
        try { int status; while ((status = Integer(info, 7)) == 0) if (stop.WaitOne(15)) return false; return status == 1; }
        finally { Marshal.Release(info); }
    }
    static void* Slot(IntPtr target, int index) => (*(void***)target)[index];
    static void Check(int result) { if (result < 0) throw new COMException("WinRT call failed", result); }
    static IntPtr Pointer(IntPtr target, int slot) { IntPtr value; Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(target, slot))(target, &value)); return value != IntPtr.Zero ? value : throw new COMException("Empty WinRT result", -2147467261); }
    static int Integer(IntPtr target, int slot) { int value; Check(((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Slot(target, slot))(target, &value)); return value; }
    static IntPtr At(IntPtr list, uint index) { IntPtr value; Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(list, 6))(list, index, &value)); return value; }
    static string String(IntPtr target, int slot)
    {
        IntPtr value; Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(target, slot))(target, &value));
        try { var text = WindowsGetStringRawBuffer(value, out var length); return new string(text, 0, length); } finally { WindowsDeleteString(value); }
    }
    static IntPtr Text(string text) { Check(WindowsCreateString(text, text.Length, out var value)); return value; }
    public void Dispose() => stop.Set();
}
