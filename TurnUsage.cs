using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal sealed class TurnUsage
{
    internal long? Input;
    internal long? Cached;
    internal long? Output;
    internal long? ContextUsed;
    internal long? ContextLimit;
    internal double? Throughput;
    internal DataSourceStatus SourceStatus;

    internal TurnUsage Snapshot() { return (TurnUsage)MemberwiseClone(); }
}

internal sealed class TurnUsageReader
{
    private const int HeaderBytes = 512;
    private readonly byte[] block = new byte[32768];
    private readonly byte[] record = new byte[65536];
    private readonly JavaScriptSerializer json = new JavaScriptSerializer();
    private static readonly Regex TypeField = new Regex(@"""type""\s*:\s*""([a-zA-Z_]+)""", RegexOptions.CultureInvariant);

    private ChatTurn active;
    private long position;
    private int recordLength;
    private bool oversized;
    private bool finished;
    private bool initialized;
    private TurnUsage usage = new TurnUsage();
    private TokenEvent previous;
    private bool sawCall;
    private bool sawCount;
    private long? previousOutput;
    private DateTimeOffset? previousTime;
    private double timedTokens;
    private double timedSeconds;

    internal TurnUsage Read(ChatTurn turn)
    {
        if (turn == null || string.IsNullOrEmpty(turn.RolloutPath) || string.IsNullOrEmpty(turn.TurnId)
            || !turn.RolloutOffset.HasValue || turn.RolloutOffset < 0)
        {
            active = null;
            return new TurnUsage { SourceStatus = new DataSourceStatus("当前轮次", DataSourceCondition.Waiting, "尚未匹配到会话轮次") };
        }
        if (active == null || active.ThreadId != turn.ThreadId || active.TurnId != turn.TurnId
            || active.RolloutOffset != turn.RolloutOffset || !string.Equals(active.RolloutPath, turn.RolloutPath, StringComparison.OrdinalIgnoreCase))
            Reset(turn);
        try
        {
            using (var stream = new FileStream(NormalizeRolloutPath(turn.RolloutPath), FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            {
                long end = Math.Min(stream.Length, turn.RolloutEndOffset ?? long.MaxValue);
                if (position > end)
                    Reset(turn);
                if (position < end && !finished)
                {
                    if (!initialized)
                    {
                        previous = FindBaseline(stream, position);
                        initialized = true;
                    }
                    stream.Position = position;
                    ReadAppended(stream, end);
                }
            }
            usage.SourceStatus = sawCount
                ? new DataSourceStatus("当前轮次", DataSourceCondition.Ready, "Token 事件已读取")
                : new DataSourceStatus("当前轮次", DataSourceCondition.Waiting, "日志可读，暂未发现 Token 事件");
        }
        catch (FileNotFoundException)
        {
            usage.SourceStatus = new DataSourceStatus("当前轮次", DataSourceCondition.Missing, "找不到当前轮日志文件");
        }
        catch (DirectoryNotFoundException)
        {
            usage.SourceStatus = new DataSourceStatus("当前轮次", DataSourceCondition.Missing, "当前轮日志目录不存在");
        }
        catch (UnauthorizedAccessException)
        {
            usage.SourceStatus = new DataSourceStatus("当前轮次", DataSourceCondition.Unavailable, "没有读取当前轮日志的权限");
        }
        catch (NotSupportedException)
        {
            usage.SourceStatus = new DataSourceStatus("当前轮次", DataSourceCondition.Unavailable, "当前轮日志路径格式不受支持");
        }
        catch (ArgumentException)
        {
            usage.SourceStatus = new DataSourceStatus("当前轮次", DataSourceCondition.Unavailable, "当前轮日志路径无效");
        }
        catch (IOException)
        {
            usage.SourceStatus = new DataSourceStatus("当前轮次", DataSourceCondition.Unavailable, "读取当前轮日志失败");
        }
        return usage.Snapshot();
    }

    private static string NormalizeRolloutPath(string path)
    {
        // Codex stores extended Windows paths; the Framework's legacy path parser rejects their prefix.
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            return @"\\" + path.Substring(8);
        if (path.Length >= 7 && path.StartsWith(@"\\?\", StringComparison.Ordinal)
            && ((path[4] >= 'A' && path[4] <= 'Z') || (path[4] >= 'a' && path[4] <= 'z'))
            && path[5] == ':' && path[6] == '\\')
            return path.Substring(4);
        return path;
    }

    private void Reset(ChatTurn turn)
    {
        active = turn;
        position = turn.RolloutOffset.Value;
        recordLength = 0;
        oversized = finished = initialized = sawCall = sawCount = false;
        previous = null;
        previousTime = null;
        previousOutput = null;
        timedSeconds = timedTokens = 0;
        usage = new TurnUsage {
            SourceStatus = new DataSourceStatus("当前轮次", DataSourceCondition.Waiting, "等待读取当前轮日志")
        };
    }

    private void ReadAppended(FileStream stream, long end)
    {
        while (position < end && !finished)
        {
            int count = stream.Read(block, 0, (int)Math.Min(block.Length, end - position));
            if (count == 0)
                break;
            int offset = 0;
            while (offset < count && !finished)
            {
                int newline = Array.IndexOf(block, (byte)'\n', offset, count - offset);
                int length = (newline < 0 ? count : newline) - offset;
                int keep = Math.Min(record.Length - recordLength, length);
                Buffer.BlockCopy(block, offset, record, recordLength, keep);
                recordLength += keep;
                oversized |= keep != length;
                position += length;
                if (newline < 0)
                    break;
                position++;
                offset = newline + 1;
                VisitLine();
                recordLength = 0;
                oversized = false;
            }
        }
    }

    private void VisitLine()
    {
        string kind = Kind(record, recordLength);
        if (kind == "task_complete" || kind == "turn_complete" || kind == "turn_aborted" || kind == "session_meta")
        {
            finished = true;
            return;
        }
        if (oversized || (kind != "task_started" && kind != "turn_started" && kind != "token_count"))
            return;
        Dictionary<string, object> row = Parse(recordLength);
        var payload = Child(row, "payload");
        if (payload == null || Value(row, "type") as string != "event_msg" || Value(payload, "type") as string != kind)
            return;
        string turnId = Value(payload, "turn_id") as string;
        if (kind != "token_count")
        {
            finished = !string.Equals(turnId, active.TurnId, StringComparison.Ordinal);
            if (!finished)
                SetWindow(Number(payload, "model_context_window"));
            return;
        }
        if (turnId == null || turnId == active.TurnId)
            Observe(TokenEvent.From(row));
    }

    private TokenEvent FindBaseline(FileStream stream, long start)
    {
        long lineEnd = start;
        long blockEnd = start;
        while (blockEnd > 0)
        {
            long begin = Math.Max(0, blockEnd - block.Length);
            int length = (int)(blockEnd - begin);
            ReadAt(stream, begin, block, length);
            for (int index = length - 1; index >= 0; index--)
            {
                if (block[index] != '\n')
                    continue;
                long lineStart = begin + index + 1;
                TokenEvent sample;
                if (lineStart < lineEnd && ProbeBaseline(stream, lineStart, lineEnd, out sample))
                    return sample;
                lineEnd = lineStart;
            }
            blockEnd = begin;
        }
        TokenEvent first;
        return lineEnd > 0 && ProbeBaseline(stream, 0, lineEnd, out first) ? first : null;
    }

    private bool ProbeBaseline(FileStream stream, long start, long end, out TokenEvent sample)
    {
        sample = null;
        int prefix = (int)Math.Min(HeaderBytes, end - start);
        ReadAt(stream, start, record, prefix);
        string kind = Kind(record, prefix);
        if (kind == "session_meta")
            return true;
        if (kind != "token_count" || end - start > record.Length)
            return false;
        int length = (int)(end - start);
        ReadAt(stream, start, record, length);
        sample = TokenEvent.From(Parse(length));
        return sample != null;
    }

    private static void ReadAt(FileStream stream, long offset, byte[] destination, int count)
    {
        stream.Position = offset;
        int read = 0;
        while (read < count)
        {
            int amount = stream.Read(destination, read, count - read);
            if (amount == 0)
                throw new EndOfStreamException();
            read += amount;
        }
    }

    private static string Kind(byte[] bytes, int length)
    {
        string header = Encoding.UTF8.GetString(bytes, 0, Math.Min(HeaderBytes, length));
        Match top = TypeField.Match(header);
        if (!top.Success)
            return null;
        string type = top.Groups[1].Value;
        return type == "event_msg" ? top.NextMatch().Groups[1].Value : type == "session_meta" ? type : null;
    }

    private Dictionary<string, object> Parse(int length)
    {
        try { return json.DeserializeObject(Encoding.UTF8.GetString(record, 0, length)) as Dictionary<string, object>; }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private void Observe(TokenEvent current)
    {
        if (current == null)
            return;
        SetWindow(current.Window);
        Counters prior = previous == null ? null : previous.Session;
        Counters total = current.Session;
        Counters call = current.Last;
        bool replay = total != null ? total.Same(prior) : previous != null && previous.Session == null && call.Same(previous.Last);
        bool reset = total != null && total.Decreased(prior);
        if (!replay || !sawCount)
            Measure(current, !reset);
        sawCount = true;
        previous = current;
        if (replay || reset)
            return;
        long? input = call == null ? null : call.Input;
        long? cached = call == null ? null : call.Cached;
        long? output = call == null ? null : call.Output;
        if (total != null && prior != null)
        {
            input = input ?? total.Input - prior.Input;
            cached = cached ?? total.Cached - prior.Cached;
            output = output ?? total.Output - prior.Output;
        }
        if (!(input > 0 || cached > 0 || output > 0 || (call != null && call.Total > 0)))
            return;
        if (input.HasValue && cached.HasValue)
            cached = Math.Min(input.Value, cached.Value);
        usage.Input = Add(usage.Input, input);
        usage.Cached = Add(usage.Cached, cached);
        usage.Output = Add(usage.Output, output);
        usage.ContextUsed = call == null ? null : call.Total;
        sawCall = true;
    }

    private long? Add(long? previousSum, long? amount)
    {
        if (!sawCall)
            return amount;
        return previousSum > long.MaxValue - amount ? null : previousSum + amount;
    }

    private void SetWindow(long? limit)
    {
        if (limit > 0)
            usage.ContextLimit = limit;
    }

    private void Measure(TokenEvent current, bool sameSeries)
    {
        long? output = current.Session == null ? null : current.Session.Output;
        if (sameSeries && output > previousOutput && previousTime.HasValue && current.Time.HasValue)
        {
            double interval = (current.Time.Value - previousTime.Value).TotalSeconds;
            if (interval >= 0.5 && interval <= 120)
            {
                timedTokens += (output - previousOutput).Value;
                timedSeconds += interval;
                usage.Throughput = timedTokens / timedSeconds;
            }
        }
        previousTime = current.Time;
        previousOutput = output;
    }

    private sealed class TokenEvent
    {
        internal Counters Session;
        internal Counters Last;
        internal long? Window;
        internal DateTimeOffset? Time;

        internal static TokenEvent From(Dictionary<string, object> row)
        {
            var payload = Child(row, "payload");
            if (Value(row, "type") as string != "event_msg" || Value(payload, "type") as string != "token_count")
                return null;
            var info = Child(payload, "info");
            var session = Counters.From(Child(info, "total_token_usage"));
            var last = Counters.From(Child(info, "last_token_usage"));
            if (session == null && last == null)
                return null;
            DateTimeOffset time;
            bool timed = DateTimeOffset.TryParse(Value(row, "timestamp") as string, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out time);
            return new TokenEvent { Session = session, Last = last, Window = Number(info, "model_context_window"), Time = timed ? (DateTimeOffset?)time : null };
        }
    }

    private sealed class Counters
    {
        internal long? Input, Cached, Output, Total;

        internal static Counters From(Dictionary<string, object> data)
        {
            if (data == null)
                return null;
            var counters = new Counters { Input = Number(data, "input_tokens"), Cached = Number(data, "cached_input_tokens"),
                Output = Number(data, "output_tokens"), Total = Number(data, "total_tokens") };
            return counters.Input.HasValue || counters.Cached.HasValue || counters.Output.HasValue || counters.Total.HasValue ? counters : null;
        }

        internal bool Same(Counters other)
        {
            return other != null && Input == other.Input && Cached == other.Cached && Output == other.Output && Total == other.Total;
        }

        internal bool Decreased(Counters other)
        {
            return other != null && (Input < other.Input || Cached < other.Cached || Output < other.Output || Total < other.Total);
        }
    }

    private static object Value(Dictionary<string, object> data, string key)
    {
        object value;
        return data != null && data.TryGetValue(key, out value) ? value : null;
    }

    private static Dictionary<string, object> Child(Dictionary<string, object> data, string key)
    {
        return Value(data, key) as Dictionary<string, object>;
    }

    private static long? Number(Dictionary<string, object> data, string key)
    {
        object raw = Value(data, key);
        long number;
        return raw != null && long.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), NumberStyles.None,
            CultureInfo.InvariantCulture, out number) ? (long?)number : null;
    }
}
