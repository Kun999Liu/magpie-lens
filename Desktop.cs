using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

internal static class BadgePlacement
{
    internal static int Scale(int value, int dpi)
    {
        return (int)Math.Round(value * dpi / 96.0, MidpointRounding.AwayFromZero);
    }
}

internal sealed class DesktopWindow
{
    private IntPtr lastWindow;
    private uint lastProcess;
    private bool wasCodex;
    private DateTime nextThemeCheck;
    internal bool Dark { get; private set; }
    internal Rectangle HostBounds { get; private set; }
    internal Rectangle WorkingArea { get; private set; }

    internal bool TryGetForegroundClient(out Rectangle client, out int dpi)
    {
        client = Rectangle.Empty;
        dpi = 96;
        IntPtr window = GetForegroundWindow();
        if (window == IntPtr.Zero || IsIconic(window))
            return false;
        uint processId;
        GetWindowThreadProcessId(window, out processId);
        if (window != lastWindow || processId != lastProcess)
        {
            lastWindow = window;
            lastProcess = processId;
            wasCodex = IsCodexWindow(window, processId);
            nextThemeCheck = DateTime.MinValue;
        }
        if (!wasCodex)
            return false;

        NativeRect bounds;
        var origin = new NativePoint();
        if (!GetClientRect(window, out bounds) || !ClientToScreen(window, ref origin))
            return false;
        try { dpi = Math.Max(96, (int)GetDpiForWindow(window)); }
        catch (EntryPointNotFoundException) { }
        client = new Rectangle(origin.X, origin.Y, bounds.Right, bounds.Bottom);
        NativeRect frame;
        if (DwmGetWindowFrame(window, 9, out frame, Marshal.SizeOf(typeof(NativeRect))) != 0 && !GetWindowRect(window, out frame))
            return false;
        HostBounds = Rectangle.FromLTRB(frame.Left, frame.Top, frame.Right, frame.Bottom);
        WorkingArea = System.Windows.Forms.Screen.FromHandle(window).WorkingArea;
        if (DateTime.UtcNow >= nextThemeCheck)
        {
            int darkChrome;
            Dark = DwmGetWindowAttribute(window, 20, out darkChrome, sizeof(int)) == 0 ? darkChrome != 0 : SystemUsesDarkTheme();
            nextThemeCheck = DateTime.UtcNow.AddSeconds(2);
        }
        return client.Width >= BadgePlacement.Scale(320, dpi) && client.Height >= BadgePlacement.Scale(230, dpi);
    }

    private static bool SystemUsesDarkTheme()
    {
        object light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
        return light is int && (int)light == 0;
    }

    internal static void EnablePerMonitorDpi()
    {
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); }
        catch (EntryPointNotFoundException) { }
    }

    internal static void MoveWithoutActivation(IntPtr window, Rectangle bounds)
    {
        const uint noActivateAndShow = 0x0010 | 0x0040;
        SetWindowPos(window, new IntPtr(-1), bounds.X, bounds.Y, bounds.Width, bounds.Height, noActivateAndShow);
    }

    internal static bool IsCodexWindow(IntPtr window, uint processId)
    {
        if (processId == 0)
            return false;
        var windowClass = new StringBuilder(64);
        if (GetClassName(window, windowClass, windowClass.Capacity) == 0 || windowClass.ToString() != "Chrome_WidgetWin_1")
            return false;
        const uint queryLimitedInformation = 0x1000;
        IntPtr process = OpenProcess(queryLimitedInformation, false, processId);
        if (process == IntPtr.Zero)
            return false;
        try
        {
            uint size = 128;
            var family = new StringBuilder((int)size);
            return GetPackageFamilyName(process, ref size, family) == 0
                && family.ToString() == "OpenAI.Codex_2p2nqsd0c76g0";
        }
        finally { CloseHandle(process); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        internal int X;
        internal int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        internal int Left;
        internal int Top;
        internal int Right;
        internal int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder className, int size);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr window, out NativeRect rectangle);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect rectangle);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr window, ref NativePoint point);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr context);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int left, int top, int width, int height, uint flags);

    [DllImport("kernel32.dll")]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetPackageFamilyName(IntPtr process, ref uint length, StringBuilder name);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int DwmGetWindowFrame(IntPtr window, int attribute, out NativeRect value, int size);
}
