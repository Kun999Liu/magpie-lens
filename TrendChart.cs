using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

internal sealed class ChartPeriod
{
    internal readonly DateTime Start;
    internal readonly DateTime End;
    internal readonly string Label;
    internal readonly string DetailLabel;
    internal readonly long UncachedInput;
    internal readonly long CachedInput;
    internal readonly long Output;
    internal readonly int Requests;

    private ChartPeriod(DateTime start, DateTime end, string label, string detailLabel,
        long uncachedInput, long cachedInput, long output, int requests)
    {
        Start = start;
        End = end;
        Label = label;
        DetailLabel = detailLabel;
        UncachedInput = uncachedInput;
        CachedInput = cachedInput;
        Output = output;
        Requests = requests;
    }

    internal static ChartPeriod From(DateTime start, DateTime end, string label,
        UsageTotals total, string detailLabel = null)
    {
        total = total ?? new UsageTotals();
        long input = Math.Max(0, total.Input);
        long cached = Math.Max(0, Math.Min(input, total.Cached));
        return new ChartPeriod(start, end, label ?? "", detailLabel ?? label ?? "", input - cached, cached,
            Math.Max(0, total.Output), Math.Max(0, total.Count));
    }

    internal long Total
    {
        get { return UsageHistory.AddNonnegative(UsageHistory.AddNonnegative(UncachedInput, CachedInput), Output); }
    }
}

internal sealed class TrendChart : FrameworkElement
{
    internal static readonly Brush UncachedBrush = FrozenBrush("#AC9BFF");
    internal static readonly Brush CachedBrush = FrozenBrush("#55D6BC");
    internal static readonly Brush OutputBrush = FrozenBrush("#FFB56E");

    private static readonly Brush GridBrush = FrozenBrush("#2B2E36");
    private static readonly Brush AxisBrush = FrozenBrush("#858894");
    private static readonly Brush HoverBrush = FrozenBrush("#232832");
    private static readonly Brush SelectedBrush = FrozenBrush("#302B42");
    private static readonly Brush TooltipBrush = FrozenBrush("#292D35");
    private static readonly Brush TooltipBorderBrush = FrozenBrush("#414650");
    private static readonly Brush PrimaryTextBrush = FrozenBrush("#ECEEF2");
    private static readonly Brush SecondaryTextBrush = FrozenBrush("#B1B5BF");
    private static readonly Brush TransparentBrush = FrozenBrush("#00000000");
    private static readonly Typeface Typeface = new Typeface("Segoe UI, Microsoft YaHei UI");
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private IList<ChartPeriod> periods = new List<ChartPeriod>();
    private int hovered = -1;
    private DateTime? selectedPeriodStart;

    internal event Action<ChartPeriod> PeriodSelected;

    internal DateTime? SelectedPeriodStart
    {
        get { return selectedPeriodStart; }
        set
        {
            selectedPeriodStart = value;
            InvalidateVisual();
        }
    }

    internal IList<ChartPeriod> Periods
    {
        get { return periods; }
        set
        {
            periods = value ?? new List<ChartPeriod>();
            hovered = IsMouseOver ? IndexAt(Mouse.GetPosition(this)) : -1;
            InvalidateVisual();
        }
    }

