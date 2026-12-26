using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace AgentIsland;

sealed partial class IslandWindow
{
    readonly List<AgentRow> hoverRows = new(), workspaceRows = new();
    readonly StackPanel compactLine = new(), workspaceCards = new(), workspaceEvents = new();
    readonly Stand hoverStand = new(), workspaceStand = new();
    readonly MachineStrip hoverMachine = new(false), workspaceMachine = new(true);
    readonly PixelCompanion compactPet = new(.95), noticePet = new(1.7);
    readonly TextBlock compactText = Paint.Text("", 11.5, "#E9EDF6", true), recentHeader = Paint.Text("最近", 11, "#7F8A9E");
    readonly Image noticeIcon = new() { Width = 19, Height = 19 };
    readonly Ellipse noticeDot = new() { Width = 6, Height = 6, Margin = new(7, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock noticeTitle = Paint.Text("", 13.5, "#F6F8FC", true), noticeText = Paint.Text("", 12, "#A9B3C5");
    readonly Meter noticeMeter = new("5h") { VerticalAlignment = VerticalAlignment.Center, Margin = new(14, 0, 0, 0) };
    readonly Border dragGrip = new() { Height = 14, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, VerticalAlignment = VerticalAlignment.Top };
    readonly TextBlock statusText = Paint.Text("", 11, "#A9B3C5");
    readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromSeconds(3) }, glance = new() { Interval = TimeSpan.FromSeconds(3) };

    // The companion has a place of its own at the left, as tall as the card, and acts out how the
    // first agent is doing. The agents line up beside it.
    sealed class Stand : Grid
    {
        public const double Width0 = 80;
        public PixelCompanion Pet { get; } = new(1.85);
        public StackPanel List { get; } = new() { VerticalAlignment = VerticalAlignment.Center };
        public Stand()
        {
            ColumnDefinitions.Add(new() { Width = new(Width0) }); ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            Pet.HorizontalAlignment = HorizontalAlignment.Center; Pet.VerticalAlignment = VerticalAlignment.Center; Children.Add(Pet); SetColumn(List, 1); Children.Add(List);
        }
        public void Play(Agent? lead, bool visible) => Pet.SetState(lead?.TaskState.Status is "waiting" or "working" ? lead.TaskState.Status : "idle", visible);
    }
    // One quiet line about the computer itself: memory left, who holds most of it, power.
    sealed class MachineStrip : Border
    {
        readonly TextBlock memory = Paint.Text("", 11, "#C3CCDD"), top = Paint.Text("", 11, "#8E99AD"), battery = Paint.Text("", 11, "#C3CCDD");
        static readonly Brush Plain = Paint.Brush("#C3CCDD"), Low = Paint.Brush("#FFC46B");
        public string Text => string.Join("|", new[] { memory, top, battery }.Where(t => t.Visibility == Visibility.Visible).Select(t => t.Text));
        public bool Complete => new[] { memory, top, battery }.All(t => t.Visibility != Visibility.Visible || t.ActualWidth >= new FormattedText(t.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch), t.FontSize, Brushes.White, null, TextFormattingMode.Display, 1).Width - 1);
        public MachineStrip(bool boxed)
        {
            var line = new DockPanel(); Child = line;
            if (boxed) { Background = Paint.Brush("#0BFFFFFF"); CornerRadius = new(10); Margin = new(10, 6, 10, 0); Padding = new(10, 6, 10, 7); }
            else { BorderBrush = Paint.Brush("#12FFFFFF"); BorderThickness = new(0, 1, 0, 0); Margin = new(0, 2, 20, 0); Padding = new(0, 4, 0, 0); }
            foreach (var (text, side, margin) in new[] { (memory, Dock.Left, new Thickness(0, 0, 14, 0)), (battery, Dock.Right, new Thickness(12, 0, 0, 0)) }) { DockPanel.SetDock(text, side); text.Margin = margin; line.Children.Add(text); }
            line.Children.Add(top);
        }
        public void Show(Machine machine)
        {
            memory.Text = $"内存剩 {machine.Free:0.0} GB"; memory.Foreground = machine.Free < 1 || machine.Low ? Low : Plain;
            // Plugged in, the battery is no news.
            battery.Text = $"电量 {machine.Battery}%"; battery.Visibility = machine.PluggedIn ? Visibility.Collapsed : Visibility.Visible; battery.Foreground = machine.Battery <= 20 ? Low : Plain;
        }
        public void Show(Load[] heaviest) => top.Text = heaviest.Length == 0 ? "" : "占用 " + string.Join(" · ", heaviest.Select(h => $"{h.Name} {h.Size:0.0}")) + " GB";
    }
    // One conversation of an agent that has several at work.
    sealed class TaskRow : Grid
    {
        readonly Ellipse dot = new() { Width = 5, Height = 5, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new(7, 1, 0, 0) };
        readonly TextBlock project = Paint.Text("", 11.5, "#DCE3F0"), text = Paint.Text("", 11, "#8792A7"), time = Paint.Text("", 10.5, "#75809A");
        static readonly Brush Working = Paint.Brush("#5FE3A8"), Waiting = Paint.Brush("#FFC46B"), Quiet = Paint.Brush("#75809A");
        public string Label => $"{project.Text}|{time.Text}";
        public TaskRow(double height)
        {
            Height = height; ColumnDefinitions.Add(new() { Width = new(26) }); ColumnDefinitions.Add(new() { Width = GridLength.Auto }); ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) }); ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            project.MaxWidth = 110; project.Margin = new(0, 0, 8, 0); time.Margin = new(10, 0, 0, 0);
            SetColumn(project, 1); SetColumn(text, 2); SetColumn(time, 3); foreach (var part in new UIElement[] { dot, project, text, time }) Children.Add(part);
        }
        public void Show(TaskLine task)
        {
            var waiting = task.Status == "waiting"; dot.Fill = waiting ? Waiting : Working;
            project.Text = task.Project; project.Visibility = task.Project.Length > 0 ? Visibility.Visible : Visibility.Collapsed; text.Text = task.Text;
            time.Text = waiting ? "等你处理" : Elapsed(task.Since); time.Foreground = waiting ? Waiting : Quiet;
        }
    }
    static string Elapsed(DateTime? since) => since is { } at ? Lasted((DateTime.UtcNow - at).TotalSeconds) : "";
    // Nothing for less than a minute: that is no length worth telling.
    static string Lasted(double seconds) => seconds < 60 ? "" : seconds < 3600 ? $"{(int)(seconds / 60)} 分钟" : $"{(int)(seconds / 3600)} 小时" + (seconds % 3600 >= 60 ? $" {(int)(seconds % 3600 / 60)} 分" : "");

    // One running agent: who, doing what, and what is left of its limits.
    sealed class AgentRow : Grid
    {
        readonly Image icon = new() { Width = 19, Height = 19, Margin = new(0, 0, 7, 0) };
        readonly TextBlock name = Paint.Text("", 13.5, "#F6F8FC", true), detail = Paint.Text("", 11.5, "#97A2B6"), work = Paint.Text("", 11.5, "#97A2B6"), none = Paint.Text("暂无额度数据", 11, "#6F7A8E");
        readonly Ellipse dot = new() { Width = 6, Height = 6, Margin = new(7, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        readonly Meter five, week;
        readonly StackPanel limits = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        readonly Border rule = new() { Height = 1, Background = Paint.Brush("#10FFFFFF"), VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
        // A row with work to tell gives it a whole line below the limits; on the panel that takes more height.
        public const double Extra = 12;
        public static bool Tells(Agent agent) => agent.TaskState is { Tasks.Length: <= 1, Status: "waiting" or "working", Message.Length: > 0 };
        bool ruled, whole;
        public bool Ruled { set { ruled = value; rule.Visibility = value ? Visibility.Visible : Visibility.Collapsed; Fit(); } }
        // On hover a row is only as tall as what it has to say, with a little air below a rule.
        void Fit()
        {
            var air = OnHover && ruled ? 3 : 0; RowDefinitions[0].Height = new((OnHover ? whole ? 28 : 32 : whole ? 48 : 56) + air); copy.Margin = new(0, air, 14, 0); limits.Margin = none.Margin = new(0, air, 0, 0);
            work.Visibility = whole ? Visibility.Visible : Visibility.Collapsed; detail.Visibility = whole || OnHover ? Visibility.Collapsed : Visibility.Visible;
        }
        public bool Uncut => new FrameworkElement[] { copy, limits, none, work }.All(part => System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(part) == null);
        public bool OnHover { get; }
        public Agent? Agent { get; private set; }
        public (string Five, string Week) Reading => (five.Reading, week.Reading);
        public bool HasLimits => limits.Visibility == Visibility.Visible;
        public FrameworkElement Limits => limits;
        public double Shown { set { five.Shown = value; week.Shown = value; } }
        public AgentRow(bool onHover)
        {
            OnHover = onHover; Background = Brushes.Transparent; Margin = new(0, 0, 20, 0); RowDefinitions.Add(new()); RowDefinitions.Add(new() { Height = GridLength.Auto }); SetRow(tasks, 1); SetColumnSpan(tasks, 2); Children.Add(tasks);
            five = new("5h", !onHover); week = new("本周", !onHover) { Margin = new(12, 0, 0, 0) };
            ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) }); ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var title = new DockPanel { LastChildFill = false }; title.Children.Add(icon); title.Children.Add(name); title.Children.Add(dot); title.Children.Add(time);
            detail.Margin = new(0, 3, 0, 0); copy.Children.Add(title); copy.Children.Add(detail); Children.Add(copy);
            work.Margin = new(0, 0, 0, onHover ? 2 : 4); SetRow(work, 1); SetColumnSpan(work, 2); Children.Add(work); // where tasks are listed, when there are several
            SetColumnSpan(rule, 2); Children.Add(rule); limits.Children.Add(five); limits.Children.Add(week); SetColumn(limits, 1); Children.Add(limits); SetColumn(none, 1); Children.Add(none); Fit();
        }
        readonly TextBlock time = Paint.Text("", 10.5, "#75809A");
        readonly StackPanel tasks = new(), copy = new() { VerticalAlignment = VerticalAlignment.Center };
        public double TaskHeight => tasks.Children.Count == 0 ? 0 : tasks.Children.Count * 21 + 5;
        public string[] TaskLabels => tasks.Children.OfType<TaskRow>().Select(t => t.Label).ToArray();
        public string TimeText => time.Text;
        public double WorkWidth => work.IsVisible ? work.ActualWidth : 0;
        // Several conversations get a line each; a single one is told by the row itself.
        void ShowTasks(TaskLine[] lines, int most)
        {
            var several = lines.Length > 1 ? lines.Take(lines.Length > most ? Math.Max(0, most - 1) : most).ToArray() : Array.Empty<TaskLine>(); var hidden = lines.Length > 1 ? lines.Length - several.Length : 0; if (several.Length == 0) hidden = 0;
            while (tasks.Children.Count > several.Length) tasks.Children.RemoveAt(tasks.Children.Count - 1);
            while (tasks.Children.Count < several.Length) tasks.Children.Add(new TaskRow(OnHover ? 19 : 21));
            for (var i = 0; i < several.Length; i++) ((TaskRow)tasks.Children[i]).Show(several[i]);
            if (hidden > 0) { var more = Paint.Text($"还有 {hidden} 个任务", 10.5, "#75809A"); more.Margin = new(26, OnHover ? 1 : 2, 0, OnHover ? 2 : 3); tasks.Children.Add(more); }
            tasks.Margin = new(0, 0, 0, tasks.Children.Count == 0 ? 0 : OnHover ? 3 : 5);
        }
        public void Show(Agent agent, Usage? usage, int most, bool broad)
        {
            if (Agent?.Id != agent.Id) icon.Source = AgentIcons.Get(agent.Id);
            Agent = agent; name.Text = agent.Label;
            var state = agent.TaskState; var reports = agent.Id is "claude" or "codex";
            dot.Fill = Paint.Brush(state.Status switch { "waiting" => "#FFC46B", "working" => "#5FE3A8", _ => "#4B5567" });
            detail.Text = state.Status switch { "waiting" => "等待你处理" + (state.Message.Length > 0 ? " · " + state.Message : ""), "working" => state.Message.Length > 0 ? state.Message : "工作中", _ => reports ? "空闲" : "运行中" };
            if (state.Tasks.Length > 1) detail.Text = state.Tasks.Count(t => t.Status == "waiting") is > 0 and var asking ? $"{state.Tasks.Length} 个任务，{asking} 个等你" : $"{state.Tasks.Length} 个任务进行中";
            time.Text = state.Tasks.Length == 1 && state.Status == "working" ? Elapsed(state.Tasks[0].Since) : "";
            work.Text = detail.Text; whole = broad && Tells(agent); Fit();
            // On hover, nothing to tell or tasks listed below: one line says it all.
            if (OnHover && !whole) time.Text = state.Tasks.Length > 1 ? $"{state.Tasks.Length} 个任务" : detail.Text + (time.Text.Length > 0 ? " · " + time.Text : "");
            time.Margin = new(time.Text.Length > 0 ? 7 : 0, 1, 0, 0); ShowTasks(state.Tasks, most);
            var windows = usage?.Windows; limits.Visibility = windows == null ? Visibility.Collapsed : Visibility.Visible; none.Visibility = windows == null ? Visibility.Visible : Visibility.Collapsed;
            five.Show(windows?.FirstOrDefault(w => w.Id == "primary")); week.Show(windows?.FirstOrDefault(w => w.Id == "secondary"));
        }
        public bool ShowsResets => five.ResetText.Length > 0 && week.ResetText.Length > 0;
        public bool Breathing => dot.HasAnimatedProperties;
        // A working agent's dot breathes, but only while someone is looking at it.
        public void Breathe(bool visible)
        {
            var on = visible && Agent?.TaskState.Status == "working"; if (on == dot.HasAnimatedProperties) return;
            if (!on) { dot.BeginAnimation(OpacityProperty, null); return; }
            var breath = new DoubleAnimation(1, .35, TimeSpan.FromMilliseconds(1100)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            Timeline.SetDesiredFrameRate(breath, 30); dot.BeginAnimation(OpacityProperty, breath);
        }
    }
    // A flat button: a border, a word and two colours.
    sealed class Press : Border
    {
        readonly Action action;
        public string Label { get; }
        public Press(string label, Action action, bool primary = false)
        {
            this.action = action; Label = label; Cursor = Cursors.Hand; CornerRadius = new(9); Padding = new(16, 6, 16, 7);
            Brush normal = Paint.Brush(primary ? "#F2F5FB" : "#1FFFFFFF"), over = Paint.Brush(primary ? "#FFFFFF" : "#33FFFFFF");
            Background = normal; Child = Paint.Text(label, 12, primary ? "#0D0F13" : "#E3E8F2", true);
            MouseEnter += (_, _) => Background = over; MouseLeave += (_, _) => Background = normal;
            MouseLeftButtonUp += (_, e) => { e.Handled = true; Invoke(); };
        }
        public void Invoke() => action();
    }

    void BuildViews(out View compactView, out View hoverView, out View noticeView, out View workspaceView)
    {
        compactLine.HorizontalAlignment = HorizontalAlignment.Center; compactLine.VerticalAlignment = VerticalAlignment.Center;
        var hoverSide = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; hoverStand.Children.Remove(hoverStand.List); hoverSide.Children.Add(hoverStand.List); hoverSide.Children.Add(hoverMachine); Grid.SetColumn(hoverSide, 1); hoverStand.Children.Add(hoverSide);
        var hoverRoot = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = hoverStand, Padding = new(0, 6, 0, 7) };

        // On a notice the companion holds up the icon of whoever sent it.
        var card = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand };
        card.ColumnDefinitions.Add(new() { Width = new(Stand.Width0) }); card.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) }); card.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); card.ColumnDefinitions.Add(new() { Width = new(20) });
        var sender = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; sender.Children.Add(noticePet);
        sender.Children.Add(new Border { Child = noticeIcon, Padding = new(2), CornerRadius = new(7), Background = Paint.Brush("#101217"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, -10, -5) }); card.Children.Add(sender);
        var headingLine = new Grid { HorizontalAlignment = HorizontalAlignment.Left }; headingLine.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) }); headingLine.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); headingLine.Children.Add(noticeTitle); Grid.SetColumn(noticeDot, 1); headingLine.Children.Add(noticeDot);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 15, 0, 16), MinHeight = 38 }; words.Children.Add(headingLine);
        noticeText.TextWrapping = TextWrapping.Wrap; noticeText.MaxHeight = 34; noticeText.Margin = new(0, 3, 0, 0); words.Children.Add(noticeText); Grid.SetColumn(words, 1); card.Children.Add(words);
        Grid.SetColumn(noticeMeter, 2); card.Children.Add(noticeMeter);

        var sheet = new Grid { Background = Brushes.Transparent };
        dragGrip.Child = new Border { Width = 32, Height = 3, CornerRadius = new(1.5), Background = Paint.Brush("#3DFFFFFF"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var stack = new StackPanel { Margin = new(0, 14, 0, 10) }; stack.Children.Add(workspaceStand); stack.Children.Add(workspaceCards); stack.Children.Add(workspaceMachine);
        workspaceMachine.Cursor = Cursors.Hand; workspaceMachine.ToolTip = "点击打开任务管理器"; workspaceMachine.MouseLeftButtonUp += (_, e) => { e.Handled = true; Jump(new(Array.Empty<string>(), Url: "taskmgr.exe")); };
        header.Margin = new(20, 8, 12, 4); clearEvents = new Press("清空", backend.ClearEvents) { Padding = new(8, 2, 8, 3), CornerRadius = new(7), Background = Brushes.Transparent }; ((TextBlock)clearEvents.Child).FontSize = 11; ((TextBlock)clearEvents.Child).Foreground = Paint.Brush("#8E99AD"); ((TextBlock)clearEvents.Child).FontWeight = FontWeights.Normal; DockPanel.SetDock(clearEvents, Dock.Right); header.Children.Add(clearEvents); header.Children.Add(recentHeader); stack.Children.Add(header);
        events = new ScrollViewer { Content = workspaceEvents, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, MaxHeight = 178, Focusable = false };
        // The list fades out where it goes on.
        var fade = new Border { Height = 26, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Background = Paint.Gradient("#000B0C0F", "#0B0C0F") }; events.ScrollChanged += (_, _) => fade.Visibility = events.ScrollableHeight - events.VerticalOffset > 2 ? Visibility.Visible : Visibility.Collapsed;
        list.Children.Add(events); list.Children.Add(fade); stack.Children.Add(list);
        statusText.Margin = new(20, 4, 20, 0); statusText.Visibility = Visibility.Collapsed; stack.Children.Add(statusText);
        statusTimer.Tick += (_, _) => { statusTimer.Stop(); statusText.Visibility = Visibility.Collapsed; if (mode == "workspace") ChangeMode(mode); };
        sheet.Children.Add(stack); sheet.Children.Add(dragGrip);
        compactView = new() { Root = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = compactLine, Padding = new(10, 0, 13, 0) } };
        hoverView = new() { Root = hoverRoot }; noticeView = new() { Root = card }; workspaceView = new() { Root = sheet };
    }
    readonly DockPanel header = new();
    readonly Grid list = new();
    Press clearEvents = null!;
    ScrollViewer events = null!;

    // --- filling them ------------------------------------------------------------------
    void QueueUpdate()
    {
        lock (gate) { if (updateQueued) return; updateQueued = true; }
        Dispatcher.BeginInvoke(() =>
        {
            lock (gate) updateQueued = false;
            UpdateViews();
            // A card that is open follows its content.
            if (dragStart == null && snapPrompt == null && mode is "hover" or "workspace" or "compact") { if (mode == "workspace" && !IsActive && backend.Pending.Length == 0 && !diagnostic) RestSoon(900); ChangeMode(mode); }
        }, DispatcherPriority.Background);
    }
    readonly object gate = new();
    string colour = "", shine = "";
    void Shine(string next)
    {
        if (shine == next) return; shine = next; var c = (Color)ColorConverter.ConvertFromString(next);
        var light = new RadialGradientBrush(Color.FromArgb(52, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B)); light.Freeze(); glow.Fill = light;
    }
    // The computer's own line is read when a card opens and while it stays open, never at rest.
    int taskLines;
    bool broad;
    void Glance()
    {
        var machine = backend.Machine; hoverMachine.Show(machine); workspaceMachine.Show(machine);
        // The minutes go on.
        if (mode == "hover") FillRows(hoverStand.List, hoverRows, backend.Agents, true, 6); else if (mode == "workspace") FillRows(workspaceStand.List, workspaceRows, backend.Agents, false, taskLines);
        _ = Task.Run(() => { var heaviest = backend.Heaviest(2); Dispatcher.BeginInvoke(() => { hoverMachine.Show(heaviest); workspaceMachine.Show(heaviest); }); });
    }
    void UpdateViews()
    {
        var agents = backend.Agents; var lead = agents.FirstOrDefault(); var pending = backend.Pending;
        var waiting = pending.Length > 0 || lead?.TaskState.Status == "waiting"; var working = lead?.TaskState.Status == "working";
        // At rest the line alone says it: amber needs you, the agent's own colour is at work, grey is idle.
        var line = waiting ? "#FFC46B" : working ? AgentCatalog.Accent(lead!.Id) : "#4A5160"; if (colour != line) { colour = line; tint.Fill = Paint.Brush(line); }
        // The light behind the companion is its own blue, and warms when somebody needs you.
        Shine(mode == "notice" && noticeEvent != null ? noticeEvent.Type switch { "success" => "#5FE3A8", "warning" => "#FFC46B", "error" => "#FF7B72", _ => "#8FA6FF" } : waiting ? "#FFC46B" : "#8FA6FF");
        if (mode == "hidden") return;
        FillRows(hoverStand.List, hoverRows, agents, true, 6); FillCompact(agents, waiting);
        if (mode == "workspace") FillWorkspace(agents, pending);
    }
    void FillRows(StackPanel list, List<AgentRow> rows, Agent[] agents, bool onHover, int lines)
    {
        var shown = agents.Take(4).ToArray();
        if (shown.Length != rows.Count || list.Children.Count == 0)
        {
            list.Children.Clear();
            while (rows.Count > shown.Length) rows.RemoveAt(rows.Count - 1);
            while (rows.Count < shown.Length)
            {
                var row = new AgentRow(onHover); rows.Add(row);
                if (!onHover) { row.Cursor = Cursors.Hand; row.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (row.Agent != null) Jump(new(row.Agent.FocusProcessNames, row.Agent.ProcessIds)); }; }
            }
            foreach (var row in rows) list.Children.Add(row);
            if (rows.Count == 0) { var alone = Paint.Text("现在没有正在运行的 Agent", 12.5, "#B4BDCD"); alone.Margin = onHover ? new(0, 9, 0, 9) : new(0, 15, 0, 15); list.Children.Add(alone); }
        }
        for (var i = 0; i < shown.Length; i++) { rows[i].Show(shown[i], backend.UsageOf(shown[i].Id), lines, onHover || broad); rows[i].Ruled = i > 0; if (shown[i].TaskState.Tasks.Length > 1) lines = Math.Max(0, lines - shown[i].TaskState.Tasks.Length); }
    }
    void FillCompact(Agent[] agents, bool waiting)
    {
        compactLine.Orientation = Side ? Orientation.Vertical : Orientation.Horizontal; ((Border)compactLine.Parent!).Padding = Side ? new(0, 9, 0, 9) : new(10, 0, agents.Length == 0 ? 14 : 8, 0);
        compactLine.Children.Clear(); compactLine.Children.Add(compactPet); compactPet.Margin = Side ? new(0, 0, 0, 4) : new(0, 0, 8, 0);
        compactPet.SetState(waiting ? "waiting" : agents.FirstOrDefault()?.TaskState.Status == "working" ? "working" : "idle", false); // may stay on screen for hours: a pose, not a dance
        if (!Side)
        {
            var usage = agents.Length == 0 ? null : backend.UsageOf(agents[0].Id)?.Windows.FirstOrDefault(w => w.Id == "primary");
            compactText.Text = agents.Length == 0 ? "没有运行中的 Agent" : (waiting ? "等你处理" : agents[0].TaskState.Status == "working" ? "工作中" : "空闲") + (usage is { Reset: false } ? $" · {usage.RemainingPercent:0}%" : "");
            compactText.Margin = new(0, 0, agents.Length == 0 ? 0 : 6, 0); compactLine.Children.Add(compactText);
        }
        foreach (var agent in agents.Take(3)) compactLine.Children.Add(new Image { Source = AgentIcons.Get(agent.Id), Width = 20, Height = 20, Margin = Side ? new(0, 2, 0, 2) : new(4, 0, 0, 0), Opacity = agent.TaskState.Status == "idle" && agents[0].TaskState.Status != "idle" ? .45 : 1 });
    }
    void FillNotice(IslandEvent e)
    {
        noticeIcon.Source = AgentIcons.Get(IconOf(e)); noticeDot.Fill = Paint.Brush(e.Type switch { "success" => "#5FE3A8", "warning" => "#FFC46B", "error" => "#FF7B72", _ => "#8FA6FF" });
        noticeTitle.Text = e.SourceLabel + " · " + TitleOf(e); noticeText.Text = e.Message.Replace('\n', ' ').Trim(); noticeText.Visibility = noticeText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        var window = backend.UsageOf(e.Source)?.Windows.FirstOrDefault(w => w.Id == "primary"); noticeMeter.Show(window); noticeMeter.Visibility = window == null || e.Context["window"] != null && e.Context.Text("window") != "primary" ? Visibility.Collapsed : Visibility.Visible;
    }
    void FillWorkspace(Agent[] agents, Decision[] pending)
    {
        workspaceCards.Children.Clear(); foreach (var decision in pending) workspaceCards.Children.Add(DecisionCard(decision));
        workspaceCards.Measure(new(CardWidth, double.PositiveInfinity)); workspaceMachine.Visibility = pending.Length > 0 ? Visibility.Collapsed : Visibility.Visible; // a question comes first
        // The height left for tasks and the list. Without room for the list, its header goes too and leaves 32 more.
        var spare = 366 - (pending.Length > 0 ? workspaceCards.DesiredSize.Height : 36) - 56 * Math.Clamp(agents.Length, 1, 4); var extra = AgentRow.Extra * agents.Take(4).Count(AgentRow.Tells);
        broad = spare >= 40 ? spare - extra >= 40 : spare + 32 - extra >= 0; if (broad) spare -= extra;
        taskLines = (int)Math.Clamp((spare - 75) / 21, 0, 6); FillRows(workspaceStand.List, workspaceRows, agents, false, taskLines);
        var recent = backend.Recent; workspaceEvents.Children.Clear(); foreach (var e in recent) workspaceEvents.Children.Add(EventRow(e));
        var room = spare - workspaceRows.Sum(r => r.TaskHeight); header.Visibility = list.Visibility = room >= 40 ? Visibility.Visible : Visibility.Collapsed;
        events.MaxHeight = Math.Clamp(room, 40, 178); // the list gives way to what matters more
        recentHeader.Text = recent.Length == 0 ? "还没有新的提醒" : "最近"; clearEvents.Visibility = recent.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
    Border DecisionCard(Decision decision)
    {
        var e = decision.Event; var stack = new StackPanel(); var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new Image { Source = AgentIcons.Get(e.Source), Width = 20, Height = 20, Margin = new(0, 0, 8, 0) }); title.Children.Add(Paint.Text(e.Title, 13, "#F6F8FC", true)); stack.Children.Add(title);
        if (e.Message.Length > 0) { var text = Paint.Text(e.Message, 11.5, "#B4BDCD"); text.TextWrapping = TextWrapping.Wrap; text.MaxHeight = 50; text.Margin = new(0, 6, 0, 0); stack.Children.Add(text); }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 10, 0, 0) };
        foreach (var choice in e.Actions) buttons.Children.Add(new Press(choice.Label, () => backend.Respond(decision.Id, choice.Id), choice == e.Actions[0]) { Margin = new(0, 0, 8, 0) });
        stack.Children.Add(buttons);
        return new Border { Tag = decision.Id, Background = Paint.Brush("#14FFC46B"), BorderBrush = Paint.Brush("#40FFC46B"), BorderThickness = new(1), CornerRadius = new(14), Padding = new(10, 10, 10, 12), Margin = new(10, 6, 10, 4), Child = stack };
    }
    Border EventRow(IslandEvent e)
    {
        var grid = new Grid(); grid.ColumnDefinitions.Add(new() { Width = new(32) }); grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) }); grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grid.Children.Add(new Image { Source = AgentIcons.Get(IconOf(e)), Width = 22, Height = 22, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; words.Children.Add(Paint.Text(e.Source == "system" ? e.SourceLabel + " · " + e.Title : TitleOf(e), 12, "#E9EDF6", true));
        if (e.Message.Length > 0) words.Children.Add(Paint.Text(e.Message.Replace('\n', ' '), 11, "#8E99AD")); Grid.SetColumn(words, 1); grid.Children.Add(words);
        var time = Paint.Text(Ago(e.Timestamp), 10.5, "#6F7A8E"); time.Margin = new(10, 0, 0, 0); Grid.SetColumn(time, 2); grid.Children.Add(time);
        var row = new Border { Tag = e.Id, Child = grid, Background = Brushes.Transparent, CornerRadius = new(11), Padding = new(10, 5, 10, 5), Margin = new(10, 0, 10, 0), MinHeight = 40, Cursor = Cursors.Hand };
        row.MouseEnter += (_, _) => row.Background = Paint.Brush("#12FFFFFF"); row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, args) => { args.Handled = true; Jump(backend.TargetOf(e)); };
        row.MouseRightButtonUp += (_, args) => { args.Handled = true; backend.DeleteEvent(e.Id); }; row.ToolTip = "点击打开，右键移除";
        return row;
    }
    static string TitleOf(IslandEvent e) => Lasted(e.Context.Number("seconds")) is { Length: > 0 } lasted ? $"{e.Title} · 用时 {lasted}" : e.Title;
    static string IconOf(IslandEvent e) => e.Context.Text("icon", e.Source);
    static string Ago(string timestamp)
    {
        if (!DateTimeOffset.TryParse(timestamp, out var at)) return "";
        var passed = DateTimeOffset.UtcNow - at;
        return passed.TotalMinutes < 1 ? "刚刚" : passed.TotalHours < 1 ? $"{(int)passed.TotalMinutes} 分钟前" : at.LocalDateTime.Date == DateTime.Now.Date ? at.LocalDateTime.ToString("HH:mm", CultureInfo.InvariantCulture) : at.LocalDateTime.ToString("M-d HH:mm", CultureInfo.InvariantCulture);
    }
    // Everything that moves does so only while it is seen.
    void UpdateLife()
    {
        foreach (var row in hoverRows) row.Breathe(mode == "hover");
        foreach (var row in workspaceRows) row.Breathe(mode == "workspace");
        hoverStand.Play(hoverRows.FirstOrDefault()?.Agent, mode == "hover"); workspaceStand.Play(workspaceRows.FirstOrDefault()?.Agent, mode == "workspace");
        noticePet.SetState(noticeEvent?.Type is "success" or "notification" ? "working" : "waiting", mode == "notice");
    }
    void Jump(Target target)
    {
        ChangeMode(RestMode);
        _ = Task.Run(() => { if (!Win32.Activate(target)) Dispatcher.BeginInvoke(() => { ChangeMode("workspace"); Toast("没有找到可以打开的窗口"); }); });
    }
    void Toast(string message) { statusText.Text = message; statusText.Visibility = Visibility.Visible; ChangeMode(mode); statusTimer.Stop(); statusTimer.Start(); }
}
