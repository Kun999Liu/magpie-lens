using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Forms.Integration;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

internal sealed class Dashboard
{
    private static readonly Brush WindowBrush = BrushColor("#17191E");
    private static readonly Brush PanelBrush = BrushColor("#202329");
    private static readonly Brush PanelRaisedBrush = BrushColor("#292C33");
    private static readonly Brush LineBrush = BrushColor("#343840");
    private static readonly Brush TextBrush = BrushColor("#F1F2F4");
    private static readonly Brush SecondaryBrush = BrushColor("#B1B5BE");
    private static readonly Brush AccentBrush = BrushColor("#AC9BFF");
    private static readonly Brush TealBrush = BrushColor("#55D6BC");
    private static readonly Brush MutedBrush = BrushColor("#9297A1");
    private static readonly Brush WarningBrush = BrushColor("#F2B36D");

    private readonly string usagePath;
    private readonly CodexChats chats;
    private readonly Action<Guid> pin;
    private readonly Window window;
    private readonly DispatcherTimer refreshTimer;
    private readonly TrendChart trendChart = new TrendChart();
    private readonly TextBlock pinStatus = new TextBlock();
    private readonly TextBlock rangeSummary = new TextBlock();
    private readonly TextBlock message = new TextBlock();
    private readonly StackPanel modelRows = new StackPanel();
    private readonly StackPanel sessionRows = new StackPanel();
    private readonly TextBlock[] metricValues = new TextBlock[5];
    private readonly TextBlock[] metricCaptions = new TextBlock[5];
    private readonly Button[] rangeButtons = new Button[3];
    private readonly int[] ranges = { 7, 30, 0 };
    private Task<DashboardSnapshot> pending;
    private DashboardSnapshot snapshot;
    private DataDiagnostics diagnostics;
    private Guid filterThread;
    private Guid pinnedThread;
    private int selectedRange = 7;
    private bool closing;

    internal Dashboard(string usagePath, CodexChats chats, Action<Guid> pin)
    {
        this.usagePath = usagePath;
        this.chats = chats;
        this.pin = pin;
        window = BuildWindow();
        ElementHost.EnableModelessKeyboardInterop(window);
        refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        refreshTimer.Tick += OnRefreshTick;
        window.Closing += OnWindowClosing;
        window.Closed += delegate { refreshTimer.Stop(); };
        UpdatePinStatus();
    }

    internal void Open()
    {
        closing = false;
        if (!window.IsVisible)
            window.Show();
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Activate();
        RefreshNow();
        if (!refreshTimer.IsEnabled)
            refreshTimer.Start();
    }

    internal void SetPin(Guid threadId)
    {
        pinnedThread = threadId;
        UpdatePinStatus();
    }

    internal void SetDiagnostics(DataDiagnostics value)
    {
        diagnostics = value;
        UpdateFooter();
    }

    internal void Close()
    {
        closing = true;
        refreshTimer.Stop();
        window.Close();
    }

