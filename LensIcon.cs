using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

internal static class LensIcon
{
    internal static System.Windows.Media.ImageSource CreateSource()
    {
        using (Icon icon = Create())
        {
            var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle,
                System.Windows.Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromWidthAndHeight(32, 32));
            source.Freeze();
            return source;
        }
    }

    internal static Icon Create()
    {
        using (var bitmap = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
        using (Graphics graphics = Graphics.FromImage(bitmap))
        using (var background = new SolidBrush(Color.FromArgb(29, 34, 54)))
        using (var accent = new SolidBrush(Color.FromArgb(158, 132, 247)))
        using (var glow = new SolidBrush(Color.FromArgb(76, 203, 191)))
        using (var lens = new Pen(Color.FromArgb(239, 242, 252), 2.5f))
        using (var handle = new Pen(Color.FromArgb(239, 242, 252), 3.4f))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.Clear(Color.Transparent);
            using (var shape = RoundedRectangle(2, 2, 28, 28, 8))
                graphics.FillPath(background, shape);
            graphics.FillEllipse(accent, 6, 7, 20, 20);
            graphics.FillEllipse(glow, 9, 10, 14, 14);
            graphics.DrawEllipse(lens, 9, 8, 13, 13);
            graphics.DrawLine(handle, 19, 19, 25, 25);

            IntPtr iconHandle = bitmap.GetHicon();
            try
            {
                using (Icon source = Icon.FromHandle(iconHandle))
                    return (Icon)source.Clone();
            }
            finally { DestroyIcon(iconHandle); }
        }
    }

    private static GraphicsPath RoundedRectangle(float x, float y, float width, float height, float radius)
    {
        float diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(x, y, diameter, diameter, 180, 90);
        path.AddArc(x + width - diameter, y, diameter, diameter, 270, 90);
        path.AddArc(x + width - diameter, y + height - diameter, diameter, diameter, 0, 90);
        path.AddArc(x, y + height - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr icon);
}
