using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

internal sealed class ChatTurn
{
    internal Guid ThreadId;
    internal string TurnId;
    internal long? CompletedSeconds;
    internal int? CompletedTurns;
    internal string RolloutPath;
    internal long? RolloutOffset;
    internal long? RolloutEndOffset;
}

internal sealed class ChatSession
{
    internal readonly Guid ThreadId;
    internal readonly string Title;
    internal readonly long? UpdatedAtMs;
    internal readonly string Project;

    internal ChatSession(Guid threadId, string title, long? updatedAtMs, string project = "")
    {
        ThreadId = threadId;
        Title = string.IsNullOrWhiteSpace(title) ? "未命名会话 · " + threadId.ToString("N").Substring(0, 8)
            : title.Trim().Split('\r', '\n')[0];
        UpdatedAtMs = updatedAtMs;
        Project = project;
    }
}

internal sealed class CodexChats
{
    private readonly string home;
    private const string EligibleThread = @"
        threads.archived = 0 AND threads.originator = 'Codex Desktop'
        AND coalesce(threads.thread_source, 'user') = 'user'
        AND nullif(threads.agent_role, '') IS NULL";
    private const string Submitted = "turns.first_user_item_id <> '' AND turns.started_at IS NOT NULL";
    private const string HasRollout = "trim(threads.rollout_path) <> ''";
    private const string SubmittedFrom = @"
        FROM thread_turns AS turns
        JOIN codex_state.threads AS threads ON threads.id = turns.thread_id
        WHERE " + EligibleThread + " AND " + Submitted;
    private const string TurnFrom = SubmittedFrom + " AND turns.turn_id <> '' AND " + HasRollout;
    private const string TurnOrder = @"
        ORDER BY turns.started_at DESC, threads.updated_at_ms DESC, turns.rollout_ordinal DESC
        LIMIT 1";
    private const string ChatQuery = "SELECT turns.thread_id " + TurnFrom + TurnOrder;
    private const string LegacyChatQuery = "SELECT turns.thread_id " + SubmittedFrom + TurnOrder;

    internal CodexChats(string homeDirectory)
    {
        home = homeDirectory;
    }

    internal Guid LastSubmitted()
    {
        return First(QueryNewest(ReadThreadId, 1, ChatQuery, LegacyChatQuery));
    }

    internal ChatTurn ReadLatest()
    {
        return First(QueryNewest(ReadTurn, 1, TurnQueryFor(null)));
    }

    internal ChatTurn ReadLatest(Guid threadId)
    {
        return threadId == Guid.Empty ? null : First(QueryNewest(ReadTurn, 1, TurnQueryFor(threadId)));
    }

    internal List<ChatSession> ReadRecentSessions(int limit = 12)
    {
        if (limit <= 0)
            return new List<ChatSession>();
        return QueryNewest(ReadSession, limit, SessionQueries());
    }

