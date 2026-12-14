using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

internal static class TurnUsageTests
{
    private static readonly Guid Thread = new Guid("11111111-1111-4111-8111-111111111111");
    private static readonly Encoding Utf8 = new UTF8Encoding(false);

    internal static void Run()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MagpieTurnTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            ReadsCompletedAndLiveTurns(directory);
            DiagnosesUnmatchedPinnedSession(directory);
            ReadsChatIdFromLegacySchema(directory);
            ReadsDistinctCallsAndContext(directory);
            ReadsExtendedPrefixRolloutPaths(directory);
            IgnoresUnsupportedPathNamespaces(directory);
            ReportsMissingRolloutFiles(directory);
            TailsPartialWritesAndStopsAtNextTurn(directory);
            SkipsInvalidTimingWindows(directory);
            KeepsMissingMeasurementsUnknown(directory);
        }
        finally { Directory.Delete(directory, true); }
    }

    private static void ReadsChatIdFromLegacySchema(string directory)
    {
        string legacy = Path.Combine(directory, "legacy");
        Directory.CreateDirectory(legacy);
        string history = Path.Combine(legacy, "thread_history_1.sqlite");
        string state = Path.Combine(legacy, "state_1.sqlite");
        CreateDatabase(state, "CREATE TABLE threads(id,archived,originator,thread_source,agent_role,updated_at_ms);"
            + "INSERT INTO threads VALUES('" + Thread + "',0,'Codex Desktop','user',NULL,10);");
        CreateDatabase(history, "CREATE TABLE thread_turns(thread_id,first_user_item_id,started_at,rollout_ordinal);"
            + "INSERT INTO thread_turns VALUES('" + Thread + "','u',1,1);");
        Equal(Thread, new CodexChats(legacy).LastSubmitted());
        Equal(Thread, CodexChats.ReadLastSubmitted(history, state));
        string ledger = Path.Combine(legacy, "usage.jsonl");
        File.WriteAllText(ledger, "{\"t\":\"2026-12-11T10:00:00Z\",\"session\":\"" + Thread
            + "\",\"agent\":\"codex\",\"status\":200,\"ep\":\"/v1/responses\",\"out\":100,\"ms\":2000}\n", Utf8);
        string previousSqlite = Environment.GetEnvironmentVariable("CODEX_SQLITE_HOME");
        string previousHome = Environment.GetEnvironmentVariable("CODEX_HOME");
        string previousThread = Environment.GetEnvironmentVariable("CODEX_THREAD_ID");
        try
        {
            Environment.SetEnvironmentVariable("CODEX_SQLITE_HOME", legacy);
            Environment.SetEnvironmentVariable("CODEX_HOME", legacy);
            Environment.SetEnvironmentVariable("CODEX_THREAD_ID", null);
            StatusView live = new LocalStats(ledger).Refresh();
            Equal(Thread, live.ChatId);
            Equal("均速 50 tok/s", live.Items[0].Caption);
            Equal(DataSourceCondition.Ready, live.Diagnostics.UsageLog.Condition);
            Equal(DataSourceCondition.Waiting, live.Diagnostics.ChatDatabase.Condition);
            Equal(DataSourceCondition.Waiting, live.Diagnostics.CurrentTurn.Condition);
        }
        finally
        {
            Environment.SetEnvironmentVariable("CODEX_SQLITE_HOME", previousSqlite);
            Environment.SetEnvironmentVariable("CODEX_HOME", previousHome);
            Environment.SetEnvironmentVariable("CODEX_THREAD_ID", previousThread);
        }
    }

    private static void ReadsCompletedAndLiveTurns(string directory)
    {
        string rollout = Path.Combine(directory, "对话.jsonl");
        CreateDatabase(Path.Combine(directory, "state_5.sqlite"), @"
            CREATE TABLE threads(id,rollout_path,archived,originator,thread_source,agent_role,updated_at_ms);
            INSERT INTO threads VALUES('" + Thread + "','" + rollout.Replace("'", "''") + @"',0,'Codex Desktop','user',NULL,10);
            INSERT INTO threads VALUES('22222222-2222-4222-8222-222222222222','other',0,'Codex Desktop','subagent','worker',99);");
        CreateDatabase(Path.Combine(directory, "thread_history_1.sqlite"), @"
            CREATE TABLE thread_turns(thread_id,turn_id,started_at,completed_at,duration_ms,status,first_user_item_id,rollout_ordinal,rollout_byte_offset,rollout_end_byte_offset);
            INSERT INTO thread_turns VALUES('" + Thread + @"','a',1,3,1999,'completed','u',1,0,20);
            INSERT INTO thread_turns VALUES('" + Thread + @"','b',4,6,2500,'completed','u',2,20,40);
            INSERT INTO thread_turns VALUES('" + Thread + @"','c',7,9,4999,'interrupted','u',3,40,60);
            INSERT INTO thread_turns VALUES('" + Thread + @"','d',10,11,NULL,'completed','u',4,60,80);
            INSERT INTO thread_turns VALUES('" + Thread + @"','live',12,NULL,NULL,'inProgress','u',5,80,NULL);
            INSERT INTO thread_turns VALUES('22222222-2222-4222-8222-222222222222','worker',99,NULL,NULL,'inProgress','u',6,100,NULL);");
        var chats = new CodexChats(directory);
        ChatTurn turn = chats.ReadLatest();
        Equal(Thread, chats.LastSubmitted());
        Equal(Thread, turn.ThreadId);
        Equal("live", turn.TurnId);
        Equal(rollout, turn.RolloutPath);
        Equal(80L, turn.RolloutOffset);
        Equal(null, turn.RolloutEndOffset);
        Equal(4L, turn.CompletedSeconds);
        Equal(2, turn.CompletedTurns);
    }

    private static void DiagnosesUnmatchedPinnedSession(string directory)
    {
        string previousSqlite = Environment.GetEnvironmentVariable("CODEX_SQLITE_HOME");
        string previousHome = Environment.GetEnvironmentVariable("CODEX_HOME");
        string previousThread = Environment.GetEnvironmentVariable("CODEX_THREAD_ID");
        try
        {
            Environment.SetEnvironmentVariable("CODEX_SQLITE_HOME", directory);
            Environment.SetEnvironmentVariable("CODEX_HOME", directory);
            Environment.SetEnvironmentVariable("CODEX_THREAD_ID", null);
            var stats = new LocalStats(Path.Combine(directory, "missing-usage.jsonl"));
            StatusView matched = stats.Refresh(Thread);
            Equal(DataSourceCondition.Ready, matched.Diagnostics.ChatDatabase.Condition);
            Guid missingThread = new Guid("33333333-3333-4333-8333-333333333333");
            StatusView unmatched = stats.Refresh(missingThread);
            Equal(missingThread, unmatched.ChatId);
            Equal(DataSourceCondition.Waiting, unmatched.Diagnostics.ChatDatabase.Condition);
            Equal("数据库可读，尚未匹配会话", unmatched.Diagnostics.ChatDatabase.Description);
        }
        finally
        {
            Environment.SetEnvironmentVariable("CODEX_SQLITE_HOME", previousSqlite);
            Environment.SetEnvironmentVariable("CODEX_HOME", previousHome);
            Environment.SetEnvironmentVariable("CODEX_THREAD_ID", previousThread);
        }
    }

    private static void ReadsDistinctCallsAndContext(string directory)
    {
        string path = Path.Combine(directory, "turns.jsonl");
        string prior = Begin("prior") + Count(1, Tokens(200, 50, 8), Tokens(5000, 2000, 100));
        string selected = Begin("selected") + Count(5, Tokens(200, 50, 8), Tokens(5000, 2000, 100));
        File.WriteAllText(path, prior + selected, Utf8);
        var reader = new TurnUsageReader();
        ChatTurn turn = Turn(path, "selected", Utf8.GetByteCount(prior));
        Equal(null, reader.Read(turn).Input);
        string first = Count(7, Tokens(100, 60, 20), Tokens(5100, 2060, 120));
        string replay = Count(8, Tokens(100, 60, 20), Tokens(5100, 2060, 120));
        string next = Count(12, Tokens(300, 90, 80), Tokens(5400, 2150, 200));
        string other = Begin("other") + Count(13, Tokens(500, 200, 100), Tokens(5900, 2350, 300));
        File.AppendAllText(path, first + replay + next + other, Utf8);
        turn.RolloutEndOffset = Utf8.GetByteCount(prior + selected + first + replay + next);
        TurnUsage usage = reader.Read(turn);
        Equal(400L, usage.Input);
        Equal(150L, usage.Cached);
        Equal(100L, usage.Output);
        Equal(380L, usage.ContextUsed);
        Equal(200000L, usage.ContextLimit);
        Equal(DataSourceCondition.Ready, usage.SourceStatus.Condition);
        Equal(100.0 / 7.0, usage.Throughput);
        Equal(100L, reader.Read(turn).Output);
        TurnUsage following = reader.Read(Turn(path, "other", turn.RolloutEndOffset.Value));
        Equal(500L, following.Input);
        Equal(100L, following.Output);
        Equal(null, following.Throughput);
        Equal(400L, usage.Input);
    }

    private static void TailsPartialWritesAndStopsAtNextTurn(string directory)
    {
        string path = Path.Combine(directory, "live.jsonl");
        var turn = Turn(path, "live", 0);
        var reader = new TurnUsageReader();
        string partial = Count(1, Tokens(30, 0, 5), Tokens(30, 0, 5));
        File.WriteAllText(path, Begin("live") + partial.Substring(0, partial.Length / 2), Utf8);
        Equal(null, reader.Read(turn).Output);
        File.AppendAllText(path, partial.Substring(partial.Length / 2, partial.Length - partial.Length / 2 - 1), Utf8);
        Equal(null, reader.Read(turn).Output);
        File.AppendAllText(path, "\n", Utf8);
        TurnUsage first = reader.Read(turn);
        Equal(5L, first.Output);
        Equal(0L, first.Cached);
        string unrelated = "{\"type\":\"response_item\",\"payload\":{\"type\":\"message\",\"text\":\"" + new string('x', 180000) + "\"}}\n";
        File.AppendAllText(path, unrelated + Count(2, Tokens(50, 60, 15), Tokens(80, 60, 20)) + Begin("new")
            + Count(3, Tokens(100, 0, 50), Tokens(180, 60, 70)), Utf8);
        TurnUsage second = reader.Read(turn);
        Equal(80L, second.Input);
        Equal(50L, second.Cached);
        Equal(20L, second.Output);
        Equal(15.0, second.Throughput);
        Equal(5L, first.Output);
    }

    private static void ReadsExtendedPrefixRolloutPaths(string directory)
    {
        string path = Path.Combine(directory, "扩展路径.jsonl");
        File.WriteAllText(path, Begin("extended")
            + Count(1, Tokens(80, 20, 15), Tokens(80, 20, 15)), Utf8);
        string extendedPath = @"\\?\" + Path.GetFullPath(path);
        TurnUsage usage = new TurnUsageReader().Read(Turn(extendedPath, "extended", 0));
        Equal(80L, usage.Input);
        Equal(20L, usage.Cached);
        Equal(15L, usage.Output);
        Equal(95L, usage.ContextUsed);
        Equal(200000L, usage.ContextLimit);
    }

    private static void IgnoresUnsupportedPathNamespaces(string directory)
    {
        string path = Path.Combine(directory, "namespace.jsonl");
        File.WriteAllText(path, Begin("namespace")
            + Count(1, Tokens(80, 20, 15), Tokens(80, 20, 15)), Utf8);
        string previousDirectory = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(directory);
            TurnUsage usage = new TurnUsageReader().Read(Turn(@"\\?\namespace.jsonl", "namespace", 0));
            Equal(null, usage.Input);
        }
        finally { Directory.SetCurrentDirectory(previousDirectory); }
    }

    private static void ReportsMissingRolloutFiles(string directory)
    {
        string path = Path.Combine(directory, "missing-rollout.jsonl");
        TurnUsage usage = new TurnUsageReader().Read(Turn(path, "missing", 0));
        Equal(DataSourceCondition.Missing, usage.SourceStatus.Condition);
        Equal("找不到当前轮日志文件", usage.SourceStatus.Description);
    }

    private static void SkipsInvalidTimingWindows(string directory)
    {
        string path = Path.Combine(directory, "timing.jsonl");
        File.WriteAllText(path, Begin("rate")
            + Count(1, Tokens(10, 0, 5), Tokens(10, 0, 5))
            + Count(1.25, Tokens(10, 0, 50), Tokens(20, 0, 55))
            + Count(1.75, Tokens(10, 0, 30), Tokens(30, 0, 85))
            + Count(121.75, Tokens(10, 0, 250), Tokens(40, 0, 335))
            + Count(242, Tokens(10, 0, 90), Tokens(50, 0, 425)), Utf8);
        TurnUsage usage = new TurnUsageReader().Read(Turn(path, "rate", 0));
        Equal(425L, usage.Output);
        Equal(280.0 / 120.5, usage.Throughput);
    }

    private static void KeepsMissingMeasurementsUnknown(string directory)
    {
        string path = Path.Combine(directory, "partial-metadata.jsonl");
        File.WriteAllText(path, Begin("partial") + "broken line\n"
            + Count(1, "{\"input_tokens\":80,\"output_tokens\":5}", "null").Replace("200000", "null"), Utf8);
        var reader = new TurnUsageReader();
        TurnUsage usage = reader.Read(Turn(path, "partial", 0));
        Equal(80L, usage.Input);
        Equal(5L, usage.Output);
        Equal(null, usage.Cached);
        Equal(null, usage.ContextLimit);
        Equal(null, usage.ContextUsed);
        Equal(null, usage.Throughput);
        Equal(null, reader.Read(Turn(path, "wrong", 0)).Input);
        Equal(null, reader.Read(null).Input);
    }

    private static ChatTurn Turn(string path, string id, long offset)
    {
        return new ChatTurn { ThreadId = Thread, TurnId = id, RolloutPath = path, RolloutOffset = offset };
    }

    private static string Begin(string turnId)
    {
        return "{\"timestamp\":\"2026-01-01T00:00:00Z\",\"ordinal\":1,\"type\":\"event_msg\",\"payload\":{\"type\":\"task_started\",\"turn_id\":\"" + turnId + "\"}}\n";
    }

    private static string Count(double seconds, string last, string total)
    {
        string stamp = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds).ToString("o", CultureInfo.InvariantCulture);
        return "{\"timestamp\":\"" + stamp + "\",\"type\":\"event_msg\",\"payload\":{\"type\":\"token_count\",\"info\":{\"total_token_usage\":"
            + total + ",\"last_token_usage\":" + last + ",\"model_context_window\":200000}}}\n";
    }

    private static string Tokens(long input, long cached, long output)
    {
        return string.Format(CultureInfo.InvariantCulture, "{{\"input_tokens\":{0},\"cached_input_tokens\":{1},\"output_tokens\":{2},\"total_tokens\":{3}}}",
            input, cached, output, input + output);
    }

    private static void CreateDatabase(string path, string sql)
    {
        IntPtr connection;
        Equal(0, sqlite3_open16(path, out connection));
        try { Equal(0, sqlite3_exec(connection, Utf8.GetBytes(sql + "\0"), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero)); }
        finally { sqlite3_close(connection); }
    }

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int sqlite3_open16(string name, out IntPtr connection);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_exec(IntPtr connection, byte[] sql, IntPtr callback, IntPtr context, IntPtr error);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr connection);

    private static void Equal<T>(T expected, T actual)
    {
        if (!object.Equals(expected, actual))
            throw new InvalidOperationException("Expected " + expected + ", got " + actual);
    }
}
