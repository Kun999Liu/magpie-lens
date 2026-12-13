using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

internal static class Tests
{
    private static readonly Guid Chat = new Guid("10000000-0000-4000-8000-000000000001");
    private static readonly Guid OtherChat = new Guid("10000000-0000-4000-8000-000000000002");

    [STAThread]
    private static int Main(string[] args)
    {
        DesktopWindow.EnablePerMonitorDpi();
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        Action[] tests = { SelectsLatestValidRequestForChat, UsesNativeSessionId, ComputesStreamRate,
            IncludesTimedReasoning, HandlesBufferedReplies, LabelsMissingStreamTiming, HandlesPartialLines,
            FormatsUsageRowAndDetails, KeepsUnknownValuesDistinctFromZero, PinsBadgeInsideBottomEdge, CentersWithinChatPane,
            TurnUsageTests.Run, StatusStripTests.Run };
        foreach (Action test in tests)
        {
            try
            {
                test();
                Console.WriteLine("PASS " + test.Method.Name);
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("FAIL " + test.Method.Name + ": " + error.Message);
                return 1;
            }
        }
        Console.WriteLine(tests.Length + " tests passed.");
        if (Array.IndexOf(args, "--live") >= 0)
        {
            string codeHome = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (string.IsNullOrWhiteSpace(codeHome))
                codeHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
            string sqliteHome = Environment.GetEnvironmentVariable("CODEX_SQLITE_HOME");
            if (string.IsNullOrWhiteSpace(sqliteHome))
                sqliteHome = codeHome;
            Guid actualChat = new CodexChats(sqliteHome).LastSubmitted();
            if (actualChat == Guid.Empty)
            {
                Console.Error.WriteLine("Live check could not match the latest desktop submission.");
                return 1;
            }
            UsageSample sample = UsageLedger.ReadRecent(LocalStats.DefaultUsagePath(), actualChat);
            StatusView live = new LocalStats(LocalStats.DefaultUsagePath()).Refresh();
            if (sample == null || live.ChatId != actualChat)
            {
                Console.Error.WriteLine("Live check found no completed Magpie request for that chat.");
                return 1;
            }
            Console.WriteLine("Live desktop chat matched: " + string.Join(" | ", Array.ConvertAll(live.Items, item => item.Caption)));
            ProbeCodexWindow();
            ProbeStatusStrip(live);
        }
        int preview = Array.IndexOf(args, "--preview");
        if (preview >= 0 && preview + 1 < args.Length)
        {
            UsageSample speed = Read(Record(Chat, "10", 240, 4000, 1000, ",\"flow_ms\":2500"));
            var tokens = new TurnUsage { Input = 10000, Cached = 7500, Output = 2000, ContextUsed = 8000, ContextLimit = 32000, Throughput = 32.4 };
            StatusStripTests.SavePreview(StatusView.From(Chat, speed, tokens, 65, 2), args[preview + 1]);
        }
        return 0;
    }

    private static void SelectsLatestValidRequestForChat()
    {
        UsageSample sample = Read(
            Record(Chat, "10", 160, 3000, 1000, ",\"flow_ms\":1600"),
            Record(OtherChat, "12", 900, 3000, 1000),
            Record(Chat, "13", 400, 3000, 1000, ",\"kind\":\"thread_title\""),
            Record(Chat, "14", 750, 3000, 1000).Replace("\"status\":200", "\"status\":429"),
            Record(Chat, "10", 360, 3000, 1000).Replace("/v1/responses", "/v1/responses/compact"),
            Record(Chat, "09", 720, 3000, 1000));
        Equal(80, sample.TokensPerSecond);
    }

    private static void UsesNativeSessionId()
    {
        UsageSample sample = Read(Record(OtherChat, "10", 160, 3000, 1000, ",\"flow_ms\":1600,\"native_session\":\"" + Chat + "\""));
        Equal(80, sample.TokensPerSecond);
    }

    private static void ComputesStreamRate()
    {
        UsageSample sample = Read(Record(Chat, "10", 200, 5000, 1000, ",\"flow_ms\":3400").Replace("/v1/responses", "/v1/responses → /v1/chat/completions"));
        Equal(50, sample.TokensPerSecond);
        Equal(false, sample.IsEndToEnd);
    }

    private static void IncludesTimedReasoning()
    {
        UsageSample sample = Read(Record(Chat, "10", 360, 5000, 3500,
            ",\"first_text_ms\":3500,\"first_reasoning_ms\":500,\"flow_ms\":1200,\"reasoning_hidden\":true"));
        Equal(80, sample.TokensPerSecond);
        Equal(false, sample.IsEndToEnd);
    }

    private static void HandlesBufferedReplies()
    {
        UsageSample burst = Read(Record(Chat, "10", 600, 12000, 11942, ",\"flow_ms\":1"));
        Equal(50, burst.TokensPerSecond);
        Equal(true, burst.IsEndToEnd);

        UsageSample held = Read(Record(Chat, "10", 600, 12000, 10000, ",\"first_text_ms\":10000,\"flow_ms\":8"));
        Equal(50, held.TokensPerSecond);
        Equal(true, held.IsEndToEnd);
    }

