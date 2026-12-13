using System;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

internal sealed class ComposerLayout
{
    internal static readonly ComposerLayout Unspecified = new ComposerLayout(null, null, false, false);
    private readonly double? sidebarWidth;
    private readonly double? panelWidth;
    private readonly bool panelOpen;
    private readonly bool panelFillsWindow;

    internal ComposerLayout(double? sidebarWidth, double? panelWidth, bool panelOpen, bool panelFillsWindow)
    {
        this.sidebarWidth = sidebarWidth;
        this.panelWidth = panelWidth;
        this.panelOpen = panelOpen;
        this.panelFillsWindow = panelFillsWindow;
    }

    internal Rectangle ChatArea(Rectangle client, int dpi)
    {
        if (panelOpen && panelFillsWindow)
            return Rectangle.Empty;
        double scale = dpi / 96.0;
        double width = client.Width / scale;
        double sidebar = width >= 760 && sidebarWidth.HasValue ? Math.Max(0, Math.Min(520, sidebarWidth.Value)) : 0;
        double available = width - sidebar;
        double panel = 0;
        if (panelOpen && available >= 672)
        {
            double maximum = available - 352;
            double saved = panelWidth ?? 600;
            panel = saved >= 0 && saved <= 1 ? 320 + saved * (maximum - 320) : Math.Min(maximum, Math.Max(320, saved));
        }
        int left = (int)Math.Round(sidebar * scale);
        int right = (int)Math.Round(panel * scale);
        return new Rectangle(client.Left + left, client.Top, client.Width - left - right, client.Height);
    }

    internal static ComposerLayout Read(string database, Guid chat)
    {
        const string select = @"
            WITH owner AS (
                SELECT scope FROM settings WHERE key='sidebar-width' AND scope LIKE 'electron-owner-atoms:%'
                ORDER BY scope='electron-owner-atoms:signed-out' DESC LIMIT 1
            ), route AS (
                SELECT value FROM settings WHERE scope='atom' AND key='thread-tab-routes-v1:{0}'
            )
            SELECT (SELECT value FROM settings WHERE scope=(SELECT scope FROM owner) AND key='sidebar-width'),
                   (SELECT value FROM settings WHERE scope=(SELECT scope FROM owner) AND key='app-shell:right-panel-width:v3'),
                   json_extract((SELECT value FROM route),'$.topology.right.open'),
                   json_extract((SELECT value FROM route),'$.topology.rightPanelFullWidth') OR
                      (json_extract((SELECT value FROM route),'$.topology.layoutMode')='tabs' AND
                       json_extract((SELECT value FROM route),'$.topology.focusArea')='right')";
        IntPtr connection = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(Utf8(database), out connection, 1, IntPtr.Zero) != 0)
                return Unspecified;
            ComposerLayout result = Unspecified;
            ReadRow decode = delegate(IntPtr context, int count, IntPtr columns, IntPtr names) {
                if (count == 4)
                    result = new ComposerLayout(Number(columns, 0), Number(columns, 1), Number(columns, 2) == 1, Number(columns, 3) == 1);
                return 0;
            };
            string sql = string.Format(CultureInfo.InvariantCulture, select, chat.ToString("D"));
            return sqlite3_exec(connection, Utf8(sql), decode, IntPtr.Zero, IntPtr.Zero) == 0 ? result : Unspecified;
        }
        catch (DllNotFoundException) { return Unspecified; }
        catch (EntryPointNotFoundException) { return Unspecified; }
        finally { if (connection != IntPtr.Zero) sqlite3_close(connection); }
    }

    private static double? Number(IntPtr columns, int index)
    {
        double number;
        string text = Marshal.PtrToStringAnsi(Marshal.ReadIntPtr(columns, index * IntPtr.Size));
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number)
            && !double.IsNaN(number) && !double.IsInfinity(number) ? number : (double?)null;
    }

    private static byte[] Utf8(string text) { return Encoding.UTF8.GetBytes(text + "\0"); }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ReadRow(IntPtr context, int count, IntPtr columns, IntPtr names);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2(byte[] file, out IntPtr connection, int flags, IntPtr vfs);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_exec(IntPtr connection, byte[] sql, ReadRow callback, IntPtr context, IntPtr error);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr connection);
}
