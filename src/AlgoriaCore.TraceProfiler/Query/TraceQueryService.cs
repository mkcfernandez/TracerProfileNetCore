using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Processing;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Query;

public sealed class TraceQueryService : ITraceQueryService
{
    private readonly ITraceStorage _storage;
    private readonly ITraceCollector _collector;
    private readonly ProfilerSession _session;
    private readonly TraceProfilerOptions _options;

    public TraceQueryService(
        ITraceStorage storage,
        ITraceCollector collector,
        ProfilerSession session,
        IOptions<TraceProfilerOptions> options)
    {
        _storage = storage;
        _collector = collector;
        _session = session;
        _options = options.Value;
    }

    public Task<PagedResult<TraceSummary>> GetRecentAsync(RecentTracesQuery query, CancellationToken cancellationToken) =>
        GetTracesAsync(new TraceQuery
        {
            Take = query.Take,
            Skip = query.Skip,
            ServiceName = query.ServiceName,
            Status = query.Status
        }, cancellationToken);

    public Task<PagedResult<TraceSummary>> GetTracesAsync(TraceQuery query, CancellationToken cancellationToken) =>
        _storage.QueryAsync(query, cancellationToken);

    public async Task<TraceDetail?> GetByIdAsync(TraceId traceId, CancellationToken cancellationToken)
    {
        var trace = await _storage.GetTraceAsync(traceId, cancellationToken).ConfigureAwait(false);
        if (trace is null)
        {
            return null;
        }

        var spans = await _storage.GetSpansAsync(traceId, cancellationToken).ConfigureAwait(false);
        var ordered = spans
            .OrderBy(span => span.StartTime)
            .ThenBy(span => span.Name, StringComparer.Ordinal)
            .ToList();
        return new TraceDetail
        {
            Trace = trace,
            Spans = ordered,
            Tree = TraceDisplay.BuildTree(ordered)
        };
    }

    public Task<IReadOnlyList<SpanRecord>> GetSpansAsync(TraceId traceId, CancellationToken cancellationToken) =>
        _storage.GetSpansAsync(traceId, cancellationToken);

    public Task<DashboardMetrics> GetMetricsAsync(MetricsQuery query, CancellationToken cancellationToken)
    {
        var normalized = new MetricsQuery
        {
            From = query.From,
            To = query.To,
            SlowRequestThresholdMs = query.SlowRequestThresholdMs > 0
                ? query.SlowRequestThresholdMs
                : _options.Sampling.SlowThresholdMs,
            SlowSqlThresholdMs = query.SlowSqlThresholdMs > 0
                ? query.SlowSqlThresholdMs
                : _options.EntityFramework.SlowQueryThresholdMs,
            Top = query.Top
        };
        return _storage.GetMetricsAsync(normalized, cancellationToken);
    }

    public Task<PagedResult<SlowQuerySummary>> GetSlowQueriesAsync(
        SlowQueryQuery query,
        CancellationToken cancellationToken) =>
        _storage.QuerySlowQueriesAsync(query, cancellationToken);

    public Task<ProfilerRuntimeStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stats = _storage.GetStats();
        return Task.FromResult(new ProfilerRuntimeStatus
        {
            Session = _session,
            DroppedSpans = _collector.DroppedSpans,
            StoredTraces = stats.TraceCount,
            StoredSpans = stats.SpanCount
        });
    }
}
