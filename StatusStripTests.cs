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
        var workArea = new Rectangle(screenEdge + 40, 0, 1000, 1000);
        var fixture = new Rectangle(screenEdge + 100, 70, 780, 450);
        var position = new DockPosition(null);
        using (var strip = new StatusStripWindow(position))
        {
            HwndSource source = OpenFixture(strip, fixture, workArea, view);
            var root = (FrameworkElement)source.RootVisual;
            Rectangle bounds = Bounds(source);
            Check(bounds.Top == fixture.Bottom + BadgePlacement.Scale(8, 96)
                && bounds.Right == fixture.Right && bounds.Height == 28
                && workArea.Contains(bounds) && !fixture.IntersectsWith(bounds),
                "The 28px status row must dock outside the host, within its monitor work area.");
            Check((GetWindowLong(source.Handle, -20) & 0x08000080) == 0x08000080 &&
                SendMessage(source.Handle, 0x21, IntPtr.Zero, IntPtr.Zero).ToInt32() == 3,
                "A click could activate the status strip or expose it in the task switcher.");

            var buttons = Elements<Button>(root).OrderBy(button => button.PointToScreen(new Point()).X).ToArray();
            Check(buttons.Length == 4, "The strip must expose four clickable statistics.");
            Border grip = Elements<Border>(root).Single(border =>
                AutomationProperties.GetName(border) == "拖动状态栏；双击恢复自动停靠");
            Check(grip.ActualWidth >= 28 && HitTest(source, grip.PointToScreen(new Point(14, 14))) == 1,
                "The separate drag grip must remain available without becoming a fifth statistic.");
            string[] wideCaptions = { "80 tok/s", "12K · 缓存 75%", "1分05秒", "上下文 25%" };
            for (int index = 0; index < buttons.Length; index++)
            {
                Check(Elements<TextBlock>(buttons[index]).Any(text => text.IsVisible && text.Text == wideCaptions[index]),
                    "The wide row lost its concise item caption.");
                Check(AutomationProperties.GetName(buttons[index]) == view.Items[index].Title + " " + view.Items[index].Caption,
                    "The concise caption must preserve the complete statistic in its accessible name.");
            }
            CheckTargets(source, buttons, bounds, 30);
            Check(buttons.All(button => Elements<StatusGlyph>(button).Any(glyph => glyph.ActualWidth >= 14
                && glyph.ActualHeight >= 14)), "Each statistic must retain a visible icon.");
            Check(HitTest(source, new Point(bounds.Left + 1, bounds.Top + 1)) == -1,
                "Blank area must pass the pointer through to the chat.");
            Point firstOrigin = buttons[0].PointToScreen(new Point());
            ClickNative(source, buttons[0], root);
            Check(HasText(root, "请求均速") && HasText(root, "60 tok/s"), "Clicking speed did not open its details.");
            Check(Bounds(source).Height > bounds.Height && workArea.Contains(Bounds(source))
                && buttons[0].PointToScreen(new Point()) == firstOrigin,
                "Details must stay in the work area and preserve the docked row's screen anchor.");
            Border speedCard = Elements<Border>(root).Single(border =>
                AutomationProperties.GetName(border) == view.Items[0].Title);
            Check(Bounds(source).Top == bounds.Top && !fixture.IntersectsWith(Bounds(source))
                && speedCard.PointToScreen(new Point()).Y >= bounds.Bottom + BadgePlacement.Scale(8, 96),
                "When the row is below the host and outward space is available, details must open below it outside the host.");
            ClickNative(source, buttons[1], root);
            Check(HasText(root, "7,500 tok") && !HasText(root, "请求均速"), "A second item must replace the open card.");
            ClickNative(source, buttons[1], root);
            Check(Bounds(source) == bounds && !HasText(root, "7,500 tok"), "A second click on the same item must close its card.");
            Click(buttons[3], root);
            Check(HasText(root, "8,000 / 32,000") && HasText(root, "剩余上下文"), "The context card lost its usage or detail.");
            strip.Present(fixture, 96, new StatusView(Guid.NewGuid(), view.Items), true, workArea, fixture);
            Layout(root);
            Check(Bounds(source) == bounds && !HasText(root, "剩余上下文"), "A chat switch must dismiss the previous chat's card.");

            fixture.Height = 620;
            strip.Present(fixture, 96, view, true, workArea, fixture);
            Layout(root);
            Rectangle tallerBounds = Bounds(source);
            Check(tallerBounds.Top == bounds.Top + 170 && tallerBounds.Right == bounds.Right
                && !fixture.IntersectsWith(tallerBounds), "Resizing the host must keep the strip attached to its outer edge.");

            workArea.Width = 645;
            workArea.Height = 1200;
            fixture = new Rectangle(workArea.Left + 9, 70, workArea.Width - 18, 450);
            strip.Present(fixture, 144, view, true, workArea, fixture);
            Layout(root);
            bounds = Bounds(source);
            Check(bounds.Top == fixture.Bottom + BadgePlacement.Scale(8, 144)
                && bounds.Right == fixture.Right && bounds.Height == 42
                && workArea.Contains(bounds) && !fixture.IntersectsWith(bounds),
                "The high-DPI row must preserve its exterior gap and 28-DIP height.");
            string[] compactCaptions = { "80 tok/s", "12K · 75%", "1分05秒", "25%" };
            for (int index = 0; index < buttons.Length; index++)
            {
                Check(Elements<TextBlock>(buttons[index]).Any(text => text.IsVisible && text.Text == compactCaptions[index]),
                    "The narrow row must shorten its captions while preserving all four statistics.");
                Check(AutomationProperties.GetName(buttons[index]) == view.Items[index].Title + " " + view.Items[index].Caption,
                    "The compact row lost an item's full accessible description.");
            }
            CheckTargets(source, buttons, bounds, 45);
            ClickNative(source, buttons[2], root);
            Check(HasText(root, "已计时轮次"), "The duration card must remain available at the compact width.");
            Check(workArea.Contains(Bounds(source)), "The high-DPI detail card must stay inside the work area.");
            strip.Hide();
            Check(!strip.Visible && !IsWindowVisible(source.Handle), "Hide must remove the entire native overlay.");
            strip.ResetPosition();
            Check(!strip.Visible && !IsWindowVisible(source.Handle), "Resetting position must not resurrect a hidden overlay.");
            strip.Present(fixture, 144, view, true, workArea, fixture);
            Layout(root);
            Check(!HasText(root, "已计时轮次"), "Showing the strip again must leave all cards closed.");

            workArea.Width = 480;
            fixture.Width = workArea.Width - 18;
            strip.Present(fixture, 144, view, true, workArea, fixture);
            Layout(root);
            bounds = Bounds(source);
            Check(strip.Visible && bounds.Height == 42 && workArea.Contains(bounds) && !fixture.IntersectsWith(bounds),
                "A narrow work area must keep all four statistics available as icons outside the host.");
            CheckTargets(source, buttons, bounds, 45);
            for (int index = 0; index < buttons.Length; index++)
            {
                Check(!Elements<TextBlock>(buttons[index]).Any(text => text.IsVisible && !string.IsNullOrEmpty(text.Text)),
                    "When compact labels cannot fit, the whole row must use icons instead of clipped values.");
                string fullName = view.Items[index].Title + " " + view.Items[index].Caption;
                ToolTip tooltip = buttons[index].ToolTip as ToolTip;
                Check(AutomationProperties.GetName(buttons[index]) == fullName && tooltip != null
                    && tooltip.Content.ToString().Contains(view.Items[index].Caption),
                    "Icon-only items must preserve their values in both tooltips and accessible names.");
            }
            Point firstIconOrigin = buttons[0].PointToScreen(new Point());
            Point lastIconOrigin = buttons[buttons.Length - 1].PointToScreen(new Point());
            ClickNative(source, buttons[1], root);
            Check(HasText(root, "Token 用量") && HasText(root, "12,000 tok") && workArea.Contains(Bounds(source)),
                "An icon-only Token item must still open its complete, contained details.");
            Check(buttons[0].PointToScreen(new Point()) == firstIconOrigin
                && buttons[buttons.Length - 1].PointToScreen(new Point()) == lastIconOrigin
                && Bounds(source).Width >= BadgePlacement.Scale(280, 144)
                && workArea.Contains(Bounds(source)),
                "Opening independent details must widen the native popup without shifting the icon row or leaving the work area.");

            workArea.Width = 275;
            fixture.Width = workArea.Width - 18;
            strip.Present(fixture, 144, view, true, workArea, fixture);
            Check(!strip.Visible && !IsWindowVisible(source.Handle),
                "A work area narrower than 184 DIPs must hide the row instead of clipping its controls.");
            workArea.Width = 276;
            fixture.Width = workArea.Width - 18;
            strip.Present(fixture, 144, view, true, workArea, fixture);
            Layout(root);
            bounds = Bounds(source);
            Check(strip.Visible && bounds.Height == 42 && bounds.Width == BadgePlacement.Scale(172, 144)
                && workArea.Contains(bounds) && !fixture.IntersectsWith(bounds),
                "The exact 184-DIP work area minimum must contain the grip and four independent icons.");
            CheckTargets(source, buttons, bounds, 45);
            ClickNative(source, buttons[1], root);
            Check(HasText(root, "Token 用量") && HasText(root, "12,000 tok") && workArea.Contains(Bounds(source)),
                "The Token card must remain usable at the minimum supported work area width.");

            workArea = new Rectangle(screenEdge + 40, 0, 1000, 430);
            fixture = new Rectangle(screenEdge + 100, 70, 780, 200);
            strip.Present(fixture, 96, view, true, workArea, fixture);
            Layout(root);
            bounds = Bounds(source);
            Check(buttons.Select((button, index) => Elements<TextBlock>(button)
                .Any(text => text.IsVisible && text.Text == wideCaptions[index])).All(visible => visible),
                "Returning to a wide work area must restore every caption after the icon-only layout.");

            var longDetails = Enumerable.Range(1, 16)
                .Select(index => new KeyValuePair<string, string>("明细 " + index, index + ",000 tok")).ToArray();
            string longTitle = string.Concat(Enumerable.Repeat("较长的 Token 用量统计标题", 5));
            var longView = new StatusView(Guid.NewGuid(), view.Items[0],
                new StatusItem(view.Items[1].Caption, longTitle, "12,000,000 / 32,000,000 tok", longDetails),
                view.Items[2], view.Items[3]);
            strip.Present(fixture, 96, longView, true, workArea, fixture);
            Layout(root);
            ClickNative(source, buttons[1], root);
            TextBlock title = Elements<TextBlock>(root).Single(text => text.Text == longTitle);
            TextBlock summary = Elements<TextBlock>(root).Single(text => text.Text == "12,000,000 / 32,000,000 tok");
            Border titleCard = Elements<Border>(root).Single(border => AutomationProperties.GetName(border) == longTitle);
            Check(title.ActualHeight > title.FontSize * 1.5 && AutomationProperties.GetName(titleCard) == longTitle,
                "A long card title must wrap without losing its complete accessible name.");
            Check(title.PointToScreen(new Point(0, title.ActualHeight)).Y <= summary.PointToScreen(new Point()).Y + 1,
                "A long card title must keep its own line above the summary value.");
            Check(title.ActualWidth >= 200 && workArea.Contains(Bounds(source)),
                "The card title must use the available width without pushing the card out of the work area.");
            ScrollViewer scroll = Elements<ScrollViewer>(root).Single();
            Check(scroll.ScrollableHeight > 0 && scroll.ComputedVerticalScrollBarVisibility == Visibility.Visible,
                "Details that exceed the available space must remain reachable through vertical scrolling.");

            position.Save(new System.Drawing.Point(40, 20));
            strip.Present(fixture, 96, view, false, workArea, fixture);
            Layout(root);
            bounds = Bounds(source);
            Check(bounds.Left == fixture.Left + 40 && bounds.Top == fixture.Top + 20,
                "An explicitly saved position must restore its DIP offset relative to the host.");
            strip.ResetPosition();
            Layout(root);
            Check(!position.Offset.HasValue && Bounds(source).Top == fixture.Bottom + 8
                && !fixture.IntersectsWith(Bounds(source)), "Reset must clear the saved offset and restore automatic exterior docking.");

            position.Save(new System.Drawing.Point(40, 20));
            strip.Present(fixture, 96, view, false, workArea, fixture);
            Layout(root);
            Check(strip.Visible, "Restoring a manual position must show the row before testing maximization.");
            Rectangle maximizedHost = workArea;
            maximizedHost.Inflate(8, 8);
            strip.Present(workArea, 96, view, false, workArea, maximizedHost);
            Check(!strip.Visible && !IsWindowVisible(source.Handle) && position.Offset.HasValue,
                "A maximized host covering the work area must hide even a manually positioned overlay without forgetting its saved offset.");
            strip.ResetPosition();
            Check(!strip.Visible && !IsWindowVisible(source.Handle) && !position.Offset.HasValue,
                "Resetting a hidden maximized overlay must clear its offset without making it visible.");

            strip.Present(workArea, 96, view, false, workArea, workArea);
            Check(!strip.Visible && !IsWindowVisible(source.Handle),
                "With no exterior room, the strip must hide instead of covering native host controls.");
            strip.ResetPosition();
            Check(!strip.Visible && !IsWindowVisible(source.Handle),
                "Resetting automatic placement must preserve the no-exterior-space hidden state.");

            position.Save(new System.Drawing.Point(0, 0));
            workArea.Height = 59;
            strip.Present(fixture, 144, view, true, workArea, fixture);
            Check(!strip.Visible && !IsWindowVisible(source.Handle),
                "A work area shorter than 40 DIPs must hide the row.");
            workArea.Height = 60;
            strip.Present(fixture, 144, view, true, workArea, fixture);
            Layout(root);
            bounds = Bounds(source);
            Check(strip.Visible && bounds.Height == 42 && bounds.Top == workArea.Top + 9
                && bounds.Bottom == workArea.Bottom - 9 && workArea.Contains(bounds),
                "An explicitly placed row must respect both safety margins at the minimum supported work area height.");
        }
    }

    private static void CheckTargets(HwndSource source, Button[] buttons, Rectangle bounds, double minimumWidth)
    {
        double previousRight = bounds.Left;
        foreach (Button button in buttons)
        {
            Point left = button.PointToScreen(new Point());
            Point right = button.PointToScreen(new Point(button.ActualWidth, button.ActualHeight));
            Check(left.X >= previousRight - 1 && right.X <= bounds.Right + 1 && right.X - left.X >= minimumWidth - 1,
                "Narrow items must keep separate, usable hit targets within the row.");
            Check(HitTest(source, button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2))) == 1,
                "Every statistic must retain a clickable target after width or DPI changes.");
            previousRight = right.X;
        }
    }

    internal static void SavePreview(StatusView live, string path)
    {
        int screenEdge = System.Windows.Forms.SystemInformation.VirtualScreen.Right;
        var fixture = new Rectangle(screenEdge + 100, 70, 780, 450);
        using (var strip = new StatusStripWindow())
        {
            var workArea = new Rectangle(screenEdge + 40, 0, 1000, 1000);
            HwndSource source = OpenFixture(strip, fixture, workArea, live);
            var root = (FrameworkElement)source.RootVisual;
            Button tokenButton = Elements<Button>(root).OrderBy(button => button.PointToScreen(new Point()).X).ElementAt(1);
            ClickNative(source, tokenButton, root);
            Rectangle bounds = Bounds(source);
            Check(bounds.Height > 25, "The Token card must be open before exporting the preview.");
            const int padding = 16;
            Rectangle previewArea = Rectangle.Union(fixture, bounds);
            int width = previewArea.Width + 2 * padding, height = previewArea.Height + 2 * padding;
            var canvas = new DrawingVisual();
            using (DrawingContext drawing = canvas.RenderOpen())
            {
                drawing.DrawRectangle(new SolidColorBrush(Color.FromRgb(229, 231, 235)), null, new Rect(0, 0, width, height));
                var host = new Rect(padding + fixture.Left - previewArea.Left, padding + fixture.Top - previewArea.Top,
                    fixture.Width, fixture.Height);
                drawing.DrawRoundedRectangle(Brushes.White, new Pen(new SolidColorBrush(Color.FromRgb(200, 204, 212)), 1),
                    host, 10, 10);
                var label = new FormattedText("Codex 窗口示意 · 状态栏停靠在窗口外侧",
                    System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI, Microsoft YaHei UI"), 14, new SolidColorBrush(Color.FromRgb(91, 97, 110)),
                    VisualTreeHelper.GetDpi(root).PixelsPerDip);
                drawing.DrawText(label, new Point(host.Left + 24, host.Top + 22));
                drawing.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(247, 248, 250)),
                    new Pen(new SolidColorBrush(Color.FromRgb(224, 226, 232)), 1),
                    new Rect(host.Left + 24, host.Bottom - 96, host.Width - 48, 68), 12, 12);
                var stripBrush = new VisualBrush(root) { ViewboxUnits = BrushMappingMode.Absolute,
                    Viewbox = new Rect(root.RenderSize), Stretch = Stretch.Fill };
                drawing.DrawRectangle(stripBrush, null, new Rect(padding + bounds.Left - previewArea.Left,
                    padding + bounds.Top - previewArea.Top, bounds.Width, bounds.Height));
            }
            var preview = new RenderTargetBitmap(width * 2, height * 2, 192, 192, PixelFormats.Pbgra32);
            preview.Render(canvas);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(preview));
            using (var destination = File.Create(path)) encoder.Save(destination);
        }
    }

    private static HwndSource OpenFixture(StatusStripWindow strip, Rectangle fixture, Rectangle workArea, StatusView view)
    {
        var previous = new HashSet<HwndSource>(PresentationSource.CurrentSources.OfType<HwndSource>());
        strip.Present(fixture, 96, view, false, workArea, fixture);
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
