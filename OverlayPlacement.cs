using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;

internal static class OverlayPlacement
{
    private const int ScreenMarginDip = 6;
    private const int DockGapDip = 8;

    internal static bool TryPlace(Rectangle host, Rectangle workArea, Size badge, int dpi,
        Point? preferredOffset, out Rectangle bounds)
    {
        bounds = Rectangle.Empty;
        dpi = Math.Max(96, dpi);
        if (host.Width <= 0 || host.Height <= 0 || workArea.Width <= 0 || workArea.Height <= 0
            || badge.Width <= 0 || badge.Height <= 0)
            return false;

        if (preferredOffset.HasValue)
        {
            if (badge.Width > workArea.Width || badge.Height > workArea.Height)
                return false;
            Point offset = preferredOffset.Value;
            var requested = new Rectangle(AddScaled(host.Left, offset.X, dpi),
                AddScaled(host.Top, offset.Y, dpi), badge.Width, badge.Height);
            bounds = Clamp(requested, workArea, dpi);
            return true;
        }

        int gap = Scale(DockGapDip, dpi);
        int screenMargin = Scale(ScreenMarginDip, dpi);
        if ((long)badge.Width + 2L * screenMargin > workArea.Width
            || (long)badge.Height + 2L * screenMargin > workArea.Height)
            return false;
        int rightAligned = ClampAxis(host.Right - badge.Width, workArea.Left,
            workArea.Width, badge.Width, screenMargin);
        int bottomAligned = ClampAxis(host.Bottom - badge.Height, workArea.Top,
            workArea.Height, badge.Height, screenMargin);
        Rectangle[] candidates = {
            new Rectangle(rightAligned, host.Bottom + gap, badge.Width, badge.Height),
            new Rectangle(rightAligned, host.Top - gap - badge.Height, badge.Width, badge.Height),
            new Rectangle(host.Right + gap, bottomAligned, badge.Width, badge.Height),
            new Rectangle(host.Left - gap - badge.Width, bottomAligned, badge.Width, badge.Height)
        };
        var exclusion = host;
        exclusion.Inflate(gap, gap);
        foreach (Rectangle candidate in candidates)
        {
            if (Inside(candidate, workArea, screenMargin) && !candidate.IntersectsWith(exclusion))
            {
                bounds = candidate;
                return true;
            }
        }
        return false;
    }

    internal static Rectangle Clamp(Rectangle desired, Rectangle workArea, int dpi)
    {
        dpi = Math.Max(96, dpi);
        if (desired.Width <= 0 || desired.Height <= 0 || workArea.Width <= 0 || workArea.Height <= 0)
            return Rectangle.Empty;
        int margin = Scale(ScreenMarginDip, dpi);
        int left = ClampAxis(desired.Left, workArea.Left, workArea.Width, desired.Width, margin);
        int top = ClampAxis(desired.Top, workArea.Top, workArea.Height, desired.Height, margin);
        return new Rectangle(left, top, desired.Width, desired.Height);
    }

    internal static Point OffsetFrom(Rectangle host, Rectangle bounds, int dpi)
    {
        dpi = Math.Max(96, dpi);
        return new Point(ToDip(bounds.Left - (double)host.Left, dpi),
            ToDip(bounds.Top - (double)host.Top, dpi));
    }

    private static int ClampAxis(int desired, int start, int extent, int size, int margin)
    {
        if (size >= extent)
            return start;
        int available = extent - size;
        int inset = available >= 2 * margin ? margin : 0;
        int minimum = start + inset;
        int maximum = start + extent - size - inset;
        return Math.Max(minimum, Math.Min(maximum, desired));
    }

    private static bool Inside(Rectangle candidate, Rectangle area, int margin)
    {
        return candidate.Left >= area.Left + margin && candidate.Top >= area.Top + margin
            && candidate.Right <= area.Right - margin && candidate.Bottom <= area.Bottom - margin;
    }

    private static int Scale(int value, int dpi)
    {
        return (int)Math.Round(value * dpi / 96.0, MidpointRounding.AwayFromZero);
    }

    private static int AddScaled(int origin, int value, int dpi)
    {
        double result = origin + value * (double)dpi / 96.0;
        if (result <= int.MinValue) return int.MinValue;
        if (result >= int.MaxValue) return int.MaxValue;
        return (int)Math.Round(result, MidpointRounding.AwayFromZero);
    }

    private static int ToDip(double pixels, int dpi)
    {
        double value = pixels * 96.0 / dpi;
        if (value <= int.MinValue) return int.MinValue;
        if (value >= int.MaxValue) return int.MaxValue;
        return (int)Math.Round(value, MidpointRounding.AwayFromZero);
    }
}

internal sealed class DockPosition
{
    private readonly string path;

    internal Point? Offset { get; private set; }

    internal DockPosition(string path)
    {
        this.path = path;
        Offset = path == null ? (Point?)null : Read(path);
    }

    internal static DockPosition LoadDefault()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string directory = string.IsNullOrEmpty(local) ? null : Path.Combine(local, "MagpieLens");
        return new DockPosition(directory == null ? null : Path.Combine(directory, "position.txt"));
    }

    internal void Save(Point? offset)
    {
        Offset = offset;
        if (path == null)
            return;
        if (!offset.HasValue)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return;
        }

        string temporary = null;
        try
        {
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            Point value = offset.Value;
            File.WriteAllText(temporary, value.X.ToString(CultureInfo.InvariantCulture) + ","
                + value.Y.ToString(CultureInfo.InvariantCulture), new UTF8Encoding(false));
            if (File.Exists(path))
                File.Replace(temporary, path, null);
            else
                File.Move(temporary, path);
            temporary = null;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        finally
        {
            if (temporary != null)
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private static Point? Read(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            string[] parts = File.ReadAllText(path).Trim().Split(',');
            int x, y;
            if (parts.Length != 2
                || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out x)
                || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out y))
                return null;
            return new Point(x, y);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (FormatException) { return null; }
    }
}
