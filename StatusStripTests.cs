using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Rectangle = System.Drawing.Rectangle;

internal static class StatusStripTests
{
    internal static void Run()
    {
        var view = new StatusView(Guid.NewGuid(),
            Item("80 tok/s", "会话统计", "80 tok/s", "请求均速", "60 tok/s"),
            Item("12K tok · 缓存命中 75.0%", "Token 用量", "12,000 tok", "缓存读取", "7,500 tok"),
            Item("总耗时 1分05秒", "本对话总耗时", "1分05秒", "已计时轮次", "2"),
            Item("25%", "上下文占用", "8,000 / 32,000", "剩余上下文", "24,000", 0.25));
        int screenEdge = System.Windows.Forms.SystemInformation.VirtualScreen.Right;
        var fixture = new Rectangle(screenEdge + 100, 70, 780, 450);
        using (var strip = new StatusStripWindow())
        {
            HwndSource source = OpenFixture(strip, fixture, view);
            var root = (FrameworkElement)source.RootVisual;
            Rectangle bounds = Bounds(source);
            Check(bounds.Bottom == fixture.Bottom - BadgePlacement.Scale(BadgePlacement.AboveComposerOffset, 96)
                && bounds.Height == 31 && bounds.Width <= 660,
                "The collapsed row must stay inside the chat above the composer.");
            Check((GetWindowLong(source.Handle, -20) & 0x08000080) == 0x08000080 &&
                SendMessage(source.Handle, 0x21, IntPtr.Zero, IntPtr.Zero).ToInt32() == 3,
                "A click could activate the status strip or expose it in the task switcher.");

            var buttons = Elements<Button>(root).OrderBy(button => button.PointToScreen(new Point()).X).ToArray();
            Check(buttons.Length == 4, "The strip must expose four clickable items.");
            for (int index = 0; index < buttons.Length; index++)
            {
                Check(Elements<TextBlock>(buttons[index]).Any(text => text.Text == view.Items[index].Caption),
                    "The wide row lost a full item caption.");
                int hit = HitTest(source, buttons[index].PointToScreen(new Point(buttons[index].ActualWidth / 2, 12)));
                Check(hit == 1, "The item's center must accept clicks.");
            }
            Check(HitTest(source, new Point(bounds.Left + 1, bounds.Top + 1)) == -1,
                "Blank area must pass the pointer through to the chat.");
            int ink = OpaquePixels(root);
            Check(ink > root.ActualWidth * root.ActualHeight * 0.7,
                string.Format("The status pill must keep a legible surface behind its labels ({0} opaque pixels on {1} × {2}).",
                    ink, root.ActualWidth, root.ActualHeight));

            ClickNative(source, buttons[0], root);
            Check(HasText(root, "请求均速") && HasText(root, "60 tok/s"), "Clicking speed did not open its details.");
            Check(Bounds(source).Top < bounds.Top && Bounds(source).Bottom == bounds.Bottom,
                "The details must open above the row.");
            ClickNative(source, buttons[1], root);
            Check(HasText(root, "7,500 tok") && !HasText(root, "请求均速"), "A second item must replace the open card.");
            ClickNative(source, buttons[1], root);
            Check(Bounds(source) == bounds && !HasText(root, "7,500 tok"), "A second click on the same item must close its card.");
            Click(buttons[3], root);
            Check(HasText(root, "8,000 / 32,000") && HasText(root, "剩余上下文"), "The context card lost its usage or detail.");
            strip.Present(fixture, 96, new StatusView(Guid.NewGuid(), view.Items), true);
            Layout(root);
            Check(Bounds(source) == bounds && !HasText(root, "剩余上下文"), "A chat switch must dismiss the previous chat's card.");

            fixture.Width = 480;
            strip.Present(fixture, 144, view, true);
            Layout(root);
            bounds = Bounds(source);
            Check(bounds.Bottom == fixture.Bottom - BadgePlacement.Scale(BadgePlacement.AboveComposerOffset, 144)
                && bounds.Height == 47 && fixture.Contains(bounds),
                "The narrow high-DPI strip must stay above the composer and inside the chat.");
            double previousRight = bounds.Left;
            foreach (Button button in buttons)
            {
                Point left = button.PointToScreen(new Point());
                Point right = button.PointToScreen(new Point(button.ActualWidth, button.ActualHeight));
                Check(left.X >= previousRight - 1 && right.X <= bounds.Right + 1 && right.X - left.X >= 25,
                    "Narrow items must keep separate, usable hit targets.");
                previousRight = right.X;
            }
            ClickNative(source, buttons[2], root);
            Check(HasText(root, "已计时轮次"), "The duration card must remain available at the compact width.");
            strip.Hide();
            Check(!strip.Visible && !IsWindowVisible(source.Handle), "Hide must remove the entire native overlay.");
            strip.Present(fixture, 144, view, true);
            Layout(root);
            Check(!HasText(root, "已计时轮次"), "Showing the strip again must leave all cards closed.");
        }
    }

