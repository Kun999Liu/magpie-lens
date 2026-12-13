using System;
using System.Windows;
using System.Windows.Media;

internal sealed class StatusGlyph : FrameworkElement
{
    private static readonly Geometry[] Outlines = {
        Outline("M 1.9,12.2 A 6.1,6.1 0 0 1 14.1,12.2 M 8,12.1 L 10.9,8.2"),
        Outline("M 3.4,4.1 A 4.6,1.9 0 1 0 12.6,4.1 A 4.6,1.9 0 1 0 3.4,4.1 M 3.4,4.1 L 3.4,11.8 C 3.4,14.4 12.6,14.4 12.6,11.8 L 12.6,4.1 M 3.4,8 C 3.4,10.5 12.6,10.5 12.6,8"),
        Outline("M 8,2 A 6,6 0 1 0 8,14 A 6,6 0 1 0 8,2 M 8,4.7 L 8,8 10.5,9.6")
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
        stroke = new Pen(color, 1.45) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        stroke.Freeze();
        fill = next;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (stroke == null) return;
        drawing.PushTransform(new ScaleTransform(ActualWidth / 16, ActualHeight / 16));
        if (index < Outlines.Length)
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
