using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

internal static class Program
{
    private const string InstanceMutexName = @"Local\MagpieLens";
    private const string ReopenEventName = @"Local\MagpieLensReopen";

    [STAThread]
    private static void Main(string[] args)
    {
        bool isFirst;
        using (var reopenEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ReopenEventName))
        using (var instance = new Mutex(true, InstanceMutexName, out isFirst))
        {
            if (!isFirst)
            {
                reopenEvent.Set();
                return;
            }

            DesktopWindow.EnablePerMonitorDpi();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string usagePath = UsagePath(args);
            bool showOverlay = !IsPreviousOverlayRunning();
            using (var overlay = new OverlayContext(new LocalStats(usagePath), reopenEvent, showOverlay))
                Application.Run(overlay);

            instance.ReleaseMutex();
        }
    }

    private static string UsagePath(string[] args)
    {
        for (int index = 0; index + 1 < args.Length; index++)
        {
            if (args[index] == "--usage-log")
                return args[index + 1];
        }
        return LocalStats.DefaultUsagePath();
    }

    private static bool IsPreviousOverlayRunning()
    {
        try
        {
            using (Mutex.OpenExisting(@"Local\MagpieCodexTps"))
                return true;
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            return false;
        }
    }
}

internal sealed class LocalStats
{
    private readonly string usagePath;
    private readonly CodexChats chats;
    private readonly string shellStatePath;
    private readonly TurnUsageReader turnReader = new TurnUsageReader();
    private ChatTurn lastTurn;
    private Guid currentChat;
    private Guid activePin;
    private long lastLength = -1;
    private DateTime lastWrite;
    private UsageSample sample;

    internal CodexChats Chats { get { return chats; } }
    internal string UsagePath { get { return usagePath; } }

    internal LocalStats(string path)
    {
        usagePath = path;
        string codexHome = FirstPath(Environment.GetEnvironmentVariable("CODEX_HOME"), Path.Combine(UserProfile(), ".codex"));
        string sqliteHome = Environment.GetEnvironmentVariable("CODEX_SQLITE_HOME");
        chats = new CodexChats(FirstPath(sqliteHome, codexHome));
        shellStatePath = Path.Combine(codexHome, ".codex-global-state.sqlite");
        Guid.TryParse(Environment.GetEnvironmentVariable("CODEX_THREAD_ID"), out currentChat);
    }

