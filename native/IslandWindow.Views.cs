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
    readonly StackPanel compactLine = new(), hoverList = new(), workspaceAgents = new(), workspaceCards = new(), workspaceEvents = new();
    readonly StackPanel resting = new() { Orientation = Orientation.Horizontal, Margin = new(18, 11, 18, 11) };
    // The pixel companion: beside the first agent, on a notice, in the compact capsule, or alone on the empty card.
    readonly PixelCompanion companion = new(), compactPet = new(), noticePet = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new(12, 0, 0, 0) };
    readonly TextBlock compactText = Paint.Text("", 11.5, "#E9EDF6", true), recentHeader = Paint.Text("最近", 11, "#7F8A9E");
    readonly Image noticeIcon = new() { Width = 36, Height = 36 };
    readonly Ellipse noticeBadge = new() { Width = 11, Height = 11, Stroke = Paint.Brush("#0E1014"), StrokeThickness = 2, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, -3, -3) };
    readonly TextBlock noticeTitle = Paint.Text("", 13.5, "#F6F8FC", true), noticeText = Paint.Text("", 12, "#A9B3C5");
    readonly Meter noticeMeter = new("5h") { VerticalAlignment = VerticalAlignment.Center, Margin = new(14, 0, 0, 0) };
    readonly Border dragGrip = new() { Height = 14, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, VerticalAlignment = VerticalAlignment.Top };
    readonly TextBlock statusText = Paint.Text("", 11, "#A9B3C5");
    readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromSeconds(3) };

    // One running agent: who, doing what, and what is left of its limits.
    sealed class AgentRow : Grid
    {
        readonly Image icon = new() { Width = 30, Height = 30 };
        readonly TextBlock name = Paint.Text("", 13.5, "#F6F8FC", true), detail = Paint.Text("", 11.5, "#97A2B6"), none = Paint.Text("暂无额度数据", 11, "#6F7A8E");
        readonly Ellipse dot = new() { Width = 6, Height = 6, Margin = new(7, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        readonly Meter five, week;
        readonly StackPanel limits = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        public bool OnHover { get; }
        public Agent? Agent { get; private set; }
        public (string Five, string Week) Reading => (five.Reading, week.Reading);
        public bool HasLimits => limits.Visibility == Visibility.Visible;
        public FrameworkElement Limits => limits;
        public double Shown { set { five.Shown = value; week.Shown = value; } }
        public AgentRow(bool onHover)
        {
            OnHover = onHover; Background = Brushes.Transparent; Margin = new(16, 0, 16, 0); Height = onHover ? 46 : 56;
            five = new("5h", !onHover); week = new("本周", !onHover) { Margin = new(12, 0, 0, 0) };
            ColumnDefinitions.Add(new() { Width = new(42) }); ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) }); ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            icon.HorizontalAlignment = HorizontalAlignment.Left; icon.VerticalAlignment = VerticalAlignment.Center; Children.Add(icon);
            var title = new DockPanel { LastChildFill = false }; title.Children.Add(name); title.Children.Add(dot);
            copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 14, 0) }; copy.Children.Add(title); detail.Margin = new(0, 2, 0, 0); copy.Children.Add(detail); SetColumn(copy, 1); Children.Add(copy);
            limits.Children.Add(five); limits.Children.Add(week); SetColumn(limits, 2); Children.Add(limits); SetColumn(none, 2); Children.Add(none);
        }
        public void Show(Agent agent, Usage? usage)
        {
            if (Agent?.Id != agent.Id) icon.Source = AgentIcons.Get(agent.Id);
            Agent = agent; name.Text = agent.Label;
            var state = agent.TaskState; var reports = agent.Id is "claude" or "codex";
            dot.Fill = Paint.Brush(state.Status switch { "waiting" => "#FFC46B", "working" => "#5FE3A8", _ => "#4B5567" });
            detail.Text = state.Status switch { "waiting" => "等待你处理" + (state.Message.Length > 0 ? " · " + state.Message : ""), "working" => (state.ActiveCount > 1 ? $"{state.ActiveCount} 个任务 · " : "") + (state.Message.Length > 0 ? state.Message : "工作中"), _ => reports ? "空闲" : "运行中" };
            var windows = usage?.Windows; limits.Visibility = windows == null ? Visibility.Collapsed : Visibility.Visible; none.Visibility = windows == null ? Visibility.Visible : Visibility.Collapsed;
            five.Show(windows?.FirstOrDefault(w => w.Id == "primary")); week.Show(windows?.FirstOrDefault(w => w.Id == "secondary"));
        }
        public bool ShowsResets => five.ResetText.Length > 0 && week.ResetText.Length > 0;
        public bool Breathing => dot.HasAnimatedProperties;
        public PixelCompanion? Pet { get; private set; }
        readonly StackPanel copy;
        // The companion stands by the first agent and acts out its state.
        public void Accompany(bool lead)
        {
            if (lead == (Pet?.Visibility == Visibility.Visible)) return;
            if (Pet == null) { Pet = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 14, 0) }; SetColumn(Pet, 1); Children.Add(Pet); }
            Pet.Visibility = lead ? Visibility.Visible : Visibility.Collapsed; copy.Margin = new(0, 0, lead ? 50 : 14, 0);
        }
        public void Play(bool visible) => Pet?.SetState(Agent?.TaskState.Status is "waiting" or "working" ? Agent.TaskState.Status : "idle", visible && Pet.Visibility == Visibility.Visible);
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
        resting.Children.Add(companion); var idle = Paint.Text("现在没有正在运行的 Agent", 12.5, "#B4BDCD"); idle.Margin = new(12, 0, 0, 0); resting.Children.Add(idle);
        var hoverRoot = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = hoverList, Padding = new(0, 8, 0, 8) };

        var card = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand };
        card.ColumnDefinitions.Add(new() { Width = new(66) }); card.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) }); card.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var badge = new Grid { Width = 36, Height = 36, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new(18, 0, 0, 0) }; badge.Children.Add(noticeIcon); badge.Children.Add(noticeBadge); card.Children.Add(badge);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 14, 0, 15) }; words.Children.Add(noticeTitle);
        noticeText.TextWrapping = TextWrapping.Wrap; noticeText.MaxHeight = 34; noticeText.Margin = new(0, 3, 0, 0); words.Children.Add(noticeText); Grid.SetColumn(words, 1); card.Children.Add(words);
        var side = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; side.Children.Add(noticePet); side.Children.Add(noticeMeter); Grid.SetColumn(side, 2); card.Children.Add(side); card.ColumnDefinitions.Add(new() { Width = new(18) });

        var sheet = new Grid { Background = Brushes.Transparent };
        dragGrip.Child = new Border { Width = 32, Height = 3, CornerRadius = new(1.5), Background = Paint.Brush("#3DFFFFFF"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var stack = new StackPanel { Margin = new(0, 14, 0, 10) }; stack.Children.Add(workspaceAgents); stack.Children.Add(workspaceCards);
        var header = new DockPanel { Margin = new(18, 8, 16, 4) }; clearEvents = new Press("清空", backend.ClearEvents) { Padding = new(8, 2, 8, 3), CornerRadius = new(7), Background = Brushes.Transparent }; ((TextBlock)clearEvents.Child).FontSize = 11; ((TextBlock)clearEvents.Child).Foreground = Paint.Brush("#8E99AD"); ((TextBlock)clearEvents.Child).FontWeight = FontWeights.Normal; DockPanel.SetDock(clearEvents, Dock.Right); header.Children.Add(clearEvents); header.Children.Add(recentHeader); stack.Children.Add(header);
        events = new ScrollViewer { Content = workspaceEvents, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, MaxHeight = 178, Focusable = false };
        // The list fades out where it goes on.
        var fade = new Border { Height = 26, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Background = Paint.Gradient("#000B0C0F", "#0B0C0F") }; events.ScrollChanged += (_, _) => fade.Visibility = events.ScrollableHeight - events.VerticalOffset > 2 ? Visibility.Visible : Visibility.Collapsed;
        var list = new Grid(); list.Children.Add(events); list.Children.Add(fade); stack.Children.Add(list);
        statusText.Margin = new(18, 4, 18, 0); statusText.Visibility = Visibility.Collapsed; stack.Children.Add(statusText);
        statusTimer.Tick += (_, _) => { statusTimer.Stop(); statusText.Visibility = Visibility.Collapsed; if (mode == "workspace") ChangeMode(mode); };
        sheet.Children.Add(stack); sheet.Children.Add(dragGrip);
        compactView = new() { Root = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = compactLine, Padding = new(10, 0, 13, 0) } };
        hoverView = new() { Root = hoverRoot }; noticeView = new() { Root = card }; workspaceView = new() { Root = sheet };
    }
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
    (string, string) colours;
    void UpdateViews()
    {
        var agents = backend.Agents; var lead = agents.FirstOrDefault(); var pending = backend.Pending;
        var waiting = pending.Length > 0 || lead?.TaskState.Status == "waiting"; var working = lead?.TaskState.Status == "working";
        // At rest the line alone says it: amber needs you, the agent's own colour is at work, grey is idle.
        var line = waiting ? "#FFC46B" : working ? AgentCatalog.Accent(lead!.Id) : "#4A5160"; var light = lead == null ? "#8FA6FF" : AgentCatalog.Accent(lead.Id);
        if (colours != (line, light))
        {
            colours = (line, light); tint.Fill = Paint.Brush(line); var accent = (Color)ColorConverter.ConvertFromString(light);
            glow.Fill = new RadialGradientBrush(Color.FromArgb(34, accent.R, accent.G, accent.B), Color.FromArgb(0, accent.R, accent.G, accent.B));
        }
        if (mode == "hidden") return;
        FillRows(hoverList, hoverRows, agents, true); FillCompact(agents, waiting);
        if (mode == "workspace") FillWorkspace(agents, pending);
    }
    void FillRows(StackPanel list, List<AgentRow> rows, Agent[] agents, bool onHover)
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
            if (rows.Count == 0) { if (resting.Parent is Panel old) old.Children.Remove(resting); list.Children.Add(resting); }
        }
        for (var i = 0; i < shown.Length; i++) { rows[i].Show(shown[i], backend.UsageOf(shown[i].Id)); rows[i].Accompany(i == 0); }
    }
    void FillCompact(Agent[] agents, bool waiting)
    {
        compactLine.Orientation = Side ? Orientation.Vertical : Orientation.Horizontal; ((Border)compactLine.Parent!).Padding = Side ? new(0, 10, 0, 10) : new(9, 0, 13, 0);
        compactLine.Children.Clear(); if (!Side) compactLine.Children.Add(compactPet); compactPet.Margin = new(0, 0, agents.Length == 0 ? 2 : 7, 0);
        compactPet.SetState(waiting ? "waiting" : agents.FirstOrDefault()?.TaskState.Status == "working" ? "working" : "idle", false); // may stay on screen for hours: a pose, not a dance
        foreach (var agent in agents.Take(3)) compactLine.Children.Add(new Image { Source = AgentIcons.Get(agent.Id), Width = 20, Height = 20, Margin = Side ? new(0, 2, 0, 2) : new(0, 0, 5, 0), Opacity = agent.TaskState.Status == "idle" && agents[0].TaskState.Status != "idle" ? .45 : 1 });
        if (Side) return;
        var usage = agents.Length == 0 ? null : backend.UsageOf(agents[0].Id)?.Windows.FirstOrDefault(w => w.Id == "primary");
        compactText.Text = agents.Length == 0 ? "没有运行中的 Agent" : (waiting ? "等你处理" : agents[0].TaskState.Status == "working" ? "工作中" : "空闲") + (usage is { Reset: false } ? $" · {usage.RemainingPercent:0}%" : "");
        compactText.Margin = new(agents.Length == 0 ? 4 : 2, 0, 0, 0); compactLine.Children.Add(compactText);
    }
    void FillNotice(IslandEvent e)
    {
        noticeIcon.Source = AgentIcons.Get(e.Source); noticeBadge.Fill = Paint.Brush(e.Type switch { "success" => "#5FE3A8", "warning" => "#FFC46B", "error" => "#FF7B72", _ => "#8FA6FF" });
        noticeBadge.Visibility = e.Source == "system" ? Visibility.Collapsed : Visibility.Visible;
        noticeTitle.Text = e.SourceLabel + " · " + e.Title; noticeText.Text = e.Message.Replace('\n', ' ').Trim(); noticeText.Visibility = noticeText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        var window = backend.UsageOf(e.Source)?.Windows.FirstOrDefault(w => w.Id == "primary"); noticeMeter.Show(window); noticeMeter.Visibility = window == null ? Visibility.Collapsed : Visibility.Visible;
    }
    void FillWorkspace(Agent[] agents, Decision[] pending)
    {
        FillRows(workspaceAgents, workspaceRows, agents, false);
        workspaceCards.Children.Clear(); foreach (var decision in pending) workspaceCards.Children.Add(DecisionCard(decision));
        var recent = backend.Recent; workspaceEvents.Children.Clear(); foreach (var e in recent) workspaceEvents.Children.Add(EventRow(e));
        events.MaxHeight = Math.Clamp(366 - 56 * Math.Min(4, agents.Length) - 122 * pending.Length, 70, 178); // the list gives way to what matters more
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
        return new Border { Tag = decision.Id, Background = Paint.Brush("#14FFC46B"), BorderBrush = Paint.Brush("#40FFC46B"), BorderThickness = new(1), CornerRadius = new(14), Padding = new(12, 10, 12, 12), Margin = new(14, 6, 14, 4), Child = stack };
    }
    Border EventRow(IslandEvent e)
    {
        var grid = new Grid(); grid.ColumnDefinitions.Add(new() { Width = new(32) }); grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) }); grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grid.Children.Add(new Image { Source = AgentIcons.Get(e.Source), Width = 22, Height = 22, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; words.Children.Add(Paint.Text(e.Source == "system" ? e.SourceLabel + " · " + e.Title : e.Title, 12, "#E9EDF6", true));
        if (e.Message.Length > 0) words.Children.Add(Paint.Text(e.Message.Replace('\n', ' '), 11, "#8E99AD")); Grid.SetColumn(words, 1); grid.Children.Add(words);
        var time = Paint.Text(Ago(e.Timestamp), 10.5, "#6F7A8E"); time.Margin = new(10, 0, 0, 0); Grid.SetColumn(time, 2); grid.Children.Add(time);
        var row = new Border { Tag = e.Id, Child = grid, Background = Brushes.Transparent, CornerRadius = new(11), Padding = new(8, 5, 10, 5), Margin = new(8, 0, 8, 0), MinHeight = 40, Cursor = Cursors.Hand };
        row.MouseEnter += (_, _) => row.Background = Paint.Brush("#12FFFFFF"); row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, args) => { args.Handled = true; Jump(backend.TargetOf(e)); };
        row.MouseRightButtonUp += (_, args) => { args.Handled = true; backend.DeleteEvent(e.Id); }; row.ToolTip = "点击打开，右键移除";
        return row;
    }
    static string Ago(string timestamp)
    {
        if (!DateTimeOffset.TryParse(timestamp, out var at)) return "";
        var passed = DateTimeOffset.UtcNow - at;
        return passed.TotalMinutes < 1 ? "刚刚" : passed.TotalHours < 1 ? $"{(int)passed.TotalMinutes} 分钟前" : at.LocalDateTime.Date == DateTime.Now.Date ? at.LocalDateTime.ToString("HH:mm", CultureInfo.InvariantCulture) : at.LocalDateTime.ToString("M-d HH:mm", CultureInfo.InvariantCulture);
    }
    // Everything that moves does so only while it is seen.
    void UpdateLife()
    {
        companion.SetState("idle", mode == "hover" && hoverRows.Count == 0);
        foreach (var row in hoverRows) { row.Breathe(mode == "hover"); row.Play(mode == "hover"); }
        foreach (var row in workspaceRows) { row.Breathe(mode == "workspace"); row.Play(mode == "workspace"); }
        noticePet.SetState(noticeEvent?.Type is "success" or "notification" ? "working" : "waiting", mode == "notice");
    }
    void Jump(Target target)
    {
        ChangeMode(RestMode);
        _ = Task.Run(() => { if (!Win32.Activate(target)) Dispatcher.BeginInvoke(() => { ChangeMode("workspace"); Toast("没有找到可以打开的窗口"); }); });
    }
    void Toast(string message) { statusText.Text = message; statusText.Visibility = Visibility.Visible; ChangeMode(mode); statusTimer.Stop(); statusTimer.Start(); }
}