    private Window BuildWindow()
    {
        var result = new Window {
            Title = "Magpie Lens",
            Width = 1130,
            Height = 790,
            MinWidth = 900,
            MinHeight = 650,
            Background = WindowBrush,
            Foreground = TextBrush,
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
            FontSize = 13,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            SnapsToDevicePixels = true,
            Icon = LensIcon.CreateSource()
        };
        result.Resources.Add(typeof(ScrollBar), ScrollBarStyle());
        var root = new Grid { Margin = new Thickness(24, 20, 24, 20) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Children.Add(BuildHeader());
        var metrics = BuildMetrics();
        Grid.SetRow(metrics, 1);
        root.Children.Add(metrics);
        var content = BuildContent();
        Grid.SetRow(content, 2);
        root.Children.Add(content);
        var footer = new Grid { Margin = new Thickness(2, 12, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        message.Text = "正在读取本机用量记录。";
        message.FontSize = 11;
        message.Foreground = MutedBrush;
        message.TextTrimming = TextTrimming.CharacterEllipsis;
        message.Margin = new Thickness(0, 0, 12, 0);
        footer.Children.Add(message);
        var footerNote = new TextBlock {
            Text = "本地只读 · 数据保留在此电脑",
            FontSize = 11,
            Foreground = MutedBrush,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(footerNote, 1);
        footer.Children.Add(footerNote);
        Grid.SetRow(footer, 3);
        root.Children.Add(footer);
        result.Content = root;
        return result;
    }

    private UIElement BuildHeader()
    {
        var header = new Grid { Margin = new Thickness(0, 0, 0, 16) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var brand = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        var brandIcon = new Border {
            Width = 42,
            Height = 42,
            CornerRadius = new CornerRadius(12),
            Background = BrushColor("#2C283B"),
            BorderBrush = BrushColor("#49405F"),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 12, 0),
            Child = Glyph(7, 24, AccentBrush)
        };
        DockPanel.SetDock(brandIcon, Dock.Left);
        brand.Children.Add(brandIcon);
        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(new TextBlock {
            Text = "Codex 用量透镜",
            FontSize = 24,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextBrush,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        pinStatus.FontSize = 12;
        pinStatus.Margin = new Thickness(1, 6, 0, 0);
        pinStatus.TextTrimming = TextTrimming.CharacterEllipsis;
        title.Children.Add(pinStatus);
        brand.Children.Add(title);
        header.Children.Add(brand);
        var actions = new StackPanel {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        actions.Children.Add(StyleButton("自动跟随", PanelRaisedBrush, SecondaryBrush, OnAutoClick, 86));
        var pinButton = StyleButton("固定所选", AccentBrush, WindowBrush, OnPinClick, 86);
        pinButton.Margin = new Thickness(6, 0, 0, 0);
        actions.Children.Add(pinButton);
        Grid.SetColumn(actions, 1);
        header.Children.Add(actions);
        return header;
    }

    private UIElement BuildMetrics()
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        for (int index = 0; index < 5; index++)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var card = BuildMetricCard(index);
            Grid.SetColumn(card, index);
            row.Children.Add(card);
        }
        return row;
    }

    private Border BuildMetricCard(int index)
    {
        string[] labels = { "总 Token", "成功请求", "输出速度", "缓存命中", "首 Token" };
        int[] icons = { 1, 4, 0, 5, 6 };
        Brush[] colors = { AccentBrush, TealBrush, BrushColor("#80B8FF"), AccentBrush, BrushColor("#FFB56E") };
        var content = new StackPanel();
        var heading = new DockPanel();
        var icon = Glyph(icons[index], 14, colors[index]);
        icon.Margin = new Thickness(0, 0, 6, 0);
        DockPanel.SetDock(icon, Dock.Left);
        heading.Children.Add(icon);
        heading.Children.Add(new TextBlock {
            Text = labels[index],
            FontSize = 12,
            Foreground = SecondaryBrush,
            VerticalAlignment = VerticalAlignment.Center
        });
        content.Children.Add(heading);
        metricValues[index] = new TextBlock {
            Text = "—",
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextBrush,
            Margin = new Thickness(0, 7, 0, 3),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        content.Children.Add(metricValues[index]);
        metricCaptions[index] = new TextBlock {
            Text = "等待本机记录",
            FontSize = 11,
            Foreground = MutedBrush,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        content.Children.Add(metricCaptions[index]);
        var card = new Border {
            Background = PanelBrush,
            BorderBrush = LineBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 11, 12, 11),
            Margin = new Thickness(index == 0 ? 0 : 4, 0, index == 4 ? 0 : 4, 0),
            Child = content
        };
        return card;
    }

    private UIElement BuildContent()
    {
        var content = new Grid();
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.55, GridUnitType.Star) });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var trend = BuildTrendPanel();
        Grid.SetRow(trend, 0);
        content.Children.Add(trend);
        var lists = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        lists.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        lists.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var models = BuildListPanel("模型分布", "按 Token 用量排序", modelRows, 9);
        var sessions = BuildListPanel("最近会话", "选择会话查看单独记录", sessionRows, 10);
        models.Margin = new Thickness(0, 0, 6, 0);
        sessions.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(sessions, 1);
        lists.Children.Add(models);
        lists.Children.Add(sessions);
        Grid.SetRow(lists, 1);
        content.Children.Add(lists);
        return content;
    }

    private UIElement BuildTrendPanel()
    {
        var panel = Panel("Token 用量趋势", 8);
        var layout = (Grid)panel.Child;
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var top = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rangeSummary.Text = "输出 Token 与缓存使用";
        rangeSummary.Foreground = SecondaryBrush;
        rangeSummary.FontSize = 12;
        rangeSummary.VerticalAlignment = VerticalAlignment.Center;
        rangeSummary.TextTrimming = TextTrimming.CharacterEllipsis;
        rangeSummary.Margin = new Thickness(0, 0, 8, 0);
        top.Children.Add(rangeSummary);
        var rangesPanel = new StackPanel {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        string[] labels = { "7 日", "30 日", "全部" };
        for (int index = 0; index < ranges.Length; index++)
        {
            int selected = ranges[index];
            var button = StyleButton(labels[index], PanelRaisedBrush, SecondaryBrush,
                delegate { selectedRange = selected; UpdateDashboard(); }, 53);
            button.Height = 29;
            button.FontSize = 11;
            button.Margin = new Thickness(index == 0 ? 0 : 5, 0, 0, 0);
            rangeButtons[index] = button;
            rangesPanel.Children.Add(button);
        }
        Grid.SetColumn(rangesPanel, 1);
        top.Children.Add(rangesPanel);
        Grid.SetRow(top, 1);
        layout.Children.Add(top);

        var legend = new StackPanel {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 6)
        };
        AddLegend(legend, "未缓存输入", TrendChart.UncachedBrush);
        AddLegend(legend, "缓存读取", TrendChart.CachedBrush);
        AddLegend(legend, "输出", TrendChart.OutputBrush);
        Grid.SetRow(legend, 2);
        layout.Children.Add(legend);
        trendChart.Margin = new Thickness(-4, 0, 0, -2);
        Grid.SetRow(trendChart, 3);
        layout.Children.Add(trendChart);
        return panel;
    }

    private static Border BuildListPanel(string title, string description, StackPanel rows, int icon)
    {
        var panel = Panel(title, icon);
        var layout = (Grid)panel.Child;
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var caption = new TextBlock {
            Text = description,
            FontSize = 11,
            Foreground = SecondaryBrush,
            Margin = new Thickness(0, 0, 0, 10)
        };
        Grid.SetRow(caption, 1);
        layout.Children.Add(caption);
        rows.Margin = new Thickness(0, 0, 10, 0);
        var scroll = new ScrollViewer {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = rows
        };
        Grid.SetRow(scroll, 2);
        layout.Children.Add(scroll);
        return panel;
    }

    private static Border Panel(string title, int icon)
    {
        var layout = new Grid { Margin = new Thickness(16) };
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var heading = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
        var glyph = Glyph(icon, 17, SecondaryBrush);
        glyph.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(glyph, Dock.Left);
        heading.Children.Add(glyph);
        heading.Children.Add(new TextBlock {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextBrush,
            VerticalAlignment = VerticalAlignment.Center
        });
        layout.Children.Add(heading);
        var card = new Border {
            Background = PanelBrush,
            BorderBrush = LineBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Child = layout
        };
        return card;
    }

    private static StatusGlyph Glyph(int index, double size, Brush color)
    {
        var glyph = new StatusGlyph(index, size) { HorizontalAlignment = HorizontalAlignment.Center };
        glyph.Update(color, null);
        return glyph;
    }

    private static void AddLegend(Panel parent, string text, Brush color)
    {
        var item = new StackPanel {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 15, 0)
        };
        item.Children.Add(new Border {
            Width = 7,
            Height = 7,
            Background = color,
            CornerRadius = new CornerRadius(4),
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        item.Children.Add(new TextBlock { Text = text, FontSize = 11, Foreground = SecondaryBrush });
        parent.Children.Add(item);
    }

    private static Style ScrollBarStyle()
    {
        const string markup = @"
            <Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                   xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>
                <Setter Property='Width' Value='9'/>
                <Setter Property='Template'>
                    <Setter.Value>
                        <ControlTemplate TargetType='ScrollBar'>
                            <ControlTemplate.Resources>
                                <Style TargetType='RepeatButton'>
                                    <Setter Property='Focusable' Value='False'/>
                                    <Setter Property='Template'>
                                        <Setter.Value>
                                            <ControlTemplate TargetType='RepeatButton'>
                                                <Border Background='Transparent'/>
                                            </ControlTemplate>
                                        </Setter.Value>
                                    </Setter>
                                </Style>
                            </ControlTemplate.Resources>
                            <Track x:Name='PART_Track' Orientation='Vertical' IsDirectionReversed='True'>
                                <Track.DecreaseRepeatButton>
                                    <RepeatButton Command='ScrollBar.PageUpCommand'/>
                                </Track.DecreaseRepeatButton>
                                <Track.Thumb>
                                    <Thumb>
                                        <Thumb.Template>
                                            <ControlTemplate TargetType='Thumb'>
                                                <Border Background='#555B68' CornerRadius='3' Margin='1,0'/>
                                            </ControlTemplate>
                                        </Thumb.Template>
                                    </Thumb>
                                </Track.Thumb>
                                <Track.IncreaseRepeatButton>
                                    <RepeatButton Command='ScrollBar.PageDownCommand'/>
                                </Track.IncreaseRepeatButton>
                            </Track>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>";
        return (Style)XamlReader.Parse(markup);
    }

    private static Button StyleButton(string text, Brush background, Brush foreground, RoutedEventHandler click, double width)
    {
        var button = new Button {
            Content = text,
            Width = width,
            Height = 36,
            Padding = new Thickness(12, 0, 12, 0),
            Background = background,
            Foreground = foreground,
            BorderThickness = new Thickness(0),
            FontWeight = FontWeights.SemiBold,
            Cursor = System.Windows.Input.Cursors.Hand,
            Focusable = true,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Template = ButtonTemplate()
        };
        button.Click += click;
        return button;
    }

    private static ControlTemplate ButtonTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ContentControl.ContentProperty));
        content.SetValue(ContentPresenter.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        content.SetValue(ContentPresenter.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
        border.AppendChild(content);
        return new ControlTemplate(typeof(Button)) { VisualTree = border };
    }

    private static Brush BrushColor(string value)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        brush.Freeze();
        return brush;
    }

    private void OnPinClick(object sender, RoutedEventArgs args)
    {
        if (filterThread == Guid.Empty)
        {
            message.Text = "先从最近会话中选择一个会话。";
            return;
        }
        pin(filterThread);
        SetPin(filterThread);
        message.Text = "当前会话已固定。";
    }

    private void OnAutoClick(object sender, RoutedEventArgs args)
    {
        pin(Guid.Empty);
        SetPin(Guid.Empty);
        message.Text = "状态栏将自动跟随最近会话。";
    }

    private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs args)
    {
        if (!closing)
        {
            args.Cancel = true;
            window.Hide();
        }
        else
            refreshTimer.Stop();
    }

    private void OnRefreshTick(object sender, EventArgs args)
    {
        if (pending != null && pending.IsCompleted)
        {
            if (pending.Status == TaskStatus.RanToCompletion)
                ApplySnapshot(pending.Result);
            else if (pending.IsFaulted)
            {
                pending.Exception.Handle(error => true);
                message.Text = "读取本机用量记录时遇到问题。";
            }
            pending = null;
        }
        if (pending == null && window.IsVisible)
            pending = Task.Run(new Func<DashboardSnapshot>(ReadSnapshot));
    }

    private void RefreshNow()
    {
        if (pending == null)
            pending = Task.Run(new Func<DashboardSnapshot>(ReadSnapshot));
    }

    private DashboardSnapshot ReadSnapshot()
    {
        try
        {
            List<UsageRecord> records = UsageHistory.Read(usagePath);
            List<ChatSession> sessions = chats.ReadRecentSessions(12);
            return new DashboardSnapshot(records, sessions, null);
        }
        catch (IOException) { return new DashboardSnapshot(new List<UsageRecord>(), new List<ChatSession>(), "无法读取 Magpie 用量日志。"); }
        catch (UnauthorizedAccessException) { return new DashboardSnapshot(new List<UsageRecord>(), new List<ChatSession>(), "没有读取 Magpie 用量日志的权限。"); }
        catch (Exception) { return new DashboardSnapshot(new List<UsageRecord>(), new List<ChatSession>(), "本地用量记录暂时无法读取。"); }
    }

    private void ApplySnapshot(DashboardSnapshot value)
    {
        snapshot = value;
        if (filterThread != Guid.Empty && !snapshot.Sessions.Any(session => session.ThreadId == filterThread))
            filterThread = Guid.Empty;
        UpdatePinStatus();
        UpdateDashboard();
        UpdateFooter();
    }

    private void UpdateFooter()
    {
        if (snapshot == null)
            return;
        if (diagnostics == null)
        {
            message.Text = snapshot.Error ?? string.Format(CultureInfo.CurrentCulture,
                "每 2 秒读取一次 · {0:N0} 条请求 · 正在检查本轮数据", snapshot.Records.Count);
            message.ToolTip = snapshot.Error;
            message.Foreground = snapshot.Error == null ? MutedBrush : WarningBrush;
            return;
        }
        message.Text = snapshot.Error ?? diagnostics.Summary;
        message.ToolTip = (snapshot.Error == null ? string.Empty : snapshot.Error + "\n")
            + diagnostics.Details + "\n用量记录：" + snapshot.Records.Count.ToString("N0", CultureInfo.CurrentCulture)
            + " · 最近会话：" + snapshot.Sessions.Count.ToString("N0", CultureInfo.CurrentCulture);
        message.Foreground = snapshot.Error != null || diagnostics.HasIssues ? WarningBrush : MutedBrush;
    }

    private void UpdatePinStatus()
    {
        if (pinStatus == null)
            return;
        if (pinnedThread == Guid.Empty)
        {
            pinStatus.Text = "自动跟随最近会话";
            pinStatus.Foreground = SecondaryBrush;
            return;
        }
        ChatSession session = snapshot == null ? null : snapshot.Sessions.FirstOrDefault(item => item.ThreadId == pinnedThread);
        pinStatus.Text = "已固定 · " + Truncate(session == null ? "指定会话" : session.Title, 28);
        pinStatus.Foreground = TealBrush;
    }

    private void UpdateDashboard()
    {
        for (int index = 0; index < ranges.Length; index++)
        {
            rangeButtons[index].Background = ranges[index] == selectedRange ? AccentBrush : PanelRaisedBrush;
            rangeButtons[index].Foreground = ranges[index] == selectedRange ? WindowBrush : SecondaryBrush;
        }
        if (snapshot == null)
            return;
        List<UsageRecord> filtered = FilteredRecords();
        UsageTotals totals = UsageTotals.From(filtered);
        long totalTokens = UsageHistory.AddNonnegative(totals.Input, totals.Output);
        SetMetric(0, totalTokens >= 100000000 ? Compact(totalTokens) : totalTokens.ToString("N0", CultureInfo.CurrentCulture),
            "输入 " + Compact(totals.Input) + " · 输出 " + Compact(totals.Output));
        metricValues[0].ToolTip = totalTokens.ToString("N0", CultureInfo.CurrentCulture) + " tok";
        metricCaptions[0].ToolTip = string.Format(CultureInfo.CurrentCulture, "输入 {0:N0} · 输出 {1:N0}", totals.Input, totals.Output);
        SetMetric(1, totals.Count.ToString("N0", CultureInfo.CurrentCulture), "Codex Responses 请求");
        SetMetric(2, FormatRate(totals.Rate), "输出 Token ÷ 请求耗时");
        SetMetric(3, totals.HitRate.HasValue ? (totals.HitRate.Value * 100).ToString("0.0", CultureInfo.CurrentCulture) + "%" : "—",
            "缓存读取 ÷ 输入 Token");
        SetMetric(4, totals.MedianTTFT.HasValue ? FormatMilliseconds(totals.MedianTTFT.Value) : "—", "首 Token 延迟中位数");
        rangeSummary.Text = GetRangeTitle(filtered.Count, totals);
        trendChart.Periods = BuildPeriods(filtered);
        UpdateModels(filtered);
        UpdateRecentSessions();
        trendChart.InvalidateVisual();
    }

    private List<UsageRecord> FilteredRecords()
    {
        IEnumerable<UsageRecord> records = snapshot.Records;
        if (filterThread != Guid.Empty)
            records = records.Where(record => record.ThreadId == filterThread);
        if (selectedRange > 0)
        {
            DateTime first = DateTime.Today.AddDays(1 - selectedRange);
            records = records.Where(record => record.Time.Date >= first && record.Time.Date <= DateTime.Today);
        }
        return records.ToList();
    }

    private List<ChartPeriod> BuildPeriods(List<UsageRecord> records)
    {
        if (selectedRange > 0)
        {
            DateTime first = DateTime.Today.AddDays(1 - selectedRange);
            var daily = records.GroupBy(record => record.Time.Date).ToDictionary(group => group.Key, TotalFor);
            var periods = new List<ChartPeriod>();
            for (int day = 0; day < selectedRange; day++)
            {
                DateTime date = first.AddDays(day);
                UsageTotals total;
                if (!daily.TryGetValue(date, out total)) total = new UsageTotals();
                periods.Add(ChartPeriod.From(date.ToString("MM/dd", CultureInfo.CurrentCulture), total,
                    date.ToString("yyyy/MM/dd", CultureInfo.CurrentCulture)));
            }
            return periods;
        }

        DateTime today = DateTime.Today;
        DateTime earliest = records.Count == 0 ? today : records.Min(record => record.Time.Date);
        if ((today - earliest).TotalDays > 60)
        {
            return records.GroupBy(record => new DateTime(record.Time.Year, record.Time.Month, 1))
                .OrderBy(group => group.Key)
                .Select(group => ChartPeriod.From(group.Key.ToString("yy/MM", CultureInfo.CurrentCulture), TotalFor(group),
                    group.Key.ToString("yyyy/MM", CultureInfo.CurrentCulture)))
                .ToList();
        }
        var allDaily = records.GroupBy(record => record.Time.Date).ToDictionary(group => group.Key, TotalFor);
        var result = new List<ChartPeriod>();
        for (DateTime day = earliest; day <= today; day = day.AddDays(1))
        {
            UsageTotals total;
            if (!allDaily.TryGetValue(day, out total)) total = new UsageTotals();
            result.Add(ChartPeriod.From(day.ToString("MM/dd", CultureInfo.CurrentCulture), total,
                day.ToString("yyyy/MM/dd", CultureInfo.CurrentCulture)));
        }
        return result;
    }

    private static UsageTotals TotalFor(IEnumerable<UsageRecord> records)
    {
        return UsageTotals.From(records.ToList());
    }

    private string GetRangeTitle(int count, UsageTotals totals)
    {
        string scope = selectedRange == 7 ? "近 7 日" : selectedRange == 30 ? "近 30 日" : "全部记录";
        return string.Format(CultureInfo.CurrentCulture, "{0} · {1:N0} 次请求 · 缓存读取 {2}",
            scope, count, totals.Cached.ToString("N0", CultureInfo.CurrentCulture));
    }

    private void UpdateModels(List<UsageRecord> records)
    {
        modelRows.Children.Clear();
        var models = records.GroupBy(record => string.IsNullOrWhiteSpace(record.Model) ? "未知模型" : record.Model)
            .Select(group => new ModelTotal(group.Key, group.Aggregate(0L, (sum, record) =>
                UsageHistory.AddNonnegative(sum, UsageHistory.AddNonnegative(record.Input, record.Output)))))
            .OrderByDescending(model => model.Tokens).Take(6).ToList();
        if (models.Count == 0)
        {
            modelRows.Children.Add(EmptyState("当前范围没有模型记录。"));
            return;
        }
        long maximum = Math.Max(1, models[0].Tokens);
        foreach (ModelTotal model in models)
            modelRows.Children.Add(BuildModelRow(model, maximum));
    }

    private UIElement BuildModelRow(ModelTotal model, long maximum)
    {
        var row = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var title = new Grid();
        title.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        title.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        title.Children.Add(new TextBlock {
            Text = model.Name,
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            Foreground = TextBrush,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        var count = new TextBlock {
            Text = Compact(model.Tokens),
            ToolTip = model.Tokens.ToString("N0", CultureInfo.CurrentCulture) + " tok",
            Margin = new Thickness(10, 0, 0, 0),
            FontSize = 12,
            Foreground = SecondaryBrush
        };
        Grid.SetColumn(count, 1);
        title.Children.Add(count);
        row.Children.Add(title);
        var track = new Grid { Height = 5, Margin = new Thickness(0, 5, 0, 0) };
        double fraction = (double)model.Tokens / maximum;
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(fraction, GridUnitType.Star) });
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - fraction, GridUnitType.Star) });
        var background = new Border { Background = LineBrush, CornerRadius = new CornerRadius(3) };
        Grid.SetColumnSpan(background, 2);
        track.Children.Add(background);
        track.Children.Add(new Border {
            Background = model.Name.StartsWith("gpt", StringComparison.OrdinalIgnoreCase) ? AccentBrush : TealBrush,
            CornerRadius = new CornerRadius(3)
        });
        row.Children.Add(track);
        return row;
    }

    private void UpdateRecentSessions()
    {
        sessionRows.Children.Clear();
        sessionRows.Children.Add(BuildSessionRow(null));
        if (snapshot.Sessions.Count == 0)
            sessionRows.Children.Add(EmptyState("没有找到可用的 Codex 会话。"));
        foreach (ChatSession session in snapshot.Sessions.Take(8))
            sessionRows.Children.Add(BuildSessionRow(session));
    }

    private UIElement BuildSessionRow(ChatSession session)
    {
        Guid id = session == null ? Guid.Empty : session.ThreadId;
        string title = session == null ? "全部会话" : string.IsNullOrWhiteSpace(session.Title) ? "未命名会话" : session.Title;
        string project = session == null ? "查看本机所有已记录会话" : session.Project;
        string updated = session == null ? "" : FormatUpdated(session.UpdatedAtMs);
        var content = new Grid();
        content.Margin = new Thickness(11, 8, 10, 8);
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var labels = new StackPanel();
        labels.Children.Add(new TextBlock {
            Text = title,
            FontSize = 12,
            FontWeight = id == filterThread ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = id == filterThread ? TextBrush : SecondaryBrush,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (!string.IsNullOrWhiteSpace(project))
            labels.Children.Add(new TextBlock {
                Text = project,
                FontSize = 11,
                Foreground = MutedBrush,
                Margin = new Thickness(0, 3, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        content.Children.Add(labels);
        var time = new TextBlock {
            Text = updated,
            FontSize = 11,
            Foreground = MutedBrush,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(8, 2, 0, 0)
        };
        Grid.SetColumn(time, 1);
        content.Children.Add(time);
        var button = new Button {
            Content = content,
            ToolTip = title,
            Background = id == filterThread ? PanelRaisedBrush : Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 3),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Template = ButtonTemplate(),
            Cursor = System.Windows.Input.Cursors.Hand,
            Tag = id
        };
        button.Click += delegate {
            filterThread = id;
            UpdateDashboard();
            message.Text = id == Guid.Empty ? "显示全部会话记录。" : "已筛选所选会话。";
        };
        return button;
    }

    private static UIElement EmptyState(string text)
    {
        return new TextBlock {
            Text = text,
            FontSize = 11,
            Foreground = MutedBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(3, 12, 3, 12)
        };
    }

    private void SetMetric(int index, string value, string caption)
    {
        metricValues[index].Text = value;
        metricValues[index].ToolTip = value;
        metricCaptions[index].Text = caption;
    }

    private static string FormatRate(double? value)
    {
        return value.HasValue ? value.Value.ToString("N1", CultureInfo.CurrentCulture) + " tok/s" : "—";
    }

    internal static string Compact(long value)
    {
        if (value >= 1000000000)
            return (value / 1000000000.0).ToString("0.#", CultureInfo.CurrentCulture) + "B";
        if (value >= 1000000)
            return (value / 1000000.0).ToString("0.#", CultureInfo.CurrentCulture) + "M";
        if (value >= 1000)
            return (value / 1000.0).ToString("0.#", CultureInfo.CurrentCulture) + "K";
        return value.ToString(CultureInfo.CurrentCulture);
    }

    private static string FormatMilliseconds(double value)
    {
        return value < 1000 ? Math.Round(value).ToString("N0", CultureInfo.CurrentCulture) + " ms"
            : (value / 1000).ToString("0.00", CultureInfo.CurrentCulture) + " 秒";
    }

    private static string FormatUpdated(long? epochMilliseconds)
    {
        if (!epochMilliseconds.HasValue)
            return "";
        try
        {
            DateTime value = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                .AddMilliseconds(epochMilliseconds.Value).ToLocalTime();
            return value.Date == DateTime.Today ? value.ToString("HH:mm", CultureInfo.CurrentCulture)
                : value.ToString("MM/dd", CultureInfo.CurrentCulture);
        }
        catch (ArgumentOutOfRangeException) { return ""; }
    }

    private static string Truncate(string value, int length)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= length)
            return value ?? "";
        return value.Substring(0, Math.Max(1, length - 1)) + "…";
    }

    private sealed class DashboardSnapshot
    {
        internal readonly List<UsageRecord> Records;
        internal readonly List<ChatSession> Sessions;
        internal readonly string Error;

        internal DashboardSnapshot(List<UsageRecord> records, List<ChatSession> sessions, string error)
        {
            Records = records;
            Sessions = sessions;
            Error = error;
        }
    }

    private sealed class ModelTotal
    {
        internal readonly string Name;
        internal readonly long Tokens;

        internal ModelTotal(string name, long tokens)
        {
            Name = name;
            Tokens = tokens;
        }
    }
}
