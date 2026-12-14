using System;
using System.Windows;
using System.Windows.Media;

internal sealed class StatusGlyph : FrameworkElement
{
    private static readonly Geometry[] Outlines = {
        Outline("M 1.9,12.2 A 6.1,6.1 0 0 1 14.1,12.2 M 8,12.1 L 10.9,8.2"),
        Outline("M 3.4,4.1 A 4.6,1.9 0 1 0 12.6,4.1 A 4.6,1.9 0 1 0 3.4,4.1 M 3.4,4.1 L 3.4,11.8 C 3.4,14.4 12.6,14.4 12.6,11.8 L 12.6,4.1 M 3.4,8 C 3.4,10.5 12.6,10.5 12.6,8"),
        Outline("M 8,2 A 6,6 0 1 0 8,14 A 6,6 0 1 0 8,2 M 8,4.7 L 8,8 10.5,9.6"),
        null,
        Outline("M 13.6,7.4 L 13.6,11.5 C 13.6,12.7 12.7,13.6 11.5,13.6 L 4.5,13.6 C 3.3,13.6 2.4,12.7 2.4,11.5 L 2.4,4.5 C 2.4,3.3 3.3,2.4 4.5,2.4 L 9.2,2.4 M 5.1,7.2 L 7.5,9.6 13.6,3.6"),
        Outline("M 12.9,5.3 A 5.5,5.5 0 0 0 3.3,4.4 L 1.8,6 M 1.8,2.8 L 1.8,6 5,6 M 3.1,10.7 A 5.5,5.5 0 0 0 12.7,11.6 L 14.2,10 M 11,10 L 14.2,10 14.2,13.2"),
        Outline("M 9.1,1.7 L 3.6,8.8 7.4,8.8 6.8,14.3 12.4,7.2 8.5,7.2 Z"),
        Outline("M 7,2.2 A 4.8,4.8 0 1 0 7,11.8 A 4.8,4.8 0 1 0 7,2.2 M 10.5,10.5 L 14,14 M 4.5,7 L 6.4,5.1 8,6.6 9.5,4.8"),
        Outline("M 2.3,2.3 L 2.3,13.7 14,13.7 M 5.2,10 L 5.2,7.5 M 9,10 L 9,4.5 M 12.8,10 L 12.8,2.5"),
        Outline("M 8,1.8 L 14,5 8,8.3 2,5 Z M 2,8.1 L 8,11.4 14,8.1 M 2,11.2 L 8,14.5 14,11.2"),
        Outline("M 4.1,2.3 L 11.9,2.3 C 13.1,2.3 14,3.2 14,4.4 L 14,9.6 C 14,10.8 13.1,11.7 11.9,11.7 L 6.6,11.7 2,14 2,4.4 C 2,3.2 2.9,2.3 4.1,2.3 Z M 5,6.9 L 11,6.9")
    };
    private readonly int index;
    private Pen stroke;
    private double fill;

    internal StatusGlyph(int index, double size)
    {
        this.index = index;
        Width = Height = size;
        VerticalAlignment = VerticalAlignment.Center;
        IsHitTestVisible = false;
    }

    internal void Update(Brush color, double? fraction)
    {
        double next = fraction.HasValue && !double.IsNaN(fraction.Value)
            ? Math.Min(1, Math.Max(0, fraction.Value)) : 0;
        if (stroke != null && stroke.Brush == color && next == fill) return;
        stroke = new Pen(color, 1.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        stroke.Freeze();
        fill = next;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (stroke == null) return;
        drawing.PushTransform(new ScaleTransform(ActualWidth / 16, ActualHeight / 16));
        if (index >= 0 && index < Outlines.Length && Outlines[index] != null)
            drawing.DrawGeometry(null, stroke, Outlines[index]);
        else
        {
            drawing.PushOpacity(0.30);
            drawing.DrawEllipse(null, stroke, new Point(8, 8), 6, 6);
            drawing.Pop();
            if (fill >= 1) drawing.DrawEllipse(null, stroke, new Point(8, 8), 6, 6);
            else if (fill > 0)
            {
                double angle = 2 * Math.PI * fill;
                var arc = new StreamGeometry();
                using (StreamGeometryContext path = arc.Open())
                {
                    path.BeginFigure(new Point(8, 2), false, false);
                    path.ArcTo(new Point(8 + 6 * Math.Sin(angle), 8 - 6 * Math.Cos(angle)),
                        new Size(6, 6), 0, fill > 0.5, SweepDirection.Clockwise, true, false);
                }
                drawing.DrawGeometry(null, stroke, arc);
            }
        }
        drawing.Pop();
    }

    private static Geometry Outline(string path)
    {
        Geometry geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}
