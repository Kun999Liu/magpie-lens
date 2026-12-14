using System;
using System.Collections.Generic;
using System.Globalization;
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
    private const double RowHeight = 28;
    private const double CardGap = 8;
    private const double MinimumWindowWidth = 172;
    private const double MinimumItemWidth = 46;
    private const double WindowMargin = 6;
    private const double GripWidth = 28;
    private const double GripGap = 4;
    private static readonly Size Unconstrained = new Size(double.PositiveInfinity, double.PositiveInfinity);
    private static readonly Brush HitSurface = ColorBrush("#01000000");
    private static readonly Brush MeterFill = ColorBrush("#777BEC");
    private static readonly ControlTemplate PlainButton = CreateButtonTemplate();
    private readonly Canvas root = new Canvas();
    private readonly Canvas surface = new Canvas();
    private readonly Border backplate = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7) };
    private readonly Border grip = new Border { Width = GripWidth, Height = RowHeight, Cursor = Cursors.SizeAll, Background = HitSurface };
    private readonly List<Border> gripDots = new List<Border>();
    private readonly DockPosition position;
    private readonly ScaleTransform scale = new ScaleTransform();
    private readonly Button[] buttons = new Button[4];
    private readonly Border[] frames = new Border[4];
    private readonly TextBlock[] captions = new TextBlock[4];
    private readonly StatusGlyph[] glyphs = new StatusGlyph[4];
    private readonly Border[] dividers = new Border[3];
    private readonly Rect[] targets = new Rect[4];
    private readonly Forms.Timer dismissTimer = new Forms.Timer { Interval = 32 };
    private readonly Forms.Timer dragTimer = new Forms.Timer { Interval = 16 };
    private HwndSource source;
    private StatusView view;
    private Theme theme;
    private Border card;
    private Rect cardTarget = Rect.Empty;
    private Rect gripTarget = Rect.Empty;
    private int selected = -1;
    private int pressed = -1;
    private Rectangle client;
    private Rectangle workArea;
    private Rectangle hostBounds;
    private Rectangle bounds;
    private int dpi;
    private bool dragging;
    private System.Drawing.Point dragStart;
    private Rectangle dragBounds;
    private DateTime lastGripPress;
    private System.Drawing.Point lastGripPoint;

    internal bool Visible { get; private set; }

    internal StatusStripWindow(DockPosition position = null)
    {
        this.position = position ?? new DockPosition(null);
        AutomationProperties.SetName(root, "用量状态栏");
        TextElement.SetFontFamily(root, new FontFamily("Segoe UI, Microsoft YaHei UI"));
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(root, TextRenderingMode.Grayscale);
        surface.RenderTransform = scale;
        backplate.IsHitTestVisible = false;
        surface.Children.Add(backplate);
        var dots = new Canvas { Width = 8, Height = 12, IsHitTestVisible = false };
        for (int index = 0; index < 6; index++)
        {
            var dot = new Border { Width = 2, Height = 2, CornerRadius = new CornerRadius(1) };
            Canvas.SetLeft(dot, index % 2 * 5);
            Canvas.SetTop(dot, index / 2 * 5);
            dots.Children.Add(dot);
            gripDots.Add(dot);
        }
        grip.Child = dots;
        grip.ToolTip = "拖动调整位置；双击恢复自动停靠";
        AutomationProperties.SetName(grip, "拖动状态栏；双击恢复自动停靠");
        surface.Children.Add(grip);
        root.Children.Add(surface);
        for (int index = 0; index < buttons.Length; index++) AddButton(index);
        for (int index = 0; index < dividers.Length; index++)
        {
            dividers[index] = new Border { Width = 1, Height = 11, IsHitTestVisible = false };
            surface.Children.Add(dividers[index]);
        }
        dismissTimer.Tick += DismissOnOutsideInput;
        dragTimer.Tick += delegate {
            if (!dragging) return;
            UpdateDrag();
            if (!KeyDown(1)) EndDrag(true);
        };
    }

    internal void Present(Rectangle client, int dpi, StatusView view, bool dark, Rectangle workArea, Rectangle hostBounds)
    {
        if (dragging) return;
        dpi = Math.Max(96, dpi);
        double ratio = dpi / 96.0;
        if (view == null || view.Items == null || view.Items.Length != buttons.Length ||
            workArea.Width / ratio - 2 * WindowMargin < MinimumWindowWidth ||
            workArea.Height / ratio < RowHeight + 2 * WindowMargin || hostBounds.IsEmpty || hostBounds.Contains(workArea))
        {
            Hide();
            return;
        }
        Theme nextTheme = dark ? Theme.Dark : Theme.Light;
        if (Visible && this.client == client && this.workArea == workArea && this.hostBounds == hostBounds &&
            this.dpi == dpi && this.view == view && theme == nextTheme) return;
        if (this.view != null && this.view.ChatId != view.ChatId) ResetSelection();
        this.client = client;
        this.workArea = workArea;
        this.hostBounds = hostBounds;
        this.dpi = dpi;
        this.view = view;
        theme = nextTheme;
        if (source == null)
        {
            var settings = new HwndSourceParameters("Magpie 用量状态栏") {
                PositionX = client.Left, PositionY = client.Top, Width = 1, Height = 1,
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
        EndDrag(false);
        ResetSelection();
        if (Visible) ShowWindow(source.Handle, 0);
        Visible = false;
    }

    internal void ResetPosition()
    {
        bool refresh = Visible;
        EndDrag(false);
        position.Save(null);
        ResetSelection();
        if (refresh && source != null && view != null) Arrange();
    }

    public void Dispose()
    {
        Hide();
        dismissTimer.Dispose();
        dragTimer.Dispose();
        if (source != null) source.Dispose();
        source = null;
    }

    private void AddButton(int index)
    {
        var glyph = new StatusGlyph(index, 16) { Margin = new Thickness(0, 0, 6, 0) };
        DockPanel.SetDock(glyph, Dock.Left);
        var caption = new TextBlock { FontSize = 12, FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Typography.SetNumeralAlignment(caption, FontNumeralAlignment.Tabular);
        var content = new DockPanel { ClipToBounds = true };
        content.Children.Add(glyph);
        content.Children.Add(caption);
        var frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Child = content };
        var button = new Button { Content = frame, Template = PlainButton, Height = RowHeight,
            Focusable = false, IsTabStop = false, Cursor = Cursors.Hand };
        ToolTipService.SetInitialShowDelay(button, 250);
        ToolTipService.SetShowDuration(button, 10000);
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
        double maximumWidth = Math.Min(480, workArea.Width / ratio - 2 * WindowMargin);
        double inset = 4, gap = 4;
        double gripSpace = GripWidth + GripGap;
        double minimum = MinimumItemWidth;
        double[] widths = MeasureItems(7, false);
        if (widths.Sum() + 2 * inset + 3 * gap + gripSpace > maximumWidth)
        {
            widths = MeasureItems(4, true);
        }
        if (widths.Sum() + 2 * inset + 3 * gap + gripSpace > maximumWidth)
        {
            minimum = 30;
            for (int index = 0; index < buttons.Length; index++)
            {
                captions[index].Visibility = Visibility.Collapsed;
                glyphs[index].Margin = new Thickness(0);
                frames[index].Padding = new Thickness(6, 0, 6, 0);
                widths[index] = minimum;
            }
        }
        for (int index = 0; index < widths.Length; index++)
            widths[index] = Math.Max(minimum, widths[index]);
        int physicalWidth = (int)Math.Ceiling(
            Math.Min(maximumWidth, widths.Sum() + 2 * inset + 3 * gap + gripSpace) * ratio);
        double width = physicalWidth / ratio;
        double available = width - 2 * inset - 3 * gap - gripSpace;
        FitWidths(widths, available, minimum);
        double remaining = Math.Max(0, available - widths.Sum());
        double cursor = inset + gripSpace + Math.Max(0, remaining / 2);
        gripTarget = new Rect(inset, 0, GripWidth, RowHeight);
        for (int index = 0; index < buttons.Length; index++)
        {
            targets[index] = new Rect(cursor, 0, widths[index], RowHeight);
            buttons[index].Width = widths[index];
            Canvas.SetLeft(buttons[index], targets[index].X);
            cursor += widths[index] + gap;
        }

        Rectangle rowBounds;
        if (!OverlayPlacement.TryPlace(hostBounds, workArea,
            new System.Drawing.Size(physicalWidth, BadgePlacement.Scale((int)RowHeight, dpi)), dpi, position.Offset, out rowBounds))
        {
            Hide();
            return;
        }
        if (card != null) surface.Children.Remove(card);
        card = null;
        cardTarget = Rect.Empty;
        double rowTop = 0;
        double totalHeight = RowHeight;
        double above = Math.Max(0, (rowBounds.Top - workArea.Top) / ratio - CardGap - WindowMargin);
        double below = Math.Max(0, (workArea.Bottom - rowBounds.Bottom) / ratio - CardGap - WindowMargin);
        bool opensAbove = above >= below;
        if (rowBounds.Top >= hostBounds.Bottom && below >= 50) opensAbove = false;
        else if (rowBounds.Bottom <= hostBounds.Top && above >= 50) opensAbove = true;
        double maxHeight = opensAbove ? above : below;
        if (selected >= 0 && maxHeight >= 50)
        {
            double cardWidth = Math.Min(280, workArea.Width / ratio - 2 * WindowMargin - 2 * inset);
            double cardAreaWidth = Math.Max(width, cardWidth + 2 * inset);
            int cardAreaPhysicalWidth = (int)Math.Ceiling(cardAreaWidth * ratio);
            int cardAreaLeft = Math.Max(workArea.Left + BadgePlacement.Scale((int)WindowMargin, dpi),
                Math.Min(rowBounds.Left, workArea.Right - BadgePlacement.Scale((int)WindowMargin, dpi) - cardAreaPhysicalWidth));
            double rowLeft = (rowBounds.Left - cardAreaLeft) / ratio;
            gripTarget.X += rowLeft;
            for (int index = 0; index < buttons.Length; index++)
            {
                targets[index].X += rowLeft;
                Canvas.SetLeft(buttons[index], targets[index].X);
            }
            card = CreateCard(view.Items[selected], cardWidth, maxHeight);
            card.Measure(new Size(cardWidth, maxHeight));
            double cardHeight = Math.Ceiling(card.DesiredSize.Height);
            double cardLeft = targets[selected].X;
            if (selected == 1) cardLeft += (targets[selected].Width - cardWidth) / 2;
            if (selected > 1) cardLeft += targets[selected].Width - cardWidth;
            cardLeft = Math.Max(inset, Math.Min(cardLeft, cardAreaWidth - inset - cardWidth));
            double cardTop = opensAbove ? 0 : RowHeight + CardGap;
            cardTarget = new Rect(cardLeft, cardTop, cardWidth, cardHeight);
            Canvas.SetLeft(card, cardLeft);
            Canvas.SetTop(card, cardTop);
            surface.Children.Add(card);
            rowTop = opensAbove ? cardHeight + CardGap : 0;
            totalHeight += cardHeight + CardGap;
            width = cardAreaWidth;
            physicalWidth = cardAreaPhysicalWidth;
            rowBounds.X = cardAreaLeft;
        }
        for (int index = 0; index < buttons.Length; index++)
        {
            targets[index].Y = rowTop;
            Canvas.SetTop(buttons[index], rowTop);
            PaintButton(index);
        }
        for (int index = 0; index < dividers.Length; index++)
        {
            dividers[index].Background = theme.Line;
            Canvas.SetLeft(dividers[index], targets[index].Right + (gap - 1) / 2);
            Canvas.SetTop(dividers[index], rowTop + (RowHeight - dividers[index].Height) / 2);
        }
        gripTarget.Y = rowTop;
        Canvas.SetLeft(grip, gripTarget.X);
        Canvas.SetTop(grip, rowTop);
        foreach (Border dot in gripDots) dot.Background = theme.Secondary;
        surface.Width = width;
        surface.Height = totalHeight;
        double rowWidth = targets[buttons.Length - 1].Right - gripTarget.Left + 2 * inset;
        backplate.Width = rowWidth;
        backplate.Height = RowHeight;
        backplate.Background = theme.Surface;
        backplate.BorderBrush = theme.Line;
        Canvas.SetLeft(backplate, gripTarget.Left - inset);
        Canvas.SetTop(backplate, rowTop);
        int height = (int)Math.Round(surface.Height * ratio, MidpointRounding.AwayFromZero);
        Rectangle next = new Rectangle(rowBounds.Left,
            rowBounds.Top - (int)Math.Round(rowTop * ratio, MidpointRounding.AwayFromZero), physicalWidth, height);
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
            captions[index].Visibility = Visibility.Visible;
            glyphs[index].Margin = new Thickness(0, 0, 6, 0);
            captions[index].Text = ShortCaption(index, caption, compact);
            captions[index].Foreground = theme.Text;
            glyphs[index].Update(theme.Accents[index], item.Fraction);
            AutomationProperties.SetName(buttons[index], item.Title + " " + caption);
            buttons[index].ToolTip = new ToolTip { Content = item.Title + " · " + caption,
                Background = theme.Surface, Foreground = theme.Text, BorderBrush = theme.Line,
                Padding = new Thickness(9, 6, 9, 6), FontSize = 12 };
            frames[index].Padding = new Thickness(padding, 0, padding, 0);
            captions[index].Measure(Unconstrained);
            widths[index] = Math.Ceiling(captions[index].DesiredSize.Width + glyphs[index].Width +
                glyphs[index].Margin.Right + 2 * (padding + 1));
        }
        return widths;
    }

    private static void FitWidths(double[] widths, double available, double minimum)
    {
        for (int index = 0; index < widths.Length; index++)
            widths[index] = Math.Max(minimum, widths[index]);
        if (widths.Sum() <= available)
            return;

        var fixedWidth = new bool[widths.Length];
        int flexible = widths.Length;
        double remaining = available;
        while (flexible > 0)
        {
            double share = remaining / flexible;
            bool fixedAnItem = false;
            for (int index = 0; index < widths.Length; index++)
            {
                if (fixedWidth[index] || widths[index] > share)
                    continue;
                remaining -= widths[index];
                fixedWidth[index] = true;
                flexible--;
                fixedAnItem = true;
            }
            if (!fixedAnItem)
            {
                for (int index = 0; index < widths.Length; index++)
                    if (!fixedWidth[index]) widths[index] = share;
                break;
            }
        }
    }

    private static string ShortCaption(int index, string caption, bool compact)
    {
        if (index == 1)
        {
            if (caption == "— tok · 缓存命中 —") return "—";
            caption = caption.Replace(" tok · 缓存命中 ", " · 缓存 ");
            int percent = caption.LastIndexOf(' ');
            double value;
            if (percent >= 0 && caption.EndsWith("%", StringComparison.Ordinal)
                && double.TryParse(caption.Substring(percent + 1, caption.Length - percent - 2),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                caption = caption.Substring(0, percent + 1) + value.ToString("0", CultureInfo.InvariantCulture) + "%";
            return compact ? caption.Replace(" · 缓存 ", " · ") : caption;
        }
        if (index == 2) return caption.Replace("总耗时 ", "");
        if (index == 3) return compact ? caption : "上下文 " + caption;
        return caption;
    }

    private Border CreateCard(StatusItem item, double width, double maxHeight)
    {
        var body = new StackPanel();
        var title = new DockPanel();
        var glyph = new StatusGlyph(selected, 14) { Margin = new Thickness(0, 0, 6, 0) };
        glyph.Update(theme.Accents[selected], item.Fraction);
        DockPanel.SetDock(glyph, Dock.Left);
        title.Children.Add(glyph);
        title.Children.Add(CardText(item.Title, theme.Text, 13, FontWeights.SemiBold));
        double contentWidth = Math.Max(1, width - 30);
        body.Children.Add(title);
        var summary = CardText(item.Summary, theme.Text, 16, FontWeights.SemiBold);
        summary.Margin = new Thickness(0, 5, 0, 0);
        body.Children.Add(summary);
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
        const int cancelMode = 0x1f, mouseLeave = 0x2a3, mouseMove = 0x200, captureChanged = 0x215;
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
        if (dragging && (message == mouseMove || message == buttonUp))
        {
            UpdateDrag();
            if (message == buttonUp) EndDrag(true);
            handled = true;
            return IntPtr.Zero;
        }
        if (dragging && (message == captureChanged || message == cancelMode)) EndDrag(true);
        if (Visible && (message == buttonDown || message == doubleClick || message == buttonUp))
        {
            int packed = unchecked((int)position.ToInt64());
            var local = new Point(unchecked((short)packed) * 96.0 / dpi, unchecked((short)(packed >> 16)) * 96.0 / dpi);
            if (message != buttonUp && gripTarget.Contains(local))
            {
                System.Drawing.Point pointer = Forms.Cursor.Position;
                bool repeat = (DateTime.UtcNow - lastGripPress).TotalMilliseconds <= Forms.SystemInformation.DoubleClickTime &&
                    Math.Abs(pointer.X - lastGripPoint.X) <= Forms.SystemInformation.DoubleClickSize.Width / 2 &&
                    Math.Abs(pointer.Y - lastGripPoint.Y) <= Forms.SystemInformation.DoubleClickSize.Height / 2;
                lastGripPress = repeat ? DateTime.MinValue : DateTime.UtcNow;
                lastGripPoint = pointer;
                if (message == doubleClick || repeat) ResetPosition();
                else BeginDrag(pointer);
                handled = true;
                return IntPtr.Zero;
            }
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

    private void BeginDrag(System.Drawing.Point pointer)
    {
        ResetSelection();
        Arrange();
        if (!Visible) return;
        dragStart = pointer;
        dragBounds = bounds;
        dragging = true;
        SetCapture(source.Handle);
        dragTimer.Start();
    }

    private void UpdateDrag()
    {
        System.Drawing.Point pointer = Forms.Cursor.Position;
        Rectangle next = OverlayPlacement.Clamp(new Rectangle(dragBounds.Left + pointer.X - dragStart.X,
            dragBounds.Top + pointer.Y - dragStart.Y, dragBounds.Width, dragBounds.Height), workArea, dpi);
        if (next == bounds) return;
        bounds = next;
        DesktopWindow.MoveWithoutActivation(source.Handle, bounds);
    }

    private void EndDrag(bool save)
    {
        if (!dragging) return;
        dragging = false;
        dragTimer.Stop();
        if (save && bounds != dragBounds) position.Save(OverlayPlacement.OffsetFrom(hostBounds, bounds, dpi));
        ReleaseCapture();
    }

    private bool IsInteractive(int screenX, int screenY)
    {
        if (!Visible || !bounds.Contains(screenX, screenY)) return false;
        var local = new Point((screenX - bounds.Left) * 96.0 / dpi, (screenY - bounds.Top) * 96.0 / dpi);
        return gripTarget.Contains(local) || cardTarget.Contains(local) || Array.Exists(targets, area => area.Contains(local));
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
        internal static readonly Theme Light = new Theme("#51545C", "#737780", "#F6F7F9", "#E4E6EB", "#EBEEF3", "#E5E8EE",
            new[] { "#218E79", "#797584", "#797584", "#797584" });
        internal static readonly Theme Dark = new Theme("#C1C5CE", "#969BA6", "#1C1E23", "#30333B", "#292C34", "#3C414D",
            new[] { "#65CEB4", "#A3A5B6", "#A3A5B6", "#A3A5B6" });
        internal readonly Brush Text, Secondary, Surface, Line, Hover, Track;
        internal readonly Brush[] Accents;

        private Theme(string text, string secondary, string surface, string line, string hover, string track, string[] accents)
        {
            Text = ColorBrush(text); Secondary = ColorBrush(secondary); Surface = ColorBrush(surface);
            Line = ColorBrush(line); Hover = ColorBrush(hover); Track = ColorBrush(track);
            Accents = Array.ConvertAll(accents, ColorBrush);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern IntPtr SetCapture(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();
}
