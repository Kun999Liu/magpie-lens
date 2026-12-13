using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Rectangle = System.Drawing.Rectangle;

internal sealed class StatusStripWindow : IDisposable
{
    private const double RowHeight = 31;
    private const double CardGap = 8;
    private static readonly Size Unconstrained = new Size(double.PositiveInfinity, double.PositiveInfinity);
    private static readonly Brush HitSurface = ColorBrush("#01000000");
    private static readonly Brush MeterFill = ColorBrush("#777BEC");
    private static readonly ControlTemplate PlainButton = CreateButtonTemplate();
    private readonly Canvas root = new Canvas();
    private readonly Canvas surface = new Canvas();
    private readonly Border backplate = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7) };
    private readonly ScaleTransform scale = new ScaleTransform();
    private readonly Button[] buttons = new Button[4];
    private readonly Border[] frames = new Border[4];
    private readonly TextBlock[] captions = new TextBlock[4];
    private readonly StatusGlyph[] glyphs = new StatusGlyph[4];
    private readonly Rect[] targets = new Rect[4];
    private readonly Forms.Timer dismissTimer = new Forms.Timer { Interval = 32 };
    private HwndSource source;
    private StatusView view;
    private Theme theme;
    private Border card;
    private Rect cardTarget = Rect.Empty;
    private int selected = -1;
    private int pressed = -1;
    private Rectangle client;
    private Rectangle bounds;
    private int dpi;

    internal bool Visible { get; private set; }

    internal StatusStripWindow()
    {
        AutomationProperties.SetName(root, "用量状态栏");
        TextElement.SetFontFamily(root, new FontFamily("Segoe UI, Microsoft YaHei UI"));
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(root, TextRenderingMode.Grayscale);
        surface.RenderTransform = scale;
        backplate.IsHitTestVisible = false;
        surface.Children.Add(backplate);
        root.Children.Add(surface);
        for (int index = 0; index < buttons.Length; index++) AddButton(index);
        dismissTimer.Tick += DismissOnOutsideInput;
    }

    internal void Present(Rectangle client, int dpi, StatusView view, bool dark)
    {
        dpi = Math.Max(96, dpi);
        if (view == null || view.Items == null || view.Items.Length != buttons.Length ||
            client.Width < BadgePlacement.Scale(80, dpi) || client.Height < BadgePlacement.Scale(31, dpi))
        {
            Hide();
            return;
        }
        Theme nextTheme = dark ? Theme.Dark : Theme.Light;
        if (Visible && this.client == client && this.dpi == dpi && this.view == view && theme == nextTheme) return;
        if (this.view != null && this.view.ChatId != view.ChatId) ResetSelection();
        this.client = client;
        this.dpi = dpi;
        this.view = view;
        theme = nextTheme;
        if (source == null)
        {
            var settings = new HwndSourceParameters("Magpie 用量状态栏") {
            PositionX = client.Left, PositionY = client.Bottom - BadgePlacement.Scale(BadgePlacement.AboveComposerOffset, dpi), Width = 1, Height = 1,
                WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x08000080,
                UsesPerPixelOpacity = true, HwndSourceHook = WindowMessage, AcquireHwndFocusInMenuMode = false
            };
            source = new HwndSource(settings);
            source.SizeToContent = SizeToContent.Manual;
            source.RootVisual = root;
            source.DpiChanged += delegate { root.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(RestoreBoundsAfterDpiChange)); };
        }
        Arrange();
    }

    internal void Hide()
    {
        ResetSelection();
        if (Visible) ShowWindow(source.Handle, 0);
        Visible = false;
    }

    public void Dispose()
    {
        Hide();
        dismissTimer.Dispose();
        if (source != null) source.Dispose();
        source = null;
    }

    private void AddButton(int index)
    {
        var glyph = new StatusGlyph(index, 15) { Margin = new Thickness(0, 0, 6, 0) };
        DockPanel.SetDock(glyph, Dock.Left);
        var caption = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Typography.SetNumeralAlignment(caption, FontNumeralAlignment.Tabular);
        var content = new DockPanel();
        content.Children.Add(glyph);
        content.Children.Add(caption);
        var frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Child = content };
        var button = new Button { Content = frame, Template = PlainButton, Height = RowHeight,
            Focusable = false, IsTabStop = false, Cursor = Cursors.Hand };
        glyphs[index] = glyph;
        captions[index] = caption;
        frames[index] = frame;
        buttons[index] = button;
        button.MouseEnter += delegate { PaintButton(index); };
        button.MouseLeave += delegate { PaintButton(index); };
        button.Click += delegate { Select(index == selected ? -1 : index); };
        surface.Children.Add(button);
    }

    private static ControlTemplate CreateButtonTemplate()
    {
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ContentControl.ContentProperty));
        return new ControlTemplate(typeof(Button)) { VisualTree = presenter };
    }

    private void PaintButton(int index)
    {
        if (theme == null) return;
        bool hot = selected == index || buttons[index].IsMouseOver;
        frames[index].Background = hot ? theme.Hover : HitSurface;
        frames[index].BorderBrush = hot ? theme.Line : Brushes.Transparent;
    }

    private void ResetSelection()
    {
        selected = -1;
        pressed = -1;
        dismissTimer.Stop();
        if (card != null) surface.Children.Remove(card);
        card = null;
        cardTarget = Rect.Empty;
    }

    private void Select(int index)
    {
        if (!Visible) return;
        ResetSelection();
        selected = index;
        Arrange();
        if (selected >= 0) dismissTimer.Start();
    }

    private void Arrange()
    {
        double ratio = dpi / 96.0;
        int physicalWidth = Math.Min(BadgePlacement.Scale(660, dpi), client.Width);
        double width = physicalWidth / ratio;
        double inset = 8, gap = 12;
        double[] widths = MeasureItems(8, false);
        if (widths.Sum() + 2 * inset + 3 * gap > width)
        {
            inset = 2;
            gap = 2;
            widths = MeasureItems(3, false);
            if (widths.Sum() + 2 * inset + 3 * gap > width) widths = MeasureItems(3, true);
        }
        double available = width - 2 * inset - 3 * gap;
        double remaining = available;
        int left = buttons.Length;
        foreach (int index in Enumerable.Range(0, buttons.Length).OrderBy(item => widths[item]))
        {
            widths[index] = Math.Min(widths[index], remaining / left);
            remaining -= widths[index];
            left--;
        }
        double durationSpace = Math.Min(remaining, Math.Max(0, 130 - widths[2]));
        double spare = (remaining - durationSpace) / buttons.Length;
        double cursor = inset;
        for (int index = 0; index < buttons.Length; index++)
        {
            double extra = spare + (index == 2 ? durationSpace : 0);
            targets[index] = new Rect(cursor + extra / 2, 0, widths[index], RowHeight);
            buttons[index].Width = widths[index];
            Canvas.SetLeft(buttons[index], targets[index].X);
            cursor += widths[index] + extra + gap;
        }

        if (card != null) surface.Children.Remove(card);
        card = null;
        cardTarget = Rect.Empty;
        double rowTop = 0;
        double maxHeight = client.Height / ratio - BadgePlacement.AboveComposerOffset - RowHeight - CardGap - 12;
        if (selected >= 0 && maxHeight > 30)
        {
            double cardWidth = Math.Min(280, width - 2 * inset);
            card = CreateCard(view.Items[selected], cardWidth, maxHeight);
            card.Measure(new Size(cardWidth, maxHeight));
            double cardHeight = Math.Ceiling(card.DesiredSize.Height);
            double cardLeft = targets[selected].X;
            if (selected == 1) cardLeft += (targets[selected].Width - cardWidth) / 2;
            if (selected > 1) cardLeft += targets[selected].Width - cardWidth;
            cardLeft = Math.Max(inset, Math.Min(cardLeft, width - inset - cardWidth));
            cardTarget = new Rect(cardLeft, 0, cardWidth, cardHeight);
            Canvas.SetLeft(card, cardLeft);
            surface.Children.Add(card);
            rowTop = cardHeight + CardGap;
        }
        for (int index = 0; index < buttons.Length; index++)
        {
            targets[index].Y = rowTop;
            Canvas.SetTop(buttons[index], rowTop);
            PaintButton(index);
        }
        surface.Width = width;
        surface.Height = rowTop + RowHeight;
        backplate.Width = width;
        backplate.Height = RowHeight;
        backplate.Background = theme.Surface;
        backplate.BorderBrush = theme.Line;
        Canvas.SetLeft(backplate, 0);
        Canvas.SetTop(backplate, rowTop);
        int height = (int)Math.Round(surface.Height * ratio, MidpointRounding.AwayFromZero);
        Rectangle next = BadgePlacement.AboveComposer(client, new System.Drawing.Size(physicalWidth, height), dpi);
        if (!Visible || bounds != next)
        {
            bounds = next;
            DesktopWindow.MoveWithoutActivation(source.Handle, next);
        }
        Visible = true;
        UpdateScale();
    }

    private double[] MeasureItems(double padding, bool compact)
    {
        var widths = new double[buttons.Length];
        for (int index = 0; index < buttons.Length; index++)
        {
            StatusItem item = view.Items[index];
            string caption = item.Caption ?? "—";
            captions[index].Text = compact ? caption.Replace(" tok · ", " · ").Replace("缓存命中 ", "").Replace("总耗时 ", "") : caption;
            captions[index].Foreground = theme.Secondary;
            glyphs[index].Update(theme.Icon, item.Fraction);
            AutomationProperties.SetName(buttons[index], item.Title + " " + caption);
            frames[index].Padding = new Thickness(padding, 0, padding, 0);
            captions[index].Measure(Unconstrained);
            widths[index] = Math.Ceiling(captions[index].DesiredSize.Width + glyphs[index].Width +
                glyphs[index].Margin.Right + 2 * (padding + 1));
        }
        return widths;
    }

    private Border CreateCard(StatusItem item, double width, double maxHeight)
    {
        var body = new StackPanel();
        var title = new DockPanel();
        var glyph = new StatusGlyph(selected, 14) { Margin = new Thickness(0, 0, 6, 0) };
        glyph.Update(theme.Icon, item.Fraction);
        DockPanel.SetDock(glyph, Dock.Left);
        title.Children.Add(glyph);
        title.Children.Add(CardText(item.Title, theme.Text, 13, FontWeights.SemiBold));
        double contentWidth = Math.Max(1, width - 30);
        body.Children.Add(Pair(title, item.Summary, 13, contentWidth));
        body.Children.Add(new Border { Height = 1, Background = theme.Line, Margin = new Thickness(0, 8, 0, 6) });
        if (selected == 3)
        {
            double fraction = item.Fraction.GetValueOrDefault();
            double length = double.IsNaN(fraction) ? 0 : Math.Max(0, Math.Min(1, fraction));
            var fill = new Border { Width = length * contentWidth, Background = MeterFill,
                HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2) };
            body.Children.Add(new Border { Height = 4, Background = theme.Track, CornerRadius = new CornerRadius(2),
                Margin = new Thickness(0, 2, 0, 6), Child = fill });
        }
        if (item.Details != null)
            foreach (KeyValuePair<string, string> detail in item.Details)
            {
                var row = Pair(CardText(detail.Key, theme.Secondary, 12, FontWeights.Normal), detail.Value, 12, contentWidth);
                row.Margin = new Thickness(0, 3, 0, 3);
                body.Children.Add(row);
            }
        var scroll = new ScrollViewer { Content = body, Focusable = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var frame = new Border { Width = width, MaxHeight = maxHeight, Padding = new Thickness(14, 11, 14, 10),
            Background = theme.Surface, BorderBrush = theme.Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Child = scroll };
        AutomationProperties.SetName(frame, item.Title);
        return frame;
    }

    private Grid Pair(FrameworkElement label, string value, double size, double contentWidth)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(label);
        var text = CardText(value, theme.Text, size, FontWeights.Medium);
        text.MaxWidth = contentWidth * 0.56;
        text.Margin = new Thickness(8, 0, 0, 0);
        text.TextAlignment = TextAlignment.Right;
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        return grid;
    }

    private static TextBlock CardText(string value, Brush color, double size, FontWeight weight)
    {
        var text = new TextBlock { Text = value ?? "—", FontSize = size, FontWeight = weight, Foreground = color,
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        return text;
    }

    private void RestoreBoundsAfterDpiChange()
    {
        if (!Visible || source == null || source.IsDisposed) return;
        DesktopWindow.MoveWithoutActivation(source.Handle, bounds);
        UpdateScale();
    }

    private void UpdateScale()
    {
        if (source == null || source.IsDisposed) return;
        Matrix device = source.CompositionTarget.TransformToDevice;
        scale.ScaleX = dpi / (96 * device.M11);
        scale.ScaleY = dpi / (96 * device.M22);
    }

    private IntPtr WindowMessage(IntPtr window, int message, IntPtr parameter, IntPtr position, ref bool handled)
    {
        const int mouseActivate = 0x21, hitTest = 0x84, buttonDown = 0x201, buttonUp = 0x202, doubleClick = 0x203;
        const int cancelMode = 0x1f, mouseLeave = 0x2a3;
        if (message == mouseActivate)
        {
            handled = true;
            return new IntPtr(3);
        }
        if (message == hitTest)
        {
            handled = true;
            int packed = unchecked((int)position.ToInt64());
            return new IntPtr(IsInteractive(unchecked((short)packed), unchecked((short)(packed >> 16))) ? 1 : -1);
        }
        if (Visible && (message == buttonDown || message == doubleClick || message == buttonUp))
        {
            int packed = unchecked((int)position.ToInt64());
            var local = new Point(unchecked((short)packed) * 96.0 / dpi, unchecked((short)(packed >> 16)) * 96.0 / dpi);
            int hit = Array.FindIndex(targets, area => area.Contains(local));
            if (message != buttonUp)
            {
                pressed = hit;
                handled = hit >= 0;
            }
            else if (pressed >= 0)
            {
                handled = true;
                int original = pressed;
                pressed = -1;
                if (original == hit) buttons[hit].RaiseEvent(new RoutedEventArgs(Button.ClickEvent, buttons[hit]));
            }
        }
        if (message == cancelMode || message == mouseLeave) pressed = -1;
        return IntPtr.Zero;
    }

    private bool IsInteractive(int screenX, int screenY)
    {
        if (!Visible || !bounds.Contains(screenX, screenY)) return false;
        var local = new Point((screenX - bounds.Left) * 96.0 / dpi, (screenY - bounds.Top) * 96.0 / dpi);
        return cardTarget.Contains(local) || Array.Exists(targets, area => area.Contains(local));
    }

    private void DismissOnOutsideInput(object sender, EventArgs args)
    {
        if (KeyDown(0x1B)) Select(-1);
        else if (KeyDown(1) || KeyDown(2) || KeyDown(4))
        {
            System.Drawing.Point pointer = Forms.Cursor.Position;
            if (!IsInteractive(pointer.X, pointer.Y)) Select(-1);
        }
    }

    private static bool KeyDown(int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; }

    private static SolidColorBrush ColorBrush(string value)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        brush.Freeze();
        return brush;
    }

    private sealed class Theme
    {
        internal static readonly Theme Light = new Theme("#24252A", "#606167", "#74757A", "#FFFFFF", "#DCDDE0", "#F3F3F4", "#E8E8ED");
        internal static readonly Theme Dark = new Theme("#E9E9ED", "#ACACB2", "#A1A1A8", "#262629", "#414146", "#323236", "#45454A");
        internal readonly Brush Text, Secondary, Icon, Surface, Line, Hover, Track;

        private Theme(string text, string secondary, string icon, string surface, string line, string hover, string track)
        {
            Text = ColorBrush(text); Secondary = ColorBrush(secondary); Icon = ColorBrush(icon); Surface = ColorBrush(surface);
            Line = ColorBrush(line); Hover = ColorBrush(hover); Track = ColorBrush(track);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
}