    internal static void SavePreview(StatusView live, string path)
    {
        int screenEdge = System.Windows.Forms.SystemInformation.VirtualScreen.Right;
        var fixture = new Rectangle(screenEdge + 100, 70, 780, 450);
        using (var strip = new StatusStripWindow())
        {
            HwndSource source = OpenFixture(strip, fixture, live);
            var root = (FrameworkElement)source.RootVisual;
            Button tokenButton = Elements<Button>(root).OrderBy(button => button.PointToScreen(new Point()).X).ElementAt(1);
            ClickNative(source, tokenButton, root);
            Rectangle bounds = Bounds(source);
            Check(bounds.Height > 25, "The Token card must be open before exporting the preview.");
            const int padding = 16;
            int width = bounds.Width + 2 * padding, height = bounds.Height + 2 * padding;
            var canvas = new DrawingVisual();
            using (DrawingContext drawing = canvas.RenderOpen())
            {
                drawing.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
                var stripBrush = new VisualBrush(root) { ViewboxUnits = BrushMappingMode.Absolute,
                    Viewbox = new Rect(root.RenderSize), Stretch = Stretch.Fill };
                drawing.DrawRectangle(stripBrush, null, new Rect(padding, padding, bounds.Width, bounds.Height));
            }
            var preview = new RenderTargetBitmap(width * 2, height * 2, 192, 192, PixelFormats.Pbgra32);
            preview.Render(canvas);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(preview));
            using (var destination = File.Create(path)) encoder.Save(destination);
        }
    }

    private static HwndSource OpenFixture(StatusStripWindow strip, Rectangle fixture, StatusView view)
    {
        var previous = new HashSet<HwndSource>(PresentationSource.CurrentSources.OfType<HwndSource>());
        strip.Present(fixture, 96, view, false);
        Check(strip.Visible, "Present did not show the strip.");
        HwndSource source = PresentationSource.CurrentSources.OfType<HwndSource>().Single(item => !previous.Contains(item)
            && item.RootVisual is FrameworkElement && AutomationProperties.GetName(item.RootVisual) == "用量状态栏");
        Layout((FrameworkElement)source.RootVisual);
        return source;
    }

    private static StatusItem Item(string caption, string title, string summary, string key, string value, double? fraction = null)
    {
        return new StatusItem(caption, title, summary, new[] { new KeyValuePair<string, string>(key, value) }, fraction);
    }

    private static void Click(Button button, FrameworkElement root)
    {
        var peer = new ButtonAutomationPeer(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        Layout(root);
    }

    private static void ClickNative(HwndSource source, Button button, FrameworkElement root)
    {
        Rectangle bounds = Bounds(source);
        Point center = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
        var position = new IntPtr((((int)center.Y - bounds.Top) << 16) | (((int)center.X - bounds.Left) & 65535));
        SendMessage(source.Handle, 0x201, new IntPtr(1), position);
        SendMessage(source.Handle, 0x202, IntPtr.Zero, position);
        Layout(root);
    }

    private static void Layout(FrameworkElement root)
    {
        root.Dispatcher.Invoke(DispatcherPriority.Background, new Action(root.UpdateLayout));
    }

    private static IEnumerable<T> Elements<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            if (child is T) yield return (T)child;
            foreach (T descendant in Elements<T>(child)) yield return descendant;
        }
    }

    private static bool HasText(FrameworkElement root, string value)
    {
        return Elements<TextBlock>(root).Any(text => text.Text == value && text.IsVisible);
    }

    private static int OpaquePixels(FrameworkElement root)
    {
        int width = (int)Math.Ceiling(root.ActualWidth);
        int height = (int)Math.Ceiling(root.ActualHeight);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        int count = 0;
        for (int offset = 3; offset < pixels.Length; offset += 4)
            if (pixels[offset] > 35) count++;
        return count;
    }

    private static int HitTest(HwndSource source, Point point)
    {
        int packed = ((int)point.X & 65535) | (((int)point.Y & 65535) << 16);
        return SendMessage(source.Handle, 0x84, IntPtr.Zero, new IntPtr(packed)).ToInt32();
    }

    private static Rectangle Bounds(HwndSource source)
    {
        NativeRect bounds;
        Check(GetWindowRect(source.Handle, out bounds), "The strip lost its native window.");
        return Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { internal int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect bounds);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr parameter, IntPtr position);
}