    internal static string DefaultUsagePath()
    {
        string config = FirstPath(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"), Path.Combine(UserProfile(), ".config"));
        return Path.Combine(config, "magpie", "usage.jsonl");
    }

    internal StatusView Refresh()
    {
        return Refresh(Guid.Empty);
    }

    internal StatusView Refresh(Guid pinnedThread)
    {
        ChatTurn recent = pinnedThread == Guid.Empty ? chats.ReadLatest() : chats.ReadLatest(pinnedThread);
        Guid selected = pinnedThread;
        if (selected == Guid.Empty)
            selected = recent == null ? chats.LastSubmitted() : recent.ThreadId;
        if (activePin != pinnedThread || (selected != Guid.Empty && selected != currentChat))
        {
            activePin = pinnedThread;
            currentChat = selected;
            lastLength = -1;
            sample = null;
            lastTurn = null;
        }
        if (recent != null)
            lastTurn = recent;
        TurnUsage tokens = lastTurn == null ? null : turnReader.Read(lastTurn);
        StatusView result = StatusView.From(currentChat, ReadSpeed(), tokens,
            lastTurn == null ? null : lastTurn.CompletedSeconds, lastTurn == null ? null : lastTurn.CompletedTurns);
        result.Layout = ComposerLayout.Read(shellStatePath, currentChat);
        return result;
    }

    private UsageSample ReadSpeed()
    {
        if (currentChat == Guid.Empty)
            return null;
        try
        {
            var file = new FileInfo(usagePath);
            if (!file.Exists)
            {
                lastLength = -1;
                sample = null;
                return null;
            }
            long length = file.Length;
            DateTime write = file.LastWriteTimeUtc;
            if (length != lastLength || write != lastWrite)
            {
                sample = UsageLedger.ReadRecent(usagePath, currentChat);
                lastLength = length;
                lastWrite = write;
            }
            return sample;
        }
        catch (IOException) { return sample; }
        catch (UnauthorizedAccessException) { return sample; }
    }

    private static string UserProfile()
    {
        return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    private static string FirstPath(params string[] paths)
    {
        foreach (string path in paths)
        {
            if (!string.IsNullOrWhiteSpace(path))
                return path;
        }
        return null;
    }
}

internal sealed class OverlayContext : ApplicationContext
{
    private readonly DesktopWindow desktop = new DesktopWindow();
    private readonly StatusStripWindow strip = new StatusStripWindow(DockPosition.LoadDefault());
    private readonly Timer timer = new Timer { Interval = 200 };
    private readonly ContextMenuStrip menu = new ContextMenuStrip();
    private readonly ToolStripMenuItem autoFollowItem = new ToolStripMenuItem("自动跟随");
    private readonly ToolStripMenuItem fixedSessionItem = new ToolStripMenuItem("固定会话");
    private readonly ToolStripMenuItem overlayItem = new ToolStripMenuItem("显示状态栏");
    private readonly ToolStripMenuItem[] statusItems = new ToolStripMenuItem[4];
    private readonly NotifyIcon tray;
    private readonly Icon trayIcon;
    private readonly LocalStats stats;
    private readonly Dashboard dashboard;
    private readonly EventWaitHandle reopenEvent;
    private Task<StatusView> pending;
    private long pendingVersion;
    private long pinVersion;
    private DateTime nextRefresh;
    private StatusView view = StatusView.From(Guid.Empty, null, null, null, null);
    private Guid pinnedThread;

    internal OverlayContext(LocalStats stats, EventWaitHandle reopenEvent, bool showOverlay)
    {
        this.stats = stats;
        this.reopenEvent = reopenEvent;

        var openItem = new ToolStripMenuItem("打开用量看板");
        openItem.Click += delegate { dashboard.Open(); };
        menu.Items.Add(openItem);

        autoFollowItem.Checked = true;
        autoFollowItem.Click += delegate { SetPinned(Guid.Empty); };
        menu.Items.Add(autoFollowItem);

        fixedSessionItem.DropDownItems.Add(new ToolStripMenuItem("正在读取会话…") { Enabled = false });
        fixedSessionItem.DropDownOpening += PopulateFixedSessions;
        menu.Items.Add(fixedSessionItem);

        overlayItem.CheckOnClick = true;
        overlayItem.Checked = showOverlay;
        overlayItem.CheckedChanged += ToggleOverlay;
        menu.Items.Add(overlayItem);

        menu.Items.Add("恢复状态栏自动位置", null, delegate {
            strip.ResetPosition();
            nextRefresh = DateTime.MinValue;
        });

        menu.Items.Add(new ToolStripSeparator());
        for (int index = 0; index < statusItems.Length; index++)
        {
            statusItems[index] = new ToolStripMenuItem { Enabled = false };
            menu.Items.Add(statusItems[index]);
        }

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出 Magpie Lens", null, (sender, args) => ExitThread());

        dashboard = new Dashboard(stats.UsagePath, stats.Chats, SetPinned);
        trayIcon = LensIcon.Create();
        tray = new NotifyIcon {
            Text = "Magpie Lens",
            Icon = trayIcon,
            ContextMenuStrip = menu,
            Visible = true
        };
        tray.MouseClick += OpenFromTray;
        tray.MouseDoubleClick += OpenFromTray;
        UpdateTrayStats();

        timer.Tick += OnTick;
        dashboard.Open();
        timer.Start();
    }

    private void OpenFromTray(object sender, MouseEventArgs args)
    {
        if (args.Button == MouseButtons.Left)
            dashboard.Open();
    }

    private void PopulateFixedSessions(object sender, EventArgs args)
    {
        ToolStripItemCollection items = fixedSessionItem.DropDownItems;
        while (items.Count > 0)
        {
            ToolStripItem oldItem = items[0];
            items.RemoveAt(0);
            oldItem.Dispose();
        }
        foreach (ChatSession session in stats.Chats.ReadRecentSessions(12))
        {
            if (session == null || session.ThreadId == Guid.Empty)
                continue;
            string label = MenuLabel(session.Title, 32);
            if (!string.IsNullOrWhiteSpace(session.Project))
                label += "  ·  " + MenuLabel(session.Project, 18);
            Guid threadId = session.ThreadId;
            var item = new ToolStripMenuItem(label) { Checked = threadId == pinnedThread };
            item.Click += delegate { SetPinned(threadId); };
            items.Add(item);
        }
        if (items.Count == 0)
            items.Add(new ToolStripMenuItem("暂无可固定会话") { Enabled = false });
    }

    private static string MenuLabel(string text, int limit)
    {
        string label = string.Join(" ", text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
        var characters = new StringInfo(label);
        if (characters.LengthInTextElements > limit)
            label = characters.SubstringByTextElements(0, limit - 1) + "…";
        return label.Replace("&", "&&");
    }

    private void SetPinned(Guid threadId)
    {
        pinnedThread = threadId;
        pinVersion++;
        nextRefresh = DateTime.MinValue;
        view = StatusView.From(Guid.Empty, null, null, null, null);
        UpdateTrayStats();
        strip.Hide();
        autoFollowItem.Checked = threadId == Guid.Empty;
        dashboard.SetPin(threadId);
    }

    private void ToggleOverlay(object sender, EventArgs args)
    {
        if (!overlayItem.Checked)
            strip.Hide();
        else
            nextRefresh = DateTime.MinValue;
    }

    private void OnTick(object sender, EventArgs args)
    {
        if (reopenEvent.WaitOne(0))
            dashboard.Open();

        CompleteRefresh();
        if (pending == null && DateTime.UtcNow >= nextRefresh)
        {
            nextRefresh = DateTime.UtcNow.AddMilliseconds(1400);
            Guid thread = pinnedThread;
            pendingVersion = pinVersion;
            pending = Task.Run(() => stats.Refresh(thread));
        }
        Rectangle client;
        int dpi;
        if (!overlayItem.Checked || !desktop.TryGetForegroundClient(out client, out dpi))
        {
            if (strip.Visible)
                strip.Hide();
            return;
        }
        strip.Present(view.Layout.ChatArea(client, dpi), dpi, view, desktop.Dark, desktop.WorkingArea, desktop.HostBounds);
    }

    private void CompleteRefresh()
    {
        if (pending == null || !pending.IsCompleted)
            return;
        if (pending.Status == TaskStatus.RanToCompletion && pendingVersion == pinVersion)
        {
            view = pending.Result;
            UpdateTrayStats();
        }
        if (pending.IsFaulted)
            pending.Exception.Handle(error => true);
        pending = null;
    }

    private void UpdateTrayStats()
    {
        for (int index = 0; index < statusItems.Length; index++)
            statusItems[index].Text = (view.Items[index].Title + " · " + view.Items[index].Caption).Replace("&", "&&");
        tray.Text = "速度 " + TooltipPart(view.Items[0].Caption, 14) + "\n用量 " +
            TooltipPart(view.Items[1].Caption.Replace(" tok · 缓存命中 ", " · "), 14) + "\n耗时 " +
            TooltipPart(view.Items[2].Caption.Replace("总耗时 ", ""), 10) + "\n上下文 " + TooltipPart(view.Items[3].Caption, 6);
    }

    private static string TooltipPart(string value, int limit)
    {
        value = value ?? "—";
        return value.Length <= limit ? value : value.Substring(0, limit - 1) + "…";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            tray.Dispose();
            trayIcon.Dispose();
            menu.Dispose();
            dashboard.Close();
            strip.Dispose();
        }
        base.Dispose(disposing);
    }
}
