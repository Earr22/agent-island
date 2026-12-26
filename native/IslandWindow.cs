using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace AgentIsland;

// One dark shape that is a thin line at rest and grows into a card. Nothing here runs on
// a timer while it rests: the pointer, a file, a hook or a notification wakes it.
sealed partial class IslandWindow : Window
{
    const double CanvasWidth = 456, CanvasHeight = 440, CardWidth = 400, EdgeGap = 8;
    sealed class View
    {
        public required FrameworkElement Root;
        public readonly Spring Opacity = new() { Stiffness = 300, Damping = 36 }, Offset = new() { Stiffness = 340, Damping = 32 };
        public readonly TranslateTransform Move = new();
        public double Delay;
    }
    readonly Backend backend;
    readonly bool diagnostic;
    readonly Canvas canvas = new();
    readonly Canvas stage = new();
    readonly RectangleGeometry shape = new(), clip = new();
    readonly Path[] shadow;
    readonly Path body, tint;
    readonly Rectangle glow = new() { Width = 190, Height = 170, IsHitTestVisible = false };
    readonly Border hotZone = new() { Background = Paint.Brush("#01000000") };
    readonly View compact, hover, notice, workspace;
    readonly View[] views;
    readonly Spring x = new(), y = new(), width = new(56), height = new(4), radius = new(2), light = new(30), rest = new(1);
    readonly Spring[] outline;
    readonly DispatcherTimer leave = new(), settle = new(), foregroundChanged = new() { Interval = TimeSpan.FromMilliseconds(350) };
    readonly Tray? tray;
    readonly Win32.WinEvent foreground;
    IntPtr foregroundHook, hwnd;
    Rect targetRect;
    string mode = "";
    bool ticking, updateQueued, hiddenByUser, covered;
    TimeSpan lastFrame;
    DateTime noticeUntil;
    IslandEvent? noticeEvent;
    public string Mode => mode;
    public Rect VisibleRect => targetRect;
    string RestMode => backend.Settings.AutoHide ? "hidden" : "compact";
    bool Side => backend.Settings.Placement.Mode is "left" or "right";

