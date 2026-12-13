using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

internal sealed class UsageRecord
{
    internal readonly Guid ThreadId;
    internal readonly DateTime Time;
    internal readonly string Model;
    internal readonly long Input;
    internal readonly long Cached;
    internal readonly long Output;
    internal readonly long DurationMs;
    internal readonly long FirstTokenMs;

    internal UsageRecord(Guid threadId, DateTime time, string model, long input, long cached,
        long output, long durationMs, long firstTokenMs)
    {
        ThreadId = threadId;
        Time = time;
        Model = model;
        Input = input;
        Cached = cached;
        Output = output;
        DurationMs = durationMs;
        FirstTokenMs = firstTokenMs;
    }
}

internal static class UsageHistory
{
    internal static List<UsageRecord> Read(string path)
    {
        var records = new List<UsageRecord>();
        var json = new JavaScriptSerializer();
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream, Encoding.UTF8, true))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                Dictionary<string, object> row = UsageLedger.ReadObject(json, line);
                if (row == null)
                    continue;

                Guid threadId;
                if (!UsageLedger.IsChatRequest(row, out threadId) || !HasTokenValues(row))
                    continue;

                DateTimeOffset timestamp;
                if (!DateTimeOffset.TryParse(UsageLedger.Text(row, "t"), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out timestamp))
                    continue;

                // Magpie reports three disjoint input buckets. Only cache reads are hits.
                long nonCached = Nonnegative(UsageLedger.Number(row, "in"));
                long cachedRead = Nonnegative(UsageLedger.Number(row, "cache_read"));
                long cachedWrite = Nonnegative(UsageLedger.Number(row, "cache_write"));
                long input = AddNonnegative(AddNonnegative(nonCached, cachedRead), cachedWrite);
                long output = Nonnegative(UsageLedger.Number(row, "out"));

                records.Add(new UsageRecord(threadId, timestamp.LocalDateTime,
                    UsageLedger.Text(row, "model"), input, cachedRead, output,
                    Nonnegative(UsageLedger.Number(row, "ms")),
                    Nonnegative(UsageLedger.Number(row, "ttft_ms"))));
            }
        }
        return records;
    }

    private static bool HasTokenValues(Dictionary<string, object> row)
    {
        return row.ContainsKey("in") || row.ContainsKey("cache_read")
            || row.ContainsKey("cache_write") || row.ContainsKey("out");
    }

    private static long Nonnegative(long value)
    {
        return Math.Max(0, value);
    }

    internal static long AddNonnegative(long total, long value)
    {
        return total > long.MaxValue - value ? long.MaxValue : total + value;
    }
}

internal sealed class UsageTotals
{
    internal long Input;
    internal long Cached;
    internal long Output;
    internal int Count;
    internal double? Rate;
    internal double? HitRate;
    internal double? MedianTTFT;

    internal static UsageTotals From(IEnumerable<UsageRecord> records)
    {
        var totals = new UsageTotals();
        if (records == null)
            return totals;

        double timedOutput = 0;
        double timedDuration = 0;
        var firstTokens = new List<long>();
        foreach (UsageRecord record in records)
        {
            if (record == null)
                continue;

            totals.Input = UsageHistory.AddNonnegative(totals.Input, record.Input);
            totals.Cached = UsageHistory.AddNonnegative(totals.Cached, record.Cached);
            totals.Output = UsageHistory.AddNonnegative(totals.Output, record.Output);
            if (totals.Count < int.MaxValue)
                totals.Count++;

            if (record.DurationMs > 0)
            {
                timedOutput += record.Output;
                timedDuration += record.DurationMs;
            }
            if (record.FirstTokenMs > 0)
                firstTokens.Add(record.FirstTokenMs);
        }

        if (timedDuration > 0)
            totals.Rate = timedOutput * 1000.0 / timedDuration;
        if (totals.Input > 0)
            totals.HitRate = (double)totals.Cached / totals.Input;
        firstTokens.Sort();
        if (firstTokens.Count > 0)
        {
            int middle = firstTokens.Count / 2;
            totals.MedianTTFT = firstTokens.Count % 2 == 0
                ? ((double)firstTokens[middle - 1] + firstTokens[middle]) / 2.0
                : firstTokens[middle];
        }
        return totals;
    }
}