    private static void LabelsMissingStreamTiming()
    {
        foreach (string extra in new[] { "", ",\"flow_ms\":0" })
        {
            UsageSample sample = Read(Record(Chat, "10", 200, 5000, 1000, extra));
            Equal(true, sample.IsEndToEnd);
            Equal(40, sample.TokensPerSecond);
        }
    }

    private static void HandlesPartialLines()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, new string(' ', 5000) + "\n" + Record(Chat, "10", 150, 3500, 1000, ",\"flow_ms\":2300") + "\n{\"out\":");
            using (var writer = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
            {
                UsageSample sample = UsageLedger.ReadRecent(path, Chat, 1024);
                Equal(60, sample.TokensPerSecond);
            }
        }
        finally
        {
            File.Delete(path);
        }
        Equal<UsageSample>(null, Read(Record(OtherChat, "10", 160, 3000, 1000), "not json"));
    }

    private static void FormatsUsageRowAndDetails()
    {
        UsageSample speed = Read(Record(Chat, "10", 240, 4000, 1000, ",\"flow_ms\":2500"));
        var tokens = new TurnUsage { Input = 10000, Cached = 7500, Output = 2000, ContextUsed = 8000, ContextLimit = 32000, Throughput = 32.4 };
        StatusView view = StatusView.From(Chat, speed, tokens, 65, 2);
        Equal(4, view.Items.Length);
        Equal("80 tok/s", view.Items[0].Caption);
        Equal("60 tok/s", Array.Find(view.Items[0].Details, entry => entry.Key == "请求均速").Value);
        Equal("12K tok · 缓存命中 75.0%", view.Items[1].Caption);
        Equal("2,500 tok", Array.Find(view.Items[1].Details, entry => entry.Key == "未缓存输入").Value);
        Equal("2", Array.Find(view.Items[2].Details, entry => entry.Key == "已计时轮次").Value);
        Equal("25%", view.Items[3].Caption);
        Equal<double?>(0.25, view.Items[3].Fraction);
    }

    private static void KeepsUnknownValuesDistinctFromZero()
    {
        var tokens = new TurnUsage { Input = 100, Cached = 0, Output = 5 };
        StatusView view = StatusView.From(Chat, null, tokens, null, null);
        Equal("— tok/s", view.Items[0].Caption);
        Equal("105 tok · 缓存命中 0.0%", view.Items[1].Caption);
        Equal<double?>(null, view.Items[3].Fraction);
        Equal("—", Array.Find(view.Items[2].Details, entry => entry.Key == "已计时轮次").Value);
    }

    private static void PinsBadgeInsideBottomEdge()
    {
        var client = new Rectangle(-1600, 120, 1410, 800);
        var badge = new Size(156, 27);
        Rectangle placement = BadgePlacement.BottomOf(client, badge, 144);
        Equal(true, client.Contains(placement));
        Equal(client.Bottom - 9, placement.Bottom);
        Equal(placement, BadgePlacement.BottomOf(new Rectangle(-1600, 220, 1410, 700), badge, 144));
    }

    private static void CentersWithinChatPane()
    {
        var host = new Rectangle(-1500, 72, 1300, 740);
        var layout = new ComposerLayout(300, .5, true, false);
        Equal(new Rectangle(-1200, 72, 516, 740), layout.ChatArea(host, 96));
        Equal(Rectangle.Empty, new ComposerLayout(300, .5, true, true).ChatArea(host, 96));
        var compact = new Rectangle(0, 0, 520, 600);
        Equal(compact, new ComposerLayout(300, null, false, false).ChatArea(compact, 96));
    }

    private static void ProbeStatusStrip(StatusView live)
    {
        var fixture = new Rectangle(SystemInformation.VirtualScreen.Right + 80, 80, 840, 450);
        using (var strip = new StatusStripWindow())
        {
            strip.Present(fixture, 96, live, false);
            Equal(true, strip.Visible);
            strip.Hide();
            Equal(false, strip.Visible);
        }
        Console.WriteLine("Rendered all four live items in the status strip.");
    }

    private static void ProbeCodexWindow()
    {
        bool found = false;
        foreach (Process process in Process.GetProcessesByName("ChatGPT"))
        {
            using (process)
                found |= DesktopWindow.IsCodexWindow(process.MainWindowHandle, (uint)process.Id);
        }
        Equal(true, found);
        Console.WriteLine("Recognized the installed Codex desktop window.");
    }

    private static UsageSample Read(params string[] records)
    {
        using (var reader = new StringReader(string.Join("\n", records)))
            return UsageLedger.FindLatest(reader, Chat);
    }

    private static string Record(Guid chat, string second, int output, int duration, int ttft, string extra = "")
    {
        return "{\"t\":\"2026-12-11T20:15:" + second + ".450+08:00\",\"agent\":\"codex\",\"session\":\""
            + chat + "\",\"ep\":\"/v1/responses\",\"status\":200,\"out\":" + output
            + ",\"ms\":" + duration + ",\"ttft_ms\":" + ttft + extra + "}";
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!object.Equals(expected, actual))
            throw new InvalidOperationException("Expected " + expected + ", got " + actual);
    }
}