    internal DataSourceStatus DiagnoseDatabase(bool hasMatchedSession)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(home))
                return new DataSourceStatus("Codex 会话库", DataSourceCondition.Missing, "数据库目录未配置");
            string history = NewestDatabase("thread_history_");
            string state = NewestDatabase("state_");
            if (history == null || state == null)
                return new DataSourceStatus("Codex 会话库", DataSourceCondition.Missing, "未找到会话数据库");
            List<long?> probe = Query(history, state, statement => Integer(statement, 0), 1, "SELECT 1");
            if (probe.Count == 0 || probe[0] != 1)
                return new DataSourceStatus("Codex 会话库", DataSourceCondition.Unavailable, "数据库无法打开或查询");
            return hasMatchedSession
                ? new DataSourceStatus("Codex 会话库", DataSourceCondition.Ready, "数据库可读，已匹配会话")
                : new DataSourceStatus("Codex 会话库", DataSourceCondition.Waiting, "数据库可读，尚未匹配会话");
        }
        catch (UnauthorizedAccessException)
        {
            return new DataSourceStatus("Codex 会话库", DataSourceCondition.Unavailable, "没有读取数据库的权限");
        }
        catch (IOException)
        {
            return new DataSourceStatus("Codex 会话库", DataSourceCondition.Unavailable, "读取数据库目录失败");
        }
        catch (ArgumentException)
        {
            return new DataSourceStatus("Codex 会话库", DataSourceCondition.Unavailable, "数据库目录无效");
        }
    }

    private static string[] SessionQueries()
    {
        var queries = new List<string>();
        AddSessionQueries(queries, "threads.updated_at_ms", "threads.updated_at_ms DESC");
        AddSessionQueries(queries, "threads.updated_at * 1000", "threads.updated_at DESC");
        AddSessionQueries(queries, "NULL", "threads.id DESC");
        return queries.ToArray();
    }

    private static void AddSessionQueries(List<string> queries, string updated, string order)
    {
        string[,] metadata = { { "threads.title", "threads.cwd" }, { "threads.title", "NULL" },
            { "NULL", "threads.cwd" }, { "NULL", "NULL" } };
        for (int index = 0; index < metadata.GetLength(0); index++)
        {
            queries.Add("SELECT threads.id, " + updated + ", " + metadata[index, 0] + ", " + metadata[index, 1] + @"
                FROM codex_state.threads AS threads
                WHERE " + EligibleThread + " AND " + HasRollout + @"
                  AND EXISTS (
                    SELECT 1 FROM thread_turns AS turns
                    WHERE turns.thread_id = threads.id AND turns.turn_id <> '' AND " + Submitted + @"
                  )
                ORDER BY " + order + ", threads.id DESC");
        }
    }

    private List<T> QueryNewest<T>(Func<IntPtr, T> readRow, int limit, params string[] queries)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(home))
                return new List<T>();
            string history = NewestDatabase("thread_history_");
            string state = NewestDatabase("state_");
            return history == null || state == null ? new List<T>() : Query(history, state, readRow, limit, queries);
        }
        catch (IOException) { return new List<T>(); }
        catch (UnauthorizedAccessException) { return new List<T>(); }
        catch (ArgumentException) { return new List<T>(); }
    }

    private string NewestDatabase(string prefix)
    {
        int latestVersion = -1;
        string latestPath = null;
        foreach (string path in Directory.EnumerateFiles(home, prefix + "*.sqlite"))
        {
            string name = Path.GetFileNameWithoutExtension(path);
            int version;
            if (int.TryParse(name.Substring(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out version)
                && version > latestVersion)
            {
                latestVersion = version;
                latestPath = path;
            }
        }
        return latestPath;
    }

    internal static Guid ReadLastSubmitted(string history, string state)
    {
        return First(Query(history, state, ReadThreadId, 1, ChatQuery, LegacyChatQuery));
    }

    private static T First<T>(List<T> rows)
    {
        return rows.Count == 0 ? default(T) : rows[0];
    }

    private static List<T> Query<T>(string history, string state, Func<IntPtr, T> readRow, int limit,
        params string[] queries)
    {
        const int rowAvailable = 100;
        const int readOnlyWithUri = 0x00000001 | 0x00000040;
        var result = new List<T>();
        IntPtr connection = IntPtr.Zero;
        IntPtr statement = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(Utf8(ReadOnlyUri(history)), out connection, readOnlyWithUri, IntPtr.Zero) != 0)
                return result;
            sqlite3_busy_timeout(connection, 125);
            string stateUri = ReadOnlyUri(state).Replace("'", "''");
            if (sqlite3_exec(connection, Utf8("ATTACH DATABASE '" + stateUri + "' AS codex_state"),
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) != 0)
                return result;
            // Older databases can lack optional columns. An empty result is still a valid query.
            foreach (string query in queries)
            {
                IntPtr candidate;
                if (sqlite3_prepare_v2(connection, Utf8(query), -1, out candidate, IntPtr.Zero) != 0)
                    continue;
                statement = candidate;
                while (result.Count < limit && sqlite3_step(statement) == rowAvailable)
                {
                    T row = readRow(statement);
                    if (row != null)
                        result.Add(row);
                }
                break;
            }
            return result;
        }
        catch (DllNotFoundException) { return result; }
        catch (EntryPointNotFoundException) { return result; }
        finally
        {
            if (statement != IntPtr.Zero)
                sqlite3_finalize(statement);
            if (connection != IntPtr.Zero)
                sqlite3_close(connection);
        }
    }

    private static string TurnQueryFor(Guid? threadId)
    {
        string filter = threadId.HasValue ? " AND turns.thread_id = '" + threadId.Value.ToString("D") + "'" : string.Empty;
        return @"
            WITH recent AS (
              SELECT turns.thread_id, turns.turn_id, threads.rollout_path,
                     turns.rollout_byte_offset, turns.rollout_end_byte_offset " + TurnFrom + filter + TurnOrder + @"
            )
            SELECT recent.*, sum(done.duration_ms) / 1000, count(done.duration_ms)
            FROM recent LEFT JOIN thread_turns AS done
              ON done.thread_id = recent.thread_id AND done.status = 'completed'
              AND done.completed_at IS NOT NULL AND done.duration_ms >= 0
            GROUP BY recent.thread_id";
    }

    private static Guid ReadThreadId(IntPtr statement)
    {
        Guid thread;
        return Guid.TryParse(Text(statement, 0), out thread) ? thread : Guid.Empty;
    }

    private static ChatSession ReadSession(IntPtr statement)
    {
        Guid thread = ReadThreadId(statement);
        if (thread == Guid.Empty)
            return null;
        string cwd = (Text(statement, 3) ?? string.Empty).TrimEnd('\\', '/');
        int separator = Math.Max(cwd.LastIndexOf('\\'), cwd.LastIndexOf('/'));
        string project = cwd.EndsWith(":", StringComparison.Ordinal) ? string.Empty : cwd.Substring(separator + 1);
        return new ChatSession(thread, Text(statement, 2), Integer(statement, 1), project);
    }

    private static ChatTurn ReadTurn(IntPtr statement)
    {
        Guid thread = ReadThreadId(statement);
        string turnId = Text(statement, 1);
        if (thread == Guid.Empty || string.IsNullOrEmpty(turnId))
            return null;
        long rounds = sqlite3_column_int64(statement, 6);
        return new ChatTurn {
            ThreadId = thread, TurnId = turnId, RolloutPath = Text(statement, 2),
            RolloutOffset = Integer(statement, 3), RolloutEndOffset = Integer(statement, 4),
            CompletedSeconds = Integer(statement, 5),
            CompletedTurns = rounds > 0 && rounds <= int.MaxValue ? (int?)rounds : null
        };
    }

    private static string Text(IntPtr statement, int column)
    {
        return Marshal.PtrToStringUni(sqlite3_column_text16(statement, column));
    }

    private static long? Integer(IntPtr statement, int column)
    {
        return sqlite3_column_type(statement, column) == 1 ? (long?)sqlite3_column_int64(statement, column) : null;
    }

    private static string ReadOnlyUri(string file)
    {
        return new Uri(Path.GetFullPath(file)).AbsoluteUri + "?mode=ro";
    }

    private static byte[] Utf8(string value)
    {
        return Encoding.UTF8.GetBytes(value + "\0");
    }

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2(byte[] name, out IntPtr connection, int flags, IntPtr vfs);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_busy_timeout(IntPtr connection, int milliseconds);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_exec(IntPtr connection, byte[] sql, IntPtr callback, IntPtr context, IntPtr error);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_prepare_v2(IntPtr connection, byte[] sql, int length, out IntPtr statement, IntPtr tail);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_step(IntPtr statement);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_column_text16(IntPtr statement, int column);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_column_type(IntPtr statement, int column);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern long sqlite3_column_int64(IntPtr statement, int column);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_finalize(IntPtr statement);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr connection);
}
