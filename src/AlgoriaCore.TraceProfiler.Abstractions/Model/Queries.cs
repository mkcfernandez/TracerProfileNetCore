namespace AlgoriaCore.TraceProfiler.Abstractions;

public sealed class PagedResult<T>
{
    public IReadOnlyList<T> Items { get; init; } = [];
    public int TotalCount { get; init; }
}

public sealed class TraceSummary
{
    public required string TraceId { get; init; }
    public string RootName { get; init; } = "";
    public string? HttpMethod { get; init; }
    public string? Route { get; init; }
    public string ServiceName { get; init; } = "";
    public DateTimeOffset StartTime { get; init; }
    public double DurationMs { get; init; }
    public SpanStatus Status { get; init; }
    public bool HasError { get; init; }
    public int SpanCount { get; init; }
    public int ErrorCount { get; init; }
}

public sealed class TraceDetail
{
    public required TraceRecord Trace { get; init; }
    public IReadOnlyList<SpanRecord> Spans { get; init; } = [];
    public IReadOnlyList<SpanNode> Tree { get; init; } = [];
}

public sealed class SpanNode
{
    public required SpanRecord Span { get; init; }
    public IReadOnlyList<SpanNode> Children { get; init; } = [];
}

public sealed class RecentTracesQuery
{
    public int Take { get; init; } = 50;
    public int Skip { get; init; }
    public string? ServiceName { get; init; }
    public SpanStatus? Status { get; init; }
}

public sealed class TraceQuery
{
    public int Take { get; init; } = 50;
    public int Skip { get; init; }
    public string? ServiceName { get; init; }
    public string? TraceId { get; init; }
    public string? RootNameContains { get; init; }
    public string? Route { get; init; }
    public string? HttpMethod { get; init; }
    public string? ExceptionContains { get; init; }
    public SpanStatus? Status { get; init; }
    public double? MinDurationMs { get; init; }
    public double? MaxDurationMs { get; init; }
    public DateTimeOffset? From { get; init; }
    public DateTimeOffset? To { get; init; }
}

public sealed class MetricsQuery
{
    public DateTimeOffset? From { get; init; }
    public DateTimeOffset? To { get; init; }
    public int SlowRequestThresholdMs { get; init; }
    public int SlowSqlThresholdMs { get; init; }
    public int Top { get; init; } = 10;
}

public sealed class SlowQueryQuery
{
    public int Take { get; init; } = 50;
    public int Skip { get; init; }
    public double? MinDurationMs { get; init; }
    public DateTimeOffset? From { get; init; }
    public DateTimeOffset? To { get; init; }
}

public sealed class DashboardMetrics
{
    public DateTimeOffset From { get; init; }
    public DateTimeOffset To { get; init; }
    public int TraceCount { get; init; }
    public double RequestsPerMinute { get; init; }
    public double AverageDurationMs { get; init; }
    public double P50Ms { get; init; }
    public double P95Ms { get; init; }
    public double P99Ms { get; init; }
    public double ErrorRate { get; init; }
    public int ErrorCount { get; init; }
    public int SlowRequestCount { get; init; }
    public int SlowSqlCount { get; init; }
    public IReadOnlyList<TraceSummary> SlowRequests { get; init; } = [];
    public IReadOnlyList<SlowQuerySummary> SlowQueries { get; init; } = [];
    public IReadOnlyList<DependencyMetric> Dependencies { get; init; } = [];
}

public sealed class DependencyMetric
{
    public required string Name { get; init; }
    public required string Kind { get; init; }
    public int Count { get; init; }
    public double AverageDurationMs { get; init; }
    public int ErrorCount { get; init; }
}

public sealed class SlowQuerySummary
{
    public required string TraceId { get; init; }
    public required string SpanId { get; init; }
    public string Query { get; init; } = "";
    public double DurationMs { get; init; }
    public string? Database { get; init; }
    public string? System { get; init; }
    public bool Slow { get; init; }
    public DateTimeOffset StartTime { get; init; }
    public IReadOnlyList<TraceTag> Parameters { get; init; } = [];
}

public sealed class ProfilerRuntimeStatus
{
    public required ProfilerSession Session { get; init; }
    public long DroppedSpans { get; init; }
    public int StoredTraces { get; init; }
    public int StoredSpans { get; init; }
}