    internal TrendChart()
    {
        MinHeight = 130;
        SnapsToDevicePixels = true;
        Focusable = false;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseMove(MouseEventArgs args)
    {
        base.OnMouseMove(args);
        Point pointer = args.GetPosition(this);
        int next = IndexAt(pointer);
        if (hovered != next)
        {
            hovered = next;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs args)
    {
        base.OnMouseLeave(args);
        if (hovered >= 0)
        {
            hovered = -1;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs args)
    {
        base.OnMouseLeftButtonDown(args);
        int index = IndexAt(args.GetPosition(this));
        if (index < 0 || index >= periods.Count || periods[index] == null)
            return;
        Action<ChartPeriod> handler = PeriodSelected;
        if (handler != null)
            handler(periods[index]);
        args.Handled = true;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        double width = ActualWidth;
        double height = ActualHeight;
        if (width < 180 || height < 100)
            return;

        drawing.DrawRectangle(TransparentBrush, null, new Rect(0, 0, width, height));
        var plot = PlotBounds(width, height);
        DrawColumnHighlights(drawing, plot);
        long maximum = periods.Count == 0 ? 0 : periods.Max(period => period == null ? 0 : period.Total);
        if (maximum <= 0)
            DrawEmptyState(drawing, plot);
        else
        {
            double scale = Math.Pow(10, Math.Floor(Math.Log10((double)maximum)));
            double roundedMaximum = Math.Ceiling(maximum / scale) * scale;
            DrawGrid(drawing, plot, roundedMaximum);
            DrawBars(drawing, plot, roundedMaximum);
        }
        if (hovered >= 0 && hovered < periods.Count && periods[hovered] != null)
            DrawTooltip(drawing, plot, hovered, periods[hovered]);
    }

    private void DrawColumnHighlights(DrawingContext drawing, Rect plot)
    {
        if (periods.Count == 0)
            return;
        double step = plot.Width / periods.Count;
        for (int index = 0; index < periods.Count; index++)
        {
            ChartPeriod period = periods[index];
            if (period == null)
                continue;
            bool selected = selectedPeriodStart.HasValue && period.Start == selectedPeriodStart.Value;
            bool isHovered = hovered == index;
            if (!selected && !isHovered)
                continue;
            double inset = Math.Min(1, step / 4);
            var rect = new Rect(plot.Left + step * index + inset, plot.Top,
                Math.Max(0, step - inset * 2), plot.Height + 27);
            drawing.DrawRoundedRectangle(selected ? SelectedBrush : HoverBrush, null, rect, 4, 4);
            if (selected)
                drawing.DrawRoundedRectangle(null, new Pen(UncachedBrush, 1), rect, 4, 4);
        }
    }

    private void DrawGrid(DrawingContext drawing, Rect plot, double maximum)
    {
        var pen = new Pen(GridBrush, 1);
        for (int line = 0; line <= 4; line++)
        {
            double ratio = line / 4.0;
            double y = plot.Bottom - plot.Height * ratio;
            drawing.DrawLine(pen, new Point(plot.Left, y), new Point(plot.Right, y));
            string label = Abbreviate(maximum * ratio);
            DrawText(drawing, label, 10, AxisBrush, new Point(0, y - 7), plot.Left - 11,
                false, TextAlignment.Right);
        }
    }

    private void DrawBars(DrawingContext drawing, Rect plot, double maximum)
    {
        double step = plot.Width / periods.Count;
        double barWidth = Math.Min(28, step * 0.56);
        double radius = Math.Min(4, barWidth / 2);
        int labelStride = Math.Max(1, (int)Math.Ceiling(58 / Math.Max(1, step)));
        for (int index = 0; index < periods.Count; index++)
        {
            ChartPeriod period = periods[index];
            if (period == null)
                continue;
            double center = plot.Left + step * (index + 0.5);
            double x = center - barWidth / 2;
            double currentY = plot.Bottom;
            double rawTotal = (double)period.UncachedInput + period.CachedInput + period.Output;
            double stackHeight = period.Total <= 0 ? 0 : Math.Min(plot.Height,
                Math.Max(1, plot.Height * period.Total / maximum));
            double uncachedHeight = rawTotal <= 0 ? 0 : stackHeight * period.UncachedInput / rawTotal;
            double cachedHeight = rawTotal <= 0 ? 0 : stackHeight * period.CachedInput / rawTotal;
            double outputHeight = rawTotal <= 0 ? 0 : Math.Max(0, stackHeight - uncachedHeight - cachedHeight);
            if (stackHeight > 0)
            {
                var silhouette = new Rect(x, plot.Bottom - stackHeight, barWidth, stackHeight);
                drawing.PushClip(RoundedRectangle(silhouette, radius));
                DrawSegment(drawing, new Rect(x, currentY - uncachedHeight, barWidth, uncachedHeight), UncachedBrush);
                currentY -= uncachedHeight;
                DrawSegment(drawing, new Rect(x, currentY - cachedHeight, barWidth, cachedHeight), CachedBrush);
                currentY -= cachedHeight;
                DrawSegment(drawing, new Rect(x, currentY - outputHeight, barWidth, outputHeight), OutputBrush);
                drawing.Pop();
            }

            if (period.Total > 0 && periods.Count <= 10)
                DrawText(drawing, Abbreviate((double)period.Total), 10, PrimaryTextBrush,
                    new Point(center, Math.Max(2, plot.Bottom - stackHeight - 17)), 50, true);

            if ((periods.Count - index - 1) % labelStride == 0)
                DrawText(drawing, period.Label, 10, AxisBrush, new Point(center, plot.Bottom + 8), 56, true);
        }
    }

    private static void DrawSegment(DrawingContext drawing, Rect rect, Brush brush)
    {
        if (rect.Height <= 0.1 || rect.Width <= 0)
            return;
        drawing.DrawRectangle(brush, null, rect);
    }

    private void DrawTooltip(DrawingContext drawing, Rect plot, int index, ChartPeriod period)
    {
        double cardWidth = Math.Min(272, ActualWidth - 8);
        double cardHeight = Math.Min(124, ActualHeight - 6);
        if (cardWidth < 160 || cardHeight < 94)
            return;
        bool compact = cardHeight < 112;
        double step = plot.Width / periods.Count;
        double columnCenter = plot.Left + step * (index + 0.5);
        double left = columnCenter < ActualWidth / 2 ? columnCenter + 14 : columnCenter - cardWidth - 14;
        left = Math.Max(4, Math.Min(left, ActualWidth - cardWidth - 4));
        double top = Math.Max(3, Math.Min(plot.Top + 8, ActualHeight - cardHeight - 3));
        var box = new Rect(left, top, cardWidth, cardHeight);
        drawing.DrawRoundedRectangle(TooltipBorderBrush, null, box, 8, 8);
        drawing.DrawRoundedRectangle(TooltipBrush, null,
            new Rect(box.Left + 1, box.Top + 1, box.Width - 2, box.Height - 2), 7, 7);

        DrawText(drawing, period.DetailLabel, compact ? 10 : 11, SecondaryTextBrush,
            new Point(box.Left + 12, box.Top + (compact ? 6 : 9)), cardWidth - 24);
        DrawText(drawing, period.Total.ToString("N0", Invariant) + " tok", compact ? 12 : 14, PrimaryTextBrush,
            new Point(box.Left + 12, box.Top + (compact ? 20 : 25)), cardWidth - 24);
        DrawText(drawing, period.Requests.ToString("N0", Invariant) + " 次请求", compact ? 9 : 10, SecondaryTextBrush,
            new Point(box.Left + 12, box.Top + (compact ? 37 : 45)), cardWidth - 24);
        double dividerY = box.Top + (compact ? 49 : 61);
        drawing.DrawLine(new Pen(TooltipBorderBrush, 1), new Point(box.Left + 11, dividerY),
            new Point(box.Right - 11, dividerY));
        var lines = new[] {
            new TooltipLine("未缓存输入", period.UncachedInput, UncachedBrush),
            new TooltipLine("缓存读取", period.CachedInput, CachedBrush),
            new TooltipLine("输出", period.Output, OutputBrush)
        };
        double labelWidth = Math.Min(80, cardWidth * 0.3);
        double valueWidth = cardWidth - labelWidth - 36;
        for (int lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            TooltipLine line = lines[lineIndex];
            double y = box.Top + (compact ? 54 : 67) + lineIndex * (compact ? 12 : 15);
            drawing.DrawRoundedRectangle(line.Color, null, new Rect(box.Left + 12, y + 3, 6, 6), 3, 3);
            DrawText(drawing, line.Label, compact ? 9 : 10, SecondaryTextBrush,
                new Point(box.Left + 24, y), labelWidth);
            DrawText(drawing, line.Value.ToString("N0", Invariant), compact ? 9 : 10, PrimaryTextBrush,
                new Point(box.Right - 12 - valueWidth, y), valueWidth, false, TextAlignment.Right);
        }
    }

    private void DrawEmptyState(DrawingContext drawing, Rect plot)
    {
        double center = (plot.Left + plot.Right) / 2;
        var dashed = new Pen(GridBrush, 1) { DashStyle = DashStyles.Dash };
        for (int line = 0; line <= 3; line++)
        {
            double y = plot.Top + plot.Height * line / 3.0;
            drawing.DrawLine(dashed, new Point(plot.Left, y), new Point(plot.Right, y));
        }
        DrawText(drawing, "所选范围暂无用量记录", 11, AxisBrush,
            new Point(center, plot.Top + plot.Height / 2 - 7), Math.Min(200, plot.Width), true);
        if (periods.Count == 0)
            return;
        double step = plot.Width / periods.Count;
        int labelStride = Math.Max(1, (int)Math.Ceiling(58 / Math.Max(1, step)));
        for (int index = 0; index < periods.Count; index++)
        {
            ChartPeriod period = periods[index];
            if (period != null && (periods.Count - index - 1) % labelStride == 0)
                DrawText(drawing, periods[index].Label, 10, AxisBrush,
                    new Point(plot.Left + step * (index + 0.5), plot.Bottom + 8), 56, true);
        }
    }

    private int IndexAt(Point pointer)
    {
        if (periods.Count == 0 || ActualWidth < 180 || ActualHeight < 100)
            return -1;
        Rect plot = PlotBounds(ActualWidth, ActualHeight);
        if (pointer.X < plot.Left || pointer.X > plot.Right || pointer.Y < plot.Top || pointer.Y > plot.Bottom + 27)
            return -1;
        int index = Math.Min(periods.Count - 1, Math.Max(0,
            (int)((pointer.X - plot.Left) / plot.Width * periods.Count)));
        return periods[index] == null ? -1 : index;
    }

    private static Rect PlotBounds(double width, double height)
    {
        const double left = 46;
        const double right = 10;
        const double top = 22;
        const double bottom = 28;
        return new Rect(left, top, Math.Max(1, width - left - right), Math.Max(1, height - top - bottom));
    }

    private void DrawText(DrawingContext drawing, string value, double size, Brush brush, Point origin,
        double maxWidth, bool centered = false, TextAlignment alignment = TextAlignment.Left)
    {
        if (maxWidth <= 0)
            return;
        var text = new FormattedText(value ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Typeface, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip) {
                TextAlignment = alignment,
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis
            };
        double layoutWidth = alignment == TextAlignment.Right ? maxWidth : Math.Min(maxWidth, text.Width);
        if (layoutWidth > 0 && (alignment == TextAlignment.Right || text.Width > maxWidth))
            text.MaxTextWidth = layoutWidth;
        if (centered)
            origin.X -= layoutWidth / 2;
        drawing.DrawText(text, origin);
    }

    private static string Abbreviate(double value)
    {
        if (value >= 1000000000)
            return (value / 1000000000.0).ToString("0.#", Invariant) + "B";
        if (value >= 1000000)
            return (value / 1000000.0).ToString("0.#", Invariant) + "M";
        if (value >= 1000)
            return (value / 1000.0).ToString("0.#", Invariant) + "K";
        return value.ToString("N0", Invariant);
    }

    private static SolidColorBrush FrozenBrush(string value)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        brush.Freeze();
        return brush;
    }

    private static Geometry RoundedRectangle(Rect rectangle, double radius)
    {
        var geometry = new RectangleGeometry(rectangle, radius, radius);
        geometry.Freeze();
        return geometry;
    }

    private sealed class TooltipLine
    {
        internal readonly string Label;
        internal readonly long Value;
        internal readonly Brush Color;

        internal TooltipLine(string label, long value, Brush color)
        {
            Label = label;
            Value = value;
            Color = color;
        }
    }
}
