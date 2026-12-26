using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace AgentIsland;

sealed partial class IslandWindow
{
    List<double>? frames;

    async Task RunDiagnostics()
    {
        try
        {
            var checks = new List<object>(); var motion = new List<object>(); var placements = new List<object>(); var resources = new List<object>();
            void Check(string name, bool passed) => checks.Add(new { name, passed });
            async Task Settled() { for (var i = 0; i < 150 && ticking; i++) await Task.Delay(20); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }
            void Capture(string name)
            {
                UpdateLayout(); var area = targetRect; area.Inflate(10, 7); const double scale = 2;
                var drawing = new DrawingVisual();
                using (var context = drawing.RenderOpen())
                {
                    context.DrawRectangle(Paint.Gradient("#8FA3BF", "#5C6E8C", 60), null, new Rect(0, 0, area.Width, area.Height));
                    context.DrawRectangle(new VisualBrush(canvas) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area, Stretch = Stretch.Fill }, null, new Rect(0, 0, area.Width, area.Height));
                }
                var bitmap = new RenderTargetBitmap((int)(area.Width * scale), (int)(area.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32); bitmap.Render(drawing);
                var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap)); Directory.CreateDirectory(Diagnostics.OutputPath); using var file = File.Create(System.IO.Path.Combine(Diagnostics.OutputPath, name + ".png")); png.Save(file);
            }
            async Task Measure(string label, Action action)
            {
                frames = new(); var watch = Stopwatch.StartNew(); action(); var actionMs = watch.Elapsed.TotalMilliseconds; await Settled(); var all = frames.Skip(1).OrderBy(f => f).ToArray(); frames = null;
                motion.Add(new { label, actionMs, settledMs = watch.Elapsed.TotalMilliseconds, frames = all.Length, medianFrameMs = all.Length == 0 ? 0 : all[all.Length / 2], p95FrameMs = all.Length == 0 ? 0 : all[(int)(all.Length * .95)], maxFrameMs = all.DefaultIfEmpty(0).Max() });
            }
            async Task Resources(string label, int milliseconds)
            {
                using var process = Process.GetCurrentProcess(); var cpu = process.TotalProcessorTime; await Task.Delay(milliseconds); process.Refresh();
                resources.Add(new { label, cpuMsPerMinute = (process.TotalProcessorTime - cpu).TotalMilliseconds * 60000 / milliseconds, workingSetMiB = process.WorkingSet64 / 1048576.0, privateMiB = process.PrivateMemorySize64 / 1048576.0, threads = process.Threads.Count });
            }
            void Running(params string[] ids) => backend.Scan(ids.ToDictionary(id => id, _ => Array.Empty<int>()));

            await Task.Delay(400);
            await Measure("open-first", () => ChangeMode("hover")); Capture("hover-two");
            Check("hover-lists-running-agents", hoverRows.Select(r => r.Agent!.Id).SequenceEqual(new[] { "codex", "claude" }));
            Check("working-agent-breathes-while-seen", hoverRows[0].Breathing && !hoverRows[1].Breathing);
            Check("companion-stands-by-the-first-agent", hoverRows[0].Pet is { IsVisible: true, HasActiveClocks: true } && hoverRows[1].Pet == null && hoverRows[0].Pet!.TranslatePoint(new(28, 0), hover.Root).X <= hoverRows[0].Limits.TranslatePoint(new(), hover.Root).X);
            Check("hover-shows-both-limits", hoverRows.All(r => r.HasLimits && r.Reading.Five.EndsWith('%') && r.Reading.Week.EndsWith('%')));
            Check("limits-stay-inside-the-row", hoverRows.All(r => r.Limits.TranslatePoint(new(r.Limits.ActualWidth, 0), hover.Root).X <= CardWidth - 15));
            Check("every-agent-has-its-own-icon", AgentCatalog.Kinds.Select(k => AgentIcons.Get(k.Id)).Append(AgentIcons.Get("system")).Append(AgentIcons.Get("anything")).Distinct().Count() == AgentCatalog.Kinds.Length + 2);
            await Measure("close", () => ChangeMode("hidden")); Capture("line");
            Check("line-shows-the-working-agent", ((SolidColorBrush)tint.Fill).Color == (Color)ColorConverter.ConvertFromString(AgentCatalog.Accent("codex")) && tint.Opacity == 1);
            Check("resting-draws-no-frames", !ticking); Check("companion-rests-with-the-island", !hoverRows[0].Pet!.HasActiveClocks);
            await Measure("open", () => ChangeMode("hover"));
            await Measure("interrupted", () => { ChangeMode("hidden"); _ = Dispatcher.InvokeAsync(async () => { await Task.Delay(90); ChangeMode("workspace"); }); });
            Check("interrupted-morph-lands-exactly", shape.Rect == targetRect && mode == "workspace");
            Running("claude"); ChangeMode("hover"); await Settled(); Capture("hover-one");
            Check("closed-agent-disappears", hoverRows.Count == 1 && hoverRows[0].Agent!.Id == "claude" && targetRect.Height < 80);
            Running("claude", "codex", "gemini", "workbuddy"); ChangeMode("hover"); await Settled(); Capture("hover-four");
            Check("agent-without-limits-says-so", hoverRows.Count == 4 && hoverRows.Where(r => r.Agent!.Id is "gemini" or "workbuddy").All(r => !r.HasLimits));
            Running(); ChangeMode("hover"); await Settled(); Capture("hover-none"); Check("empty-card-has-the-companion", hoverRows.Count == 0 && resting.IsVisible && companion.HasActiveClocks);
            ChangeMode("compact"); await Settled(); Capture("compact-none"); Check("companion-rests-when-not-shown", !companion.HasActiveClocks);
            Running("codex", "claude"); ChangeMode("compact"); await Settled(); Capture("compact");