    public IslandWindow(Backend backend, bool diagnostic, bool showcase = false)
    {
        this.backend = backend; this.diagnostic = diagnostic; this.showcase = showcase;
        if (showcase) Opacity = 0; // Render our visual tree only, never the user's desktop.
        Width = CanvasWidth; Height = CanvasHeight; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = Diagnostics.ManualUi; Topmost = true; ShowActivated = Diagnostics.ManualUi; Title = Diagnostics.ManualUi ? "Agent Island · Drag UI Test" : "Agent Island Native";
        FontFamily = Paint.Font; FontSize = 12; UseLayoutRounding = true; SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display); TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);

        // A soft edge from a few faint strokes: a blur effect would be redrawn in full on every frame.
        shadow = new[] { (13.0, "#0A000000"), (8.0, "#0F000000"), (4.0, "#18000000") }.Select(s => new Path { Data = shape, Stroke = Paint.Brush(s.Item2), StrokeThickness = s.Item1, IsHitTestVisible = false }).ToArray();
        body = new Path { Data = shape, Fill = Paint.Gradient("#15171C", "#0A0B0E"), Stroke = Paint.Gradient("#3DFFFFFF", "#12FFFFFF"), StrokeThickness = 1 };
        tint = new Path { Data = shape, IsHitTestVisible = false };
        stage.Width = CanvasWidth; stage.Height = CanvasHeight; stage.Clip = clip;
        stage.Children.Add(glow);
        BuildViews(out compact, out hover, out notice, out workspace);
        views = new[] { compact, hover, notice, workspace };
        foreach (var view in views) { view.Root.Opacity = 0; view.Root.IsHitTestVisible = false; view.Root.RenderTransform = view.Move; stage.Children.Add(view.Root); }
        foreach (var element in shadow.Prepend<UIElement>(hotZone).Concat(new UIElement[] { body, tint, stage })) canvas.Children.Add(element);
        Content = canvas; outline = new[] { x, y, width, height, radius, light };

        foreach (var surface in new UIElement[] { compact.Root, hover.Root, notice.Root, dragGrip })
        {
            surface.MouseLeftButtonDown += BeginDrag; surface.MouseMove += ContinueDrag; surface.MouseLeftButtonUp += EndDrag; surface.LostMouseCapture += (_, _) => CancelDrag();
        }
        hotZone.MouseEnter += (_, _) => Reveal(); compact.Root.MouseEnter += (_, _) => { if (mode == "compact") Reveal(); };
        MouseEnter += (_, _) => leave.Stop(); MouseLeave += (_, _) => RestSoon(320);
        Deactivated += (_, _) => { if (mode == "workspace" && !diagnostic && dragStart == null && snapPrompt == null) ChangeMode(RestMode); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape && mode == "workspace") ChangeMode(RestMode); };
        leave.Tick += (_, _) => { leave.Stop(); Rest(); }; glance.Tick += (_, _) => Glance();
        // Drop garbage soon after closing. Hand the pages back after a minute of rest, so that
        // opening again right away never waits for them.
        settle.Tick += (_, _) =>
        {
            settle.Stop(); if (mode != "hidden") return;
            var rested = settle.Interval > TimeSpan.FromSeconds(30); _ = Task.Run(() => Win32.FreeMemory(rested));
            if (!rested) { settle.Interval = TimeSpan.FromSeconds(60); settle.Start(); }
        };
        foregroundChanged.Tick += (_, _) => { foregroundChanged.Stop(); Cover(Win32.FullScreen); };
        foreground = (_, _, window, _, _, _, _) => { Win32.GetWindowThreadProcessId(window, out var process); backend.Focused((int)process); foregroundChanged.Stop(); foregroundChanged.Start(); };
        backend.Changed += QueueUpdate;
        backend.Published += e => Dispatcher.BeginInvoke(() => { if (!e.Silent && !diagnostic) Announce(e); });
        SourceInitialized += (_, _) => InitializeNative();
        IsVisibleChanged += (_, _) => { if (!IsVisible && snapPopup != null) ResolveSnap(false); };
        Loaded += (_, _) =>
        {
            // Lay every card out once, unseen, so the first real opening is as smooth as the rest.
            PositionWindow(); foreach (var card in new[] { "workspace", "hover", diagnostic ? "compact" : RestMode }) { ChangeMode(card, false, false); UpdateLayout(); }
            if (showcase) _ = RunShowcase(); else if (diagnostic && !Diagnostics.ManualUi) _ = RunDiagnostics();
        };
        Closed += (_, _) =>
        {
            if (snapPopup != null) snapPopup.IsOpen = false; StopTicking(); leave.Stop(); settle.Stop(); glance.Stop(); foregroundChanged.Stop();
            if (foregroundHook != IntPtr.Zero) Win32.UnhookWinEvent(foregroundHook); tray?.Dispose(); backend.Dispose();
        };
        if (!diagnostic) tray = new(System.IO.Path.Combine(AppContext.BaseDirectory, "tray-icon.ico"), "Agent Island", () => { hiddenByUser = false; if (!IsVisible) Show(); ChangeMode(mode == "workspace" ? RestMode : "workspace"); }, TrayItems);
    }
    void InitializeNative()
    {
        hwnd = new WindowInteropHelper(this).Handle;
        if (!Diagnostics.ManualUi) { var flags = Win32.GetWindowLong(hwnd, -20); Win32.SetWindowLong(hwnd, -20, (flags | 0x80) & ~0x40000); } // tool window, not app window
        HwndSource.FromHwnd(hwnd)?.AddHook((IntPtr h, int message, IntPtr w, IntPtr l, ref bool handled) => { if (message is 0x02E0 or 0x007E && dragStart == null) Dispatcher.BeginInvoke(PositionWindow); return IntPtr.Zero; });
        if (!diagnostic) foregroundHook = Win32.SetWinEventHook(3, 3, IntPtr.Zero, foreground, 0, 0, 2); // foreground changes, delivered to this thread
    }
    // Stay out of the way of a full-screen app; a notice may still appear over it.
    void Cover(bool full)
    {
        covered = full;
        if (hiddenByUser) return;
        if (full && mode is "hidden" or "compact" && IsVisible) Hide(); else if (!full && !IsVisible) Show();
    }

    // --- modes -----------------------------------------------------------------------
    void Reveal() { if (dragStart != null || snapPrompt != null) return; backend.Refresh(); ChangeMode("hover"); }
    void RestSoon(int milliseconds) { if (diagnostic) return; leave.Stop(); leave.Interval = TimeSpan.FromMilliseconds(Math.Max(50, milliseconds)); leave.Start(); }
    void Rest()
    {
        if (dragStart != null || snapPrompt != null || IsMouseOver) return;
        if (mode == "notice" && (noticeUntil - DateTime.UtcNow).TotalMilliseconds is > 0 and var left) { RestSoon((int)left); return; }
        if (mode is "hover" or "notice" || mode == "compact" && backend.Settings.AutoHide || mode == "workspace" && !IsActive && backend.Pending.Length == 0) ChangeMode(RestMode);
    }
    void Announce(IslandEvent e)
    {
        if (hiddenByUser) return;
        if (!IsVisible) Show();
        Win32.KeepOnTop(hwnd);
        if (e.Type == "decision") { ChangeMode("workspace", activate: false); return; }
        if (mode == "workspace" || dragStart != null || e.Type is "working" or "progress") return;
        noticeEvent = e; noticeUntil = DateTime.UtcNow.AddSeconds(e.Type is "warning" or "error" ? 10 : 6); FillNotice(e);
        ChangeMode("notice"); RestSoon((int)(noticeUntil - DateTime.UtcNow).TotalMilliseconds);
    }
    double natural; // what the open card would like to be, before the canvas limits it
    Size SizeOf(string next)
    {
        if (next == "hidden") return Side ? new(4, 56) : new(56, 4);
        var root = (next switch { "hover" => hover, "notice" => notice, "workspace" => workspace, _ => compact }).Root;
        // A layout pass, not a bare Measure: rows just added deep inside have to be counted.
        root.Width = next == "compact" ? double.NaN : CardWidth; root.Height = double.NaN; UpdateLayout();
        natural = root.DesiredSize.Height;
        if (next == "compact") return Side ? new(40, Math.Max(56, Math.Ceiling(root.DesiredSize.Height))) : new(Math.Max(56, Math.Ceiling(root.DesiredSize.Width)), 36);
        return new(CardWidth, Math.Clamp(Math.Ceiling(root.DesiredSize.Height), 44, CanvasHeight - 2 * EdgeGap));
    }
    public void ChangeMode(string next, bool animate = true, bool activate = true)
    {
        if (dragStart != null) return;
        var same = mode == next; mode = next; leave.Stop(); settle.Stop();
        if (!same && next != "hidden") UpdateViews();
        if (next is "hover" or "workspace") { if (!glance.IsEnabled) { Glance(); glance.Start(); } } else glance.Stop();
        var size = SizeOf(next); targetRect = RectangleFor(size.Width, size.Height, next == "hidden");
        if (!diagnostic && backend.Settings.Placement.Mode == "free") KeepOnScreen();
        x.Target = targetRect.X; y.Target = targetRect.Y; width.Target = size.Width; height.Target = size.Height;
        radius.Target = next switch { "hidden" => 2, "compact" => Math.Min(size.Width, size.Height) / 2, _ => 24 };
        rest.Target = next == "hidden" ? 1 : 0;
        light.Target = next == "workspace" ? 14 + workspaceStand.ActualHeight / 2 : size.Height / 2; // behind the companion
        // Opening has a little life in it; closing simply settles.
        foreach (var spring in outline) { spring.Stiffness = next is "hidden" or "compact" ? 420 : 330; spring.Damping = next is "hidden" or "compact" ? 41 : 29; }
        foreach (var view in views)
        {
            var on = view == (next switch { "compact" => compact, "hover" => hover, "notice" => notice, "workspace" => workspace, _ => null });
            if (on)
            {
                view.Root.Width = size.Width; view.Root.Height = size.Height; Canvas.SetLeft(view.Root, targetRect.X); Canvas.SetTop(view.Root, targetRect.Y);
                if (view.Opacity.Value < .02) { view.Offset.Value = backend.Settings.Placement.Mode == "bottom" ? 8 : -8; view.Delay = .045; }
            }
            view.Root.IsHitTestVisible = on; view.Opacity.Target = on ? 1 : 0; view.Offset.Target = 0;
            view.Opacity.Stiffness = on ? 300 : 900; view.Opacity.Damping = on ? 34 : 60;
        }
        PlaceHotZone(); UpdateLife();
        if (next == "hover" && !same && animate) hoverStand.Pet.Peek(); // a sleeping companion opens its eyes for a moment
        if (animate && (diagnostic || SystemParameters.ClientAreaAnimation)) StartTicking(); // the checks are about the motion, whatever this computer prefers
        else SnapMotion();
        if (next == "workspace" && !same && activate && !diagnostic) { Activate(); Focus(); }
        if (next == "hidden" && !diagnostic) { settle.Interval = TimeSpan.FromSeconds(2.5); settle.Start(); }
        if (next is "hidden" or "compact" && covered && !hiddenByUser) Hide();
    }
    void PlaceHotZone()
    {
        hotZone.Visibility = mode == "hidden" ? Visibility.Visible : Visibility.Collapsed;
        if (mode != "hidden") return;
        // Reaches the screen edge, so the pointer can simply be thrown at it.
        var r = targetRect; r.Inflate(Side ? 5 : 22, Side ? 22 : 5);
        hotZone.Width = r.Width; hotZone.Height = r.Height; Canvas.SetLeft(hotZone, r.X); Canvas.SetTop(hotZone, r.Y);
    }

    // --- motion ----------------------------------------------------------------------
    void StartTicking() { if (ticking) return; ticking = true; lastFrame = TimeSpan.Zero; CompositionTarget.Rendering += Frame; }
    void StopTicking() { if (!ticking) return; ticking = false; CompositionTarget.Rendering -= Frame; }
    void SnapMotion() { foreach (var spring in outline) spring.Snap(); rest.Snap(); foreach (var view in views) { view.Opacity.Snap(); view.Offset.Snap(); view.Delay = 0; } Apply(); StopTicking(); }
    void Frame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime; if (now == lastFrame) return;
        var seconds = lastFrame == TimeSpan.Zero ? .007 : Math.Clamp((now - lastFrame).TotalSeconds, 0, .05); lastFrame = now;
        frames?.Add(seconds * 1000);
        var moving = rest.Step(seconds, .02);
        foreach (var spring in outline) moving |= spring.Step(seconds);
        foreach (var view in views)
        {
            if (view.Delay > 0) { view.Delay -= seconds; moving = true; continue; }
            moving |= view.Opacity.Step(seconds, .02); moving |= view.Offset.Step(seconds);
        }
        Apply(); if (!moving) StopTicking();
    }
    void Apply()
    {
        var rect = new Rect(x.Value, y.Value, Math.Max(1, width.Value), Math.Max(1, height.Value)); var r = Math.Clamp(radius.Value, 1, Math.Min(rect.Width, rect.Height) / 2);
        shape.Rect = clip.Rect = rect; shape.RadiusX = shape.RadiusY = clip.RadiusX = clip.RadiusY = r;
        tint.Opacity = Math.Clamp(rest.Value, 0, 1); glow.Opacity = 1 - tint.Opacity; foreach (var ring in shadow) ring.Opacity = glow.Opacity;
        foreach (var view in views)
        {
            var shown = Math.Clamp(view.Opacity.Value, 0, 1); view.Root.Opacity = shown; view.Move.Y = view.Offset.Value;
            view.Root.Visibility = shown < .004 && view.Opacity.Target == 0 ? Visibility.Hidden : Visibility.Visible;
        }
        foreach (var row in hoverRows.Concat(workspaceRows)) row.Shown = Math.Clamp((row.OnHover ? hover : workspace).Opacity.Value, 0, 1);
        Canvas.SetLeft(glow, rect.X + Stand.Width0 / 2 - glow.Width / 2); Canvas.SetTop(glow, rect.Y + light.Value - glow.Height / 2);
    }

    // --- place on the screen -----------------------------------------------------------
    Rect ScreenRect()
    {
        var p = backend.Settings.Placement; var dpi = VisualTreeHelper.GetDpi(this);
        var b = p.Mode == "free" && p.X != null ? Win32.MonitorAt((p.X.Value + CanvasWidth / 2) * dpi.DpiScaleX, (p.Y ?? 0) * dpi.DpiScaleY) : Win32.MonitorOf(hwnd);
        return new(b.X / dpi.DpiScaleX, b.Y / dpi.DpiScaleY, b.Width / dpi.DpiScaleX, b.Height / dpi.DpiScaleY);
    }
    void PositionWindow()
    {
        var p = backend.Settings.Placement; var s = ScreenRect(); var ratio = Math.Clamp(p.Ratio, .04, .96);
        double left = s.Left + s.Width * ratio - CanvasWidth / 2, top = s.Top;
        switch (p.Mode)
        {
            case "bottom": top = s.Bottom - CanvasHeight; break;
            case "left": left = s.Left; top = s.Top + s.Height * ratio - CanvasHeight / 2; break;
            case "right": left = s.Right - CanvasWidth; top = s.Top + s.Height * ratio - CanvasHeight / 2; break;
            case "free": left = p.X ?? left; top = p.Y ?? top; break;
        }
        Left = Math.Clamp(left, s.Left, Math.Max(s.Left, s.Right - CanvasWidth)); Top = Math.Clamp(top, s.Top, Math.Max(s.Top, s.Bottom - CanvasHeight));
    }
    void KeepOnScreen()
    {
        var s = ScreenRect(); var p = backend.Settings.Placement;
        Left = Math.Clamp(p.X ?? Left, s.Left - targetRect.Left, s.Right - targetRect.Right); Top = Math.Clamp(p.Y ?? Top, s.Top - targetRect.Top, s.Bottom - targetRect.Bottom);
    }
    Rect RectangleFor(double w, double h, bool line = false)
    {
        var gap = line && backend.Settings.Placement.Mode != "free" ? 3 : EdgeGap;
        return backend.Settings.Placement.Mode switch
        {
            "bottom" => new((CanvasWidth - w) / 2, CanvasHeight - gap - h, w, h),
            "left" => new(gap, (CanvasHeight - h) / 2, w, h),
            "right" => new(CanvasWidth - gap - w, (CanvasHeight - h) / 2, w, h),
            _ => new((CanvasWidth - w) / 2, gap, w, h),
        };
    }

    // --- tray ----------------------------------------------------------------------------
    IEnumerable<(string?, bool, Action?)> TrayItems()
    {
        var s = backend.Settings;
        yield return ("显示灵动岛", !hiddenByUser, () => { hiddenByUser = !hiddenByUser; if (hiddenByUser) Hide(); else { Show(); ChangeMode("hover"); RestSoon(2500); } });
        yield return ("空闲时收成细条", s.AutoHide, () => { s.AutoHide = !s.AutoHide; backend.SaveSettings(); ChangeMode(RestMode); });
        yield return ("重置到屏幕顶部", false, () => { s.Placement = new(); backend.SaveSettings(); PositionWindow(); ChangeMode("hover"); RestSoon(2500); });
        yield return (null, false, null);
        yield return ("集中 Windows 通知", s.CaptureWindowsNotifications, () => { s.CaptureWindowsNotifications = !s.CaptureWindowsNotifications; if (s.CaptureWindowsNotifications) backend.StartNotifications(); else backend.StopNotifications(); backend.SaveSettings(); });
        yield return ("显示后从通知中心移除", s.DismissCapturedNotifications, () => { s.DismissCapturedNotifications = !s.DismissCapturedNotifications; backend.SaveSettings(); });
        yield return ("打开专注助手设置", false, () => Process.Start(new ProcessStartInfo("ms-settings:quiethours") { UseShellExecute = true }));
        yield return (null, false, null);
        yield return ("额度快用完和恢复时提醒", s.WarnLowLimits, () => { s.WarnLowLimits = !s.WarnLowLimits; backend.SaveSettings(); });
        yield return ("内存快用完时提醒", s.WarnLowMemory, () => { s.WarnLowMemory = !s.WarnLowMemory; backend.SaveSettings(); });
        yield return (null, false, null);
        yield return ("共享文件夹中的 Claude", s.ClaudeBridgeDirectory.Length > 0, () =>
        {
            if (s.ClaudeBridgeDirectory.Length > 0) s.ClaudeBridgeDirectory = "";
            else
            {
                var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "选择 agent-island-bridge 写入的共享文件夹" };
                if (dialog.ShowDialog() != true) return;
                s.ClaudeBridgeDirectory = dialog.FolderName;
            }
            backend.StartBridge(); backend.SaveSettings();
        });
        yield return ("开机启动", s.StartWithWindows, () =>
        {
            s.StartWithWindows = !s.StartWithWindows; using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (s.StartWithWindows) key.SetValue("Agent Island", '"' + Environment.ProcessPath + '"'); else key.DeleteValue("Agent Island", false);
            backend.SaveSettings();
        });
        yield return (null, false, null);
        yield return ("退出", false, Close);
    }
}
