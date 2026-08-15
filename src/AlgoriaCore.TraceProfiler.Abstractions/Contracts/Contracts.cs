namespace AlgoriaCore.TraceProfiler.Abstractions;

public interface ITraceProfiler
{
    TraceContext? Current { get; }

    ISpanScope StartSpan(
        string name,
        SpanKind kind = SpanKind.Internal,
        IEnumerable<TraceTag>? tags = null,
        ActivityContext parentContext = default);

    ISpanScope StartServerSpan(string name, IEnumerable<TraceTag>? tags = null, ActivityContext parentContext = default);

    ISpanScope StartInternalSpan(string name, IEnumerable<TraceTag>? tags = null, ActivityContext parentContext = default);

    ISpanScope StartClientSpan(string name, IEnumerable<TraceTag>? tags = null, ActivityContext parentContext = default);

    ValueTask<ISpanScope> StartSpanAsync(
        string name,
        SpanKind kind = SpanKind.Internal,
        IEnumerable<TraceTag>? tags = null,
        ActivityContext parentContext = default,
        CancellationToken cancellationToken = default);

    ValueTask<ISpanScope> StartServerSpanAsync(
        string name,
        IEnumerable<TraceTag>? tags = null,
        ActivityContext parentContext = default,
        CancellationToken cancellationToken = default);

    ValueTask<ISpanScope> StartInternalSpanAsync(
        string name,
        IEnumerable<TraceTag>? tags = null,
        ActivityContext parentContext = default,
        CancellationToken cancellationToken = default);

    ValueTask<ISpanScope> StartClientSpanAsync(
        string name,
        IEnumerable<TraceTag>? tags = null,
        ActivityContext parentContext = default,
        CancellationToken cancellationToken = default);
}

public interface ISpanScope : IAsyncDisposable, IDisposable
{
    TraceId TraceId { get; }
    SpanId SpanId { get; }
    bool IsSampled { get; }
    void SetTag(string key, object? value);
    void AddEvent(string name, IEnumerable<TraceTag>? tags = null);
    void RecordException(Exception exception, bool escaped = true);
    void SetStatus(SpanStatus status, string? message = null);
}

public interface ITraceSampler
{
    SamplingDecision ShouldSample(in SamplingParameters parameters);
}

public interface ITraceEnricher
{
    void Enrich(SpanRecord span, Activity? activity = null);
}

public interface ITraceCollector
{
    ValueTask CollectAsync(SpanRecord span, CancellationToken cancellationToken = default);
    Task FlushAsync(CancellationToken cancellationToken = default);
    long DroppedSpans { get; }
}

public interface ITraceStorage
{
    Task AppendSpanAsync(SpanRecord span, CancellationToken cancellationToken = default);
    Task UpsertTraceAsync(TraceRecord trace, CancellationToken cancellationToken = default);
    Task<TraceRecord?> GetTraceAsync(TraceId traceId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SpanRecord>> GetSpansAsync(TraceId traceId, CancellationToken cancellationToken = default);
    Task<PagedResult<TraceSummary>> QueryAsync(TraceQuery query, CancellationToken cancellationToken = default);
    Task<DashboardMetrics> GetMetricsAsync(MetricsQuery query, CancellationToken cancellationToken = default);
    Task<PagedResult<SlowQuerySummary>> QuerySlowQueriesAsync(SlowQueryQuery query, CancellationToken cancellationToken = default);
    int Cleanup();
    ProfilerStoreStats GetStats();
}

public interface ISpanMapper
{
    SpanRecord Map(Activity activity);
}

public interface IDataRedactor
{
    SpanRecord Redact(SpanRecord span);
    object? RedactTag(string key, object? value);
    string? RedactSql(string? commandText);
}

public interface ITraceQueryService
{
    Task<PagedResult<TraceSummary>> GetRecentAsync(RecentTracesQuery query, CancellationToken cancellationToken);
    Task<PagedResult<TraceSummary>> GetTracesAsync(TraceQuery query, CancellationToken cancellationToken);
    Task<TraceDetail?> GetByIdAsync(TraceId traceId, CancellationToken cancellationToken);
    Task<IReadOnlyList<SpanRecord>> GetSpansAsync(TraceId traceId, CancellationToken cancellationToken);
    Task<DashboardMetrics> GetMetricsAsync(MetricsQuery query, CancellationToken cancellationToken);
    Task<PagedResult<SlowQuerySummary>> GetSlowQueriesAsync(SlowQueryQuery query, CancellationToken cancellationToken);
    Task<ProfilerRuntimeStatus> GetStatusAsync(CancellationToken cancellationToken);
}

public sealed class ProfilerStoreStats
{
    public int TraceCount { get; init; }
    public int SpanCount { get; init; }
}