            ChangeMode("workspace", false); UpdateLayout(); var empty = targetRect.Height; ChangeMode("hidden", false);
            var done = backend.Publish(new JsonObject { ["source"] = "claude", ["type"] = "success", ["title"] = "任务完成", ["message"] = "发布说明 · 已经整理好更新内容，并核对了每一处改动，可以直接查看", ["silent"] = true });
            noticeEvent = done; FillNotice(done); await Measure("notice", () => ChangeMode("notice")); Capture("notice");
            Check("companion-joins-the-notice", noticePet is { IsVisible: true, HasActiveClocks: true });
            Check("notice-fits-two-lines", noticeText.ActualHeight <= 36 && targetRect.Height is > 60 and < 100);
            backend.Publish(new JsonObject { ["source"] = "system", ["sourceLabel"] = "微信", ["title"] = "示例联系人", ["message"] = "诊断示例", ["silent"] = true });
            for (var i = 0; i < 5; i++) backend.Publish(new JsonObject { ["source"] = i % 2 == 0 ? "codex" : "claude", ["type"] = i == 3 ? "error" : "success", ["title"] = i == 3 ? "任务中断" : "任务完成", ["message"] = "诊断示例 · 检查列表密度", ["silent"] = true });
            await Measure("workspace", () => ChangeMode("workspace")); Capture("workspace");
            Check("workspace-shows-reset-times", workspaceRows.Count == 2 && workspaceRows.All(r => r.ShowsResets)); Check("workspace-grows-with-its-list", targetRect.Height >= empty + 150 && workspaceEvents.Children.Count >= 6 && events.ActualHeight > 150); Check("workspace-fits-the-canvas", targetRect.Bottom <= CanvasHeight - EdgeGap + .5);
            events.ScrollToVerticalOffset(60); UpdateLayout(); Check("events-scroll", events.VerticalOffset > 0);
            Check("workspace-top-grip-draggable", dragGrip.ActualWidth > 300 && dragGrip.ActualHeight == 14 && dragGrip.Background == Brushes.Transparent);
            var decision = backend.Ask(new JsonObject { ["source"] = "claude", ["title"] = "Bash 需要授权", ["message"] = "npm test", ["silent"] = true }); UpdateViews(); ChangeMode("workspace"); await Settled(); Capture("decision");
            var allow = Presses(workspaceCards).FirstOrDefault(p => p.Label == "允许"); Check("decision-card-has-buttons", allow != null && Presses(workspaceCards).Any(p => p.Label == "拒绝")); allow?.Invoke(); Check("decision-answer-returns", decision.Choice == "allow");
            Running("claude", "codex", "gemini", "workbuddy"); var crowded = backend.Ask(new JsonObject { ["source"] = "claude", ["title"] = "Bash 需要授权", ["message"] = "npm test", ["silent"] = true }); UpdateViews(); ChangeMode("workspace"); await Settled(); Capture("workspace-crowded");
            Check("crowded-workspace-still-fits", workspace.Root.DesiredSize.Height <= CanvasHeight - 2 * EdgeGap + .5); backend.Respond(crowded.Id, "deny"); Running("codex", "claude");
            ChangeMode("hidden", false); Check("transparent-canvas-has-no-hit-target", VisualTreeHelper.HitTest(canvas, new Point(1, CanvasHeight - 1)) == null);
            Check("hot-zone-reaches-the-screen-edge", InputHitTest(new Point(targetRect.X + targetRect.Width / 2, 0)) == hotZone);
            hotZone.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = MouseEnterEvent }); Check("hot-zone-opens-the-card", mode == "hover");
            var exStyle = Win32.GetWindowLong(hwnd, -20); Check("tool-window-not-taskbar", (exStyle & 0x80) != 0 && (exStyle & 0x40000) == 0);

            foreach (var edge in new[] { "top", "bottom", "left", "right" })
            {
                backend.Settings.Placement = new() { Mode = edge }; PositionWindow(); ChangeMode("workspace", false); UpdateLayout();
                var r = targetRect; var bounds = ScreenRect();
                placements.Add(new { edge, visibleInsideCanvas = r.Left >= 0 && r.Top >= 0 && r.Right <= CanvasWidth && r.Bottom <= CanvasHeight, visibleInsideScreen = Left + r.Left >= bounds.Left && Top + r.Top >= bounds.Top && Left + r.Right <= bounds.Right && Top + r.Bottom <= bounds.Bottom });
                if (edge == "left") { ChangeMode("compact", false); Capture("compact-side"); }
            }
            foreach (var displayMode in new[] { "compact", "hover" })
            {
                backend.Settings.Placement = new() { Mode = "free", X = 500, Y = 200 }; PositionWindow(); ChangeMode(displayMode, false); UpdateLayout();
                Check(displayMode + "-blank-area-draggable", InputHitTest(new Point(targetRect.Left + (displayMode == "compact" ? 4 : 5), targetRect.Top + targetRect.Height / 2)) == (displayMode == "compact" ? compact : hover).Root);
            }
            var origin = new Point(Left, Top); var mouse = PointToScreen(new Point(targetRect.X + 20, targetRect.Y + 20)); var dpi = VisualTreeHelper.GetDpi(this);
            ArmDrag(mouse); MoveDrag(mouse + new Vector(dpi.DpiScaleX, dpi.DpiScaleY)); Check("drag-threshold-preserves-click", !dragging && Left == origin.X && Top == origin.Y);
            ChangeMode("compact", false); Check("armed-drag-blocks-hover-transition", mode == "hover");
            MoveDrag(mouse + new Vector(80 * dpi.DpiScaleX, 100 * dpi.DpiScaleY)); Check("drag-moves-window-in-dips", dragging && Math.Abs(Left - origin.X - 80) < 1 && Math.Abs(Top - origin.Y - 100) < 1);
            CancelDrag(); Check("capture-loss-persists-free-position", dragStart == null && !dragging && backend.Settings.Placement.Mode == "free" && mode == "hover");
            foreach (var edge in new[] { "top", "bottom", "left", "right" })
            {
                ResolveSnap(false); var bounds = ScreenRect(); var r = targetRect;
                Left = edge == "left" ? bounds.Left - r.Left : edge == "right" ? bounds.Right - r.Right : bounds.Left + bounds.Width / 2 - r.X - r.Width / 2;
                Top = edge == "top" ? bounds.Top - r.Top : edge == "bottom" ? bounds.Bottom - r.Bottom : bounds.Top + bounds.Height / 2 - r.Y - r.Height / 2;
                FinishDrag(); Check(edge + "-snap-prompt-inside-screen", snapEdge == edge && bounds.Contains(snapPromptScreenRect) && snapPopup?.IsOpen == true);
                if (edge == "top" && snapPrompt != null)
                {
                    await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render); snapPrompt.UpdateLayout(); var line = (StackPanel)snapPrompt.Child; var at = line.TranslatePoint(new Point(), snapPrompt);
                    Check("snap-prompt-balanced-layout", Math.Abs(at.X + line.ActualWidth / 2 - snapPrompt.ActualWidth / 2) < 1 && Math.Abs(at.Y + line.ActualHeight / 2 - snapPrompt.ActualHeight / 2) < 1 && line.Children.OfType<Press>().All(b => b.ActualWidth == 52 && b.ActualHeight == 28));
                }
                ResolveSnap(edge == "left"); Check(edge + "-snap-choice", backend.Settings.Placement.Mode == (edge == "left" ? "left" : "free") && snapPopup == null);
                backend.Settings.Placement = new() { Mode = "free", X = 500, Y = 200 }; PositionWindow(); ChangeMode("hover", false);
            }
            backend.Settings.Placement = new(); PositionWindow(); ChangeMode("hidden"); await Settled(); await Task.Run(() => Win32.FreeMemory(false)); await Resources("resting", 5000); await Task.Run(() => Win32.FreeMemory(true)); await Resources("long-rest", 4000); await Measure("open-after-rest", () => ChangeMode("hover")); ChangeMode("hidden"); await Settled();
            Check("resting-uses-no-cpu", !ticking && !companion.HasActiveClocks && !noticePet.HasActiveClocks && !compactPet.HasActiveClocks && !hoverRows.Concat(workspaceRows).Any(r => r.Breathing || r.Pet?.HasActiveClocks == true));
            Json.AtomicWrite(System.IO.Path.Combine(Diagnostics.OutputPath, "native-performance.json"), new { version = "0.13.0-native", software = RenderOptions.ProcessRenderMode.ToString(), renderTier = RenderCapability.Tier >> 16, motion, resources, placements, uiChecks = checks, state = backend.State });
            Close();
        }
        catch (Exception ex) { Diagnostics.Log("diagnostic", ex.ToString()); Close(); }
    }
    static IEnumerable<Press> Presses(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i); if (child is Press press) yield return press;
            foreach (var inner in Presses(child)) yield return inner;
        }
    }
}
