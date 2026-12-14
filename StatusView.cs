using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

internal enum DataSourceCondition
{
    Ready,
    Waiting,
    Missing,
    Unavailable
}

internal sealed class DataSourceStatus
{
    internal readonly string Name;
    internal readonly DataSourceCondition Condition;
    internal readonly string Description;

    internal DataSourceStatus(string name, DataSourceCondition condition, string description)
    {
        Name = name;
        Condition = condition;
        Description = description;
    }
}

internal sealed class DataDiagnostics
{
    internal readonly DataSourceStatus UsageLog;
    internal readonly DataSourceStatus ChatDatabase;
    internal readonly DataSourceStatus CurrentTurn;
    internal readonly DateTime UpdatedAt;

    internal DataDiagnostics(DataSourceStatus usageLog, DataSourceStatus chatDatabase,
        DataSourceStatus currentTurn, DateTime updatedAt)
    {
        UsageLog = usageLog;
        ChatDatabase = chatDatabase;
        CurrentTurn = currentTurn;
        UpdatedAt = updatedAt;
    }

    internal bool HasIssues
    {
        get
        {
            return HasIssue(UsageLog) || HasIssue(ChatDatabase) || HasIssue(CurrentTurn);
        }
    }

    internal string Summary
    {
        get
        {
            return (UsageLog == null ? "日志状态未知" : UsageLog.Description)
                + " · " + (ChatDatabase == null ? "会话库状态未知" : ChatDatabase.Description)
                + " · " + (CurrentTurn == null ? "本轮状态未知" : CurrentTurn.Description)
                + " · 更新于 " + UpdatedAt.ToString("HH:mm:ss", CultureInfo.CurrentCulture);
        }
    }

    internal string Details
    {
        get
        {
            return Format(UsageLog) + "\n" + Format(ChatDatabase) + "\n" + Format(CurrentTurn)
                + "\n最近检查：" + UpdatedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture);
        }
    }

    private static bool HasIssue(DataSourceStatus status)
    {
        return status != null && (status.Condition == DataSourceCondition.Missing
            || status.Condition == DataSourceCondition.Unavailable);
    }

    private static string Format(DataSourceStatus status)
    {
        return status == null ? "数据源：状态未知" : status.Name + "：" + status.Description;
    }
}

internal sealed class StatusItem
{
    internal readonly string Caption;
    internal readonly string Title;
    internal readonly string Summary;
    internal readonly KeyValuePair<string, string>[] Details;
    internal readonly double? Fraction;

    internal StatusItem(string caption, string title, string summary, KeyValuePair<string, string>[] details, double? fraction = null)
    {
        Caption = caption;
        Title = title;
        Summary = summary;
        Details = details;
        Fraction = fraction;
    }
}

internal sealed class StatusView
{
    internal readonly Guid ChatId;
    internal readonly StatusItem[] Items;
    internal ComposerLayout Layout = ComposerLayout.Unspecified;
    internal DataDiagnostics Diagnostics;
    private const string Missing = "—";
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    internal StatusView(Guid chatId, params StatusItem[] items)
    {
        ChatId = chatId;
        Items = items;
    }

    internal static StatusView From(Guid chatId, UsageSample speed, TurnUsage usage, long? completedSeconds, int? completedTurns)
    {
        usage = usage ?? new TurnUsage();
        long? total = usage.Input + usage.Output;
        long? cached = usage.Input.HasValue && usage.Cached.HasValue
            ? Math.Min(usage.Input.Value, Math.Max(0, usage.Cached.Value)) : (long?)null;
        string hit = cached.HasValue && usage.Input > 0
            ? (100.0 * cached.Value / usage.Input.Value).ToString("0.0", Invariant) + "%" : Missing;
        double? fraction = usage.ContextUsed.HasValue && usage.ContextLimit > 0
            ? Math.Min(1.0, Math.Max(0, (double)usage.ContextUsed.Value / usage.ContextLimit.Value)) : (double?)null;
        string context = fraction.HasValue ? (100 * fraction.Value).ToString("0", Invariant) + "%" : Missing;
        string duration = Duration(completedSeconds);
        string rate = speed == null ? (usage.Throughput.HasValue ? "约 " + Rate(usage.Throughput) : Missing + " tok/s")
            : (speed.IsEndToEnd ? "均速 " : "") + Rate(speed.TokensPerSecond);

        return new StatusView(chatId,
            new StatusItem(rate, "会话统计", rate, new[] {
                Detail("首 token 延迟", Latency(speed)), Detail("请求均速", speed == null ? Missing : Rate(speed.RequestRate)),
                Detail("本轮输出吞吐", Rate(usage.Throughput)) }),
            new StatusItem(Compact(total) + " tok · 缓存命中 " + hit, "Token 用量", Tokens(total), new[] {
                Detail("缓存命中", hit), Detail("未缓存输入", Tokens(usage.Input - cached)),
                Detail("缓存读取", Tokens(cached)), Detail("输出", Tokens(usage.Output)) }),
            new StatusItem("总耗时 " + duration, "本对话总耗时", duration, new[] {
                Detail("已计时轮次", completedTurns.HasValue ? completedTurns.Value.ToString(Invariant) : Missing) }),
            new StatusItem(context, "上下文占用", Compact(usage.ContextUsed) + " / " + Compact(usage.ContextLimit), new[] {
                Detail("已用 Token", Tokens(usage.ContextUsed)), Detail("模型窗口", Tokens(usage.ContextLimit)) }, fraction));
    }

    private static KeyValuePair<string, string> Detail(string label, string value)
    {
        return new KeyValuePair<string, string>(label, value);
    }

    private static string Rate(double? value)
    {
        if (!value.HasValue)
            return Missing;
        string number = value.Value < 0.5 ? "<1" : Math.Round(value.Value, MidpointRounding.AwayFromZero).ToString(Invariant);
        return number + " tok/s";
    }

    private static string Latency(UsageSample sample)
    {
        if (sample == null || sample.FirstTokenMs <= 0)
            return Missing;
        return sample.FirstTokenMs < 1000 ? sample.FirstTokenMs.ToString(Invariant) + " ms"
            : (sample.FirstTokenMs / 1000.0).ToString("0.##", Invariant) + " 秒";
    }

    private static string Tokens(long? value)
    {
        return value.HasValue ? value.Value.ToString("N0", Invariant) + " tok" : Missing;
    }

    private static string Compact(long? value)
    {
        if (!value.HasValue)
            return Missing;
        long count = value.Value;
        if (count < 1000)
            return count.ToString(Invariant);
        long unit = count >= 1000000000 ? 1000000000 : count >= 1000000 ? 1000000 : 1000;
        double scaled = (double)count / unit;
        return scaled.ToString(scaled < 10 ? "0.#" : "0", Invariant) + (unit == 1000 ? "K" : unit == 1000000 ? "M" : "B");
    }

    private static string Duration(long? value)
    {
        if (!value.HasValue)
            return Missing;
        long seconds = value.Value;
        var result = new StringBuilder();
        if (seconds >= 86400) result.Append(seconds / 86400).Append('天');
        if (seconds / 3600 % 24 > 0) result.Append(seconds / 3600 % 24).Append('时');
        if (seconds / 60 % 60 > 0) result.Append(seconds / 60 % 60).Append('分');
        if (seconds % 60 > 0 || result.Length == 0) result.Append(seconds % 60).Append('秒');
        return result.ToString();
    }
}
