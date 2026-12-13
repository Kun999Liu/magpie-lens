using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

internal sealed class UsageSample
{
    internal readonly int TokensPerSecond;
    internal readonly bool IsEndToEnd;
    internal readonly long FirstTokenMs;
    internal readonly double RequestRate;

    internal UsageSample(double rate, bool isEndToEnd, long firstTokenMs, double requestRate)
    {
        TokensPerSecond = (int)Math.Round(rate, MidpointRounding.AwayFromZero);
        IsEndToEnd = isEndToEnd;
        FirstTokenMs = firstTokenMs;
        RequestRate = requestRate;
    }
}

internal static class UsageLedger
{
    internal static UsageSample ReadRecent(string path, Guid chat, int maxBytes = 8 * 1024 * 1024)
    {
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            long offset = Math.Max(0, stream.Length - maxBytes);
            bool skipFragment = false;
            if (offset > 0)
            {
                stream.Position = offset - 1;
                skipFragment = stream.ReadByte() != '\n';
            }
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                if (skipFragment)
                    reader.ReadLine();
                return FindLatest(reader, chat);
            }
        }
    }

    internal static UsageSample FindLatest(TextReader reader, Guid chat)
    {
        var json = new JavaScriptSerializer();
        UsageSample latest = null;
        DateTimeOffset latestTime = DateTimeOffset.MinValue;
        string line;
        while ((line = reader.ReadLine()) != null)
        {
            var row = ReadObject(json, line);
            if (row == null || !IsChatRequest(row, chat))
                continue;

            DateTimeOffset time;
            if (!DateTimeOffset.TryParse(Text(row, "t"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out time)
                || time < latestTime)
                continue;

            UsageSample sample = Measure(row);
            if (sample != null)
            {
                latest = sample;
                latestTime = time;
            }
        }
        return latest;
    }

    internal static Dictionary<string, object> ReadObject(JavaScriptSerializer json, string line)
    {
        if (line.Length == 0 || line.Length > json.MaxJsonLength)
            return null;
        try { return json.DeserializeObject(line) as Dictionary<string, object>; }
        catch (ArgumentException) { return null; }
        catch (FormatException) { return null; }
        catch (OverflowException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private static bool IsChatRequest(Dictionary<string, object> row, Guid chat)
    {
        Guid session;
        return IsChatRequest(row, out session) && session == chat;
    }

    internal static bool IsChatRequest(Dictionary<string, object> row, out Guid session)
    {
        session = Guid.Empty;
        if (!string.Equals(Text(row, "agent"), "codex", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!Guid.TryParse(Text(row, "native_session"), out session) || session == Guid.Empty)
            Guid.TryParse(Text(row, "session"), out session);
        long status = Number(row, "status");
        if (session == Guid.Empty || status < 200 || status >= 300)
            return false;
        if (Text(row, "kind") == "thread_title" || Text(row, "operation") == "thread_title" || Flag(row, "rejected"))
            return false;
        string endpoint = Text(row, "ep");
        return endpoint == "/v1/responses" || endpoint.StartsWith("/v1/responses ", StringComparison.Ordinal);
    }

    private static UsageSample Measure(Dictionary<string, object> row)
    {
        long duration = Number(row, "ms");
        long output = Number(row, "out");
        if (duration <= 0 || output <= 0)
            return null;

        long first = Number(row, "ttft_ms");
        long reasoningStart = Number(row, "first_reasoning_ms");
        long textStart = Number(row, "first_text_ms");
        long flow = Number(row, "flow_ms");
        long start = reasoningStart > 0 && reasoningStart < first ? reasoningStart : first;
        long window = duration - start;
        long tail = duration - (textStart > 0 ? textStart : first);
        bool measuredFlow = flow > 0 && tail > 0 && flow * 8.0 >= tail;
        bool hiddenReasoning = Flag(row, "reasoning_hidden") && reasoningStart <= 0;
        double endToEnd = output * 1000.0 / duration;
        if (start > 0 && window >= 100 && measuredFlow && !hiddenReasoning)
        {
            double rate = output * 1000.0 / window;
            if (rate <= 10000)
                return new UsageSample(rate, false, first, endToEnd);
        }
        return endToEnd <= 10000 ? new UsageSample(endToEnd, true, first, endToEnd) : null;
    }

    internal static string Text(Dictionary<string, object> row, string key)
    {
        object value;
        return row.TryGetValue(key, out value) ? value as string ?? string.Empty : string.Empty;
    }

    internal static long Number(Dictionary<string, object> row, string key)
    {
        object value;
        long number;
        return row.TryGetValue(key, out value)
            && long.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out number)
            ? number : 0;
    }

    private static bool Flag(Dictionary<string, object> row, string key)
    {
        object value;
        return row.TryGetValue(key, out value) && value is bool && (bool)value;
    }
}
