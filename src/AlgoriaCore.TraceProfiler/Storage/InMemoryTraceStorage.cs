using System.Collections.Concurrent;
using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Query;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Storage;

public sealed class InMemoryTraceStorage : ITraceStorage, IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, TraceBucket> _traces = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<string> _order = new();
    private readonly TraceProfilerOptions _options;
    private readonly object _evictLock = new();
    private readonly PeriodicTimer _timer;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _cleanupLoop;
    private int _disposed;

    public InMemoryTraceStorage(IOptions<TraceProfilerOptions> options)
    {
        _options = options.Value;
        var interval = _options.Storage.CleanupInterval <= TimeSpan.Zero
            ? TimeSpan.FromSeconds(30)
            : _options.Storage.CleanupInterval;
        _timer = new PeriodicTimer(interval);
        _cleanupLoop = Task.Run(() => CleanupLoopAsync(_cts.Token));
    }

    public Task AppendSpanAsync(SpanRecord span, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var bucket = GetOrAdd(span.TraceId.Value);
        lock (bucket.Sync)
        {
            if (bucket.Spans.Count >= _options.Capture.MaxSpansPerTrace)
            {
                return Task.CompletedTask;
            }

            bucket.Spans.Add(span);
            ApplySpanToTrace(bucket, span);
        }

        EvictIfNeeded();
        return Task.CompletedTask;
    }

    public Task UpsertTraceAsync(TraceRecord trace, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var bucket = GetOrAdd(trace.TraceId.Value);
        lock (bucket.Sync)
        {
            bucket.Trace = trace;
        }

        EvictIfNeeded();
        return Task.CompletedTask;
    }

    public Task<TraceRecord?> GetTraceAsync(TraceId traceId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_traces.TryGetValue(traceId.Value, out var bucket))
        {
            return Task.FromResult<TraceRecord?>(null);
        }

        lock (bucket.Sync)
        {
            return Task.FromResult(bucket.Trace);
        }
    }

    public Task<IReadOnlyList<SpanRecord>> GetSpansAsync(TraceId traceId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_traces.TryGetValue(traceId.Value, out var bucket))
        {
            return Task.FromResult<IReadOnlyList<SpanRecord>>([]);
        }

        lock (bucket.Sync)
        {
            return Task.FromResult<IReadOnlyList<SpanRecord>>(bucket.Spans.ToList());
        }
    }

    public Task<PagedResult<TraceSummary>> QueryAsync(TraceQuery query, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.IsNullOrWhiteSpace(query.TraceId) &&
            TraceId.TryParse(query.TraceId, out var exact) &&
            _traces.TryGetValue(exact.Value, out var exactBucket))
        {
            TraceRecord? exactTrace;
            List<SpanRecord> exactSpans;
            lock (exactBucket.Sync)
            {
                exactTrace = exactBucket.Trace;
                exactSpans = exactBucket.Spans.ToList();
            }

            if (exactTrace is not null && Matches(exactTrace, exactSpans, query))
            {
                return Task.FromResult(new PagedResult<TraceSummary>
                {
                    Items = [TraceDisplay.ToSummary(exactTrace)],
                    TotalCount = 1
                });
            }

            return Task.FromResult(new PagedResult<TraceSummary> { Items = [], TotalCount = 0 });
        }

        var matches = new List<TraceSummary>();
        foreach (var bucket in _traces.Values)
        {
            TraceRecord? trace;
            List<SpanRecord>? spans = null;
            lock (bucket.Sync)
            {
                trace = bucket.Trace;
                if (trace is not null && NeedsSpans(query))
                {
                    spans = bucket.Spans.ToList();
                }
            }

            if (trace is null || !Matches(trace, spans, query))
            {
                continue;
            }

            matches.Add(TraceDisplay.ToSummary(trace));
        }

        var ordered = matches.OrderByDescending(item => item.StartTime).ToList();
        var page = ordered.Skip(Math.Max(0, query.Skip)).Take(Math.Clamp(query.Take, 1, 200)).ToList();
        return Task.FromResult(new PagedResult<TraceSummary>
        {
            Items = page,
            TotalCount = ordered.Count
        });
    }

    public Task<DashboardMetrics> GetMetricsAsync(MetricsQuery query, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var to = query.To ?? DateTimeOffset.UtcNow;
        var from = query.From ?? to.AddHours(-1);
        var slowRequest = query.SlowRequestThresholdMs > 0
            ? query.SlowRequestThresholdMs
            : Math.Max(1, _options.Sampling.SlowThresholdMs);
        var slowSql = query.SlowSqlThresholdMs > 0
            ? query.SlowSqlThresholdMs
            : Math.Max(1, _options.EntityFramework.SlowQueryThresholdMs);

        var durations = new List<double>();
        var slowRequests = new List<TraceSummary>();
        var slowQueries = new List<SlowQuerySummary>();
        var dependencies = new Dictionary<string, (int Count, double TotalMs, int Errors)>(StringComparer.OrdinalIgnoreCase);
        var errors = 0;

        foreach (var bucket in _traces.Values)
        {
            TraceRecord? trace;
            List<SpanRecord> spans;
            lock (bucket.Sync)
            {
                trace = bucket.Trace;
                spans = bucket.Spans.ToList();
            }

            if (trace is null || trace.StartTime < from || trace.StartTime > to)
            {
                continue;
            }

            var duration = trace.Duration.TotalMilliseconds;
            durations.Add(duration);
            if (trace.Status == SpanStatus.Error || trace.ErrorCount > 0)
            {
                errors++;
            }

            if (duration >= slowRequest)
            {
                slowRequests.Add(TraceDisplay.ToSummary(trace));
            }

            foreach (var span in spans)
            {
                if (TraceDisplay.IsSqlSpan(span))
                {
                    var sql = TraceDisplay.ToSlowQuery(span, slowSql);
                    if (sql.Slow || span.Duration.TotalMilliseconds >= slowSql)
                    {
                        slowQueries.Add(sql);
                    }
                }

                if (span.Kind != SpanKind.Client)
                {
                    continue;
                }

                var name = TraceDisplay.Tag(span, "db.system")
                           ?? TraceDisplay.Tag(span, "server.address")
                           ?? span.Name;
                var kind = TraceDisplay.IsSqlSpan(span) ? "sql" : "http";
                var key = $"{kind}:{name}";
                dependencies.TryGetValue(key, out var current);
                dependencies[key] = (
                    current.Count + 1,
                    current.TotalMs + span.Duration.TotalMilliseconds,
                    current.Errors + (span.Status == SpanStatus.Error ? 1 : 0));
            }
        }

        durations.Sort();
        var minutes = Math.Max(1d / 60d, (to - from).TotalMinutes);
        return Task.FromResult(new DashboardMetrics
        {
            From = from,
            To = to,
            TraceCount = durations.Count,
            RequestsPerMinute = durations.Count / minutes,
            AverageDurationMs = durations.Count == 0 ? 0 : durations.Average(),
            P50Ms = TraceDisplay.Percentile(durations, 50),
            P95Ms = TraceDisplay.Percentile(durations, 95),
            P99Ms = TraceDisplay.Percentile(durations, 99),
            ErrorRate = durations.Count == 0 ? 0 : (double)errors / durations.Count,
            ErrorCount = errors,
            SlowRequestCount = slowRequests.Count,
            SlowSqlCount = slowQueries.Count,
            SlowRequests = slowRequests.OrderByDescending(item => item.DurationMs).Take(Math.Clamp(query.Top, 1, 50)).ToList(),
            SlowQueries = slowQueries.OrderByDescending(item => item.DurationMs).Take(Math.Clamp(query.Top, 1, 50)).ToList(),
            Dependencies = dependencies
                .Select(pair =>
                {
                    var separator = pair.Key.IndexOf(':');
                    return new DependencyMetric
                    {
                        Name = separator < 0 ? pair.Key : pair.Key[(separator + 1)..],
                        Kind = separator < 0 ? "other" : pair.Key[..separator],
                        Count = pair.Value.Count,
                        AverageDurationMs = pair.Value.Count == 0 ? 0 : pair.Value.TotalMs / pair.Value.Count,
                        ErrorCount = pair.Value.Errors
                    };
                })
                .OrderByDescending(item => item.Count)
                .Take(20)
                .ToList()
        });
    }

    public Task<PagedResult<SlowQuerySummary>> QuerySlowQueriesAsync(
        SlowQueryQuery query,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var threshold = query.MinDurationMs ?? _options.EntityFramework.SlowQueryThresholdMs;
        var items = new List<SlowQuerySummary>();
        foreach (var bucket in _traces.Values)
        {
            List<SpanRecord> spans;
            lock (bucket.Sync)
            {
                spans = bucket.Spans.ToList();
            }

            foreach (var span in spans)
            {
                if (!TraceDisplay.IsSqlSpan(span))
                {
                    continue;
                }

                if (query.From is not null && span.StartTime < query.From)
                {
                    continue;
                }

                if (query.To is not null && span.StartTime > query.To)
                {
                    continue;
                }

                if (span.Duration.TotalMilliseconds < threshold)
                {
                    continue;
                }

                items.Add(TraceDisplay.ToSlowQuery(span, (int)Math.Ceiling(threshold)));
            }
        }

        var ordered = items.OrderByDescending(item => item.DurationMs).ToList();
        var page = ordered.Skip(Math.Max(0, query.Skip)).Take(Math.Clamp(query.Take, 1, 200)).ToList();
        return Task.FromResult(new PagedResult<SlowQuerySummary>
        {
            Items = page,
            TotalCount = ordered.Count
        });
    }

    public int Cleanup()
    {
        lock (_evictLock)
        {
            var removed = 0;
            var max = Math.Max(1, _options.Storage.MaxTraces);
            var cutoff = DateTimeOffset.UtcNow - _options.Storage.Retention;

            while (_traces.Count > max && _order.TryDequeue(out var oldest))
            {
                if (_traces.TryRemove(oldest, out _))
                {
                    removed++;
                }
            }

            foreach (var pair in _traces.ToArray())
            {
                DateTimeOffset? start;
                lock (pair.Value.Sync)
                {
                    start = pair.Value.Trace?.StartTime ?? pair.Value.Spans.FirstOrDefault()?.StartTime;
                }

                if (start is not null && start < cutoff && _traces.TryRemove(pair.Key, out _))
                {
                    removed++;
                }
            }

            CompactOrder();
            return removed;
        }
    }

    internal int OrderQueueCount => _order.Count;

    public ProfilerStoreStats GetStats()
    {
        var traces = 0;
        var spans = 0;
        foreach (var bucket in _traces.Values)
        {
            lock (bucket.Sync)
            {
                if (bucket.Trace is not null)
                {
                    traces++;
                }

                spans += bucket.Spans.Count;
            }
        }

        return new ProfilerStoreStats { TraceCount = traces, SpanCount = spans };
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _timer.Dispose();
        try
        {
            await _cts.CancelAsync().ConfigureAwait(false);
            await _cleanupLoop.ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
        catch (OperationCanceledException)
        {
        }

        _cts.Dispose();
    }

    private TraceBucket GetOrAdd(string traceId)
    {
        return _traces.GetOrAdd(traceId, key =>
        {
            _order.Enqueue(key);
            return new TraceBucket();
        });
    }

    private void CompactOrder()
    {
        var kept = new List<string>(_traces.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (_order.TryDequeue(out var key))
        {
            if (_traces.ContainsKey(key) && seen.Add(key))
            {
                kept.Add(key);
            }
        }

        foreach (var key in kept)
        {
            _order.Enqueue(key);
        }
    }

    private void EvictIfNeeded()
    {
        if (_traces.Count > Math.Max(1, _options.Storage.MaxTraces))
        {
            Cleanup();
        }
    }

    private async Task CleanupLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (await _timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                Cleanup();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static bool NeedsSpans(TraceQuery query) =>
        !string.IsNullOrWhiteSpace(query.ExceptionContains);

    private static bool Matches(TraceRecord trace, IReadOnlyList<SpanRecord>? spans, TraceQuery query)
    {
        if (!string.IsNullOrWhiteSpace(query.TraceId) &&
            !trace.TraceId.Value.Contains(query.TraceId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(query.ServiceName) &&
            !string.Equals(trace.ServiceName, query.ServiceName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        TraceDisplay.ParseRoute(trace.RootName, out var method, out var route);
        if (!string.IsNullOrWhiteSpace(query.RootNameContains) &&
            !trace.RootName.Contains(query.RootNameContains, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(query.Route) &&
            route?.Contains(query.Route, StringComparison.OrdinalIgnoreCase) != true &&
            !trace.RootName.Contains(query.Route, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(query.HttpMethod) &&
            !string.Equals(method, query.HttpMethod, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (query.Status is not null && trace.Status != query.Status)
        {
            return false;
        }

        if (query.MinDurationMs is not null && trace.Duration.TotalMilliseconds < query.MinDurationMs)
        {
            return false;
        }

        if (query.MaxDurationMs is not null && trace.Duration.TotalMilliseconds > query.MaxDurationMs)
        {
            return false;
        }

        if (query.From is not null && trace.StartTime < query.From)
        {
            return false;
        }

        if (query.To is not null && trace.StartTime > query.To)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(query.ExceptionContains))
        {
            var text = query.ExceptionContains;
            if (spans is null || !spans.Any(span =>
                    span.Exception?.Type.Contains(text, StringComparison.OrdinalIgnoreCase) == true ||
                    span.Exception?.Message.Contains(text, StringComparison.OrdinalIgnoreCase) == true))
            {
                return false;
            }
        }

        return true;
    }

    private void ApplySpanToTrace(TraceBucket bucket, SpanRecord span)
    {
        var isError = span.Status == SpanStatus.Error || span.Exception is not null;
        var service = ServiceName(span);
        if (bucket.Trace is null)
        {
            bucket.HasExplicitRoot = span.ParentSpanId is null;
            bucket.HasServerRoot = span.Kind == SpanKind.Server;
            bucket.Trace = new TraceRecord
            {
                TraceId = span.TraceId,
                RootSpanId = span.SpanId,
                ServiceName = service ?? _options.ServiceName,
                RootName = span.Name,
                StartTime = span.StartTime,
                EndTime = span.EndTime,
                Duration = span.EndTime >= span.StartTime ? span.EndTime - span.StartTime : TimeSpan.Zero,
                Status = isError ? SpanStatus.Error : span.Status,
                SpanCount = 1,
                ErrorCount = isError ? 1 : 0
            };
            return;
        }

        var current = bucket.Trace;
        var replaceRoot = span.ParentSpanId is null && !bucket.HasExplicitRoot
                          || !bucket.HasExplicitRoot && span.Kind == SpanKind.Server && !bucket.HasServerRoot;
        if (span.ParentSpanId is null)
        {
            bucket.HasExplicitRoot = true;
        }

        if (span.Kind == SpanKind.Server)
        {
            bucket.HasServerRoot = true;
        }

        var start = span.StartTime < current.StartTime ? span.StartTime : current.StartTime;
        var end = span.EndTime > current.EndTime ? span.EndTime : current.EndTime;
        var errors = current.ErrorCount + (isError ? 1 : 0);
        bucket.Trace = new TraceRecord
        {
            TraceId = current.TraceId,
            RootSpanId = replaceRoot ? span.SpanId : current.RootSpanId,
            ServiceName = replaceRoot ? service ?? current.ServiceName : current.ServiceName,
            RootName = replaceRoot ? span.Name : current.RootName,
            StartTime = start,
            EndTime = end,
            Duration = end >= start ? end - start : TimeSpan.Zero,
            Status = errors > 0 ? SpanStatus.Error : replaceRoot ? span.Status : current.Status,
            SpanCount = current.SpanCount + 1,
            ErrorCount = errors
        };
    }

    private static string? ServiceName(SpanRecord span)
    {
        for (var i = 0; i < span.Tags.Count; i++)
        {
            var tag = span.Tags[i];
            if (tag.Key == "service.name")
            {
                return tag.Value?.ToString();
            }
        }

        return null;
    }

    private sealed class TraceBucket
    {
        public object Sync { get; } = new();
        public TraceRecord? Trace { get; set; }
        public List<SpanRecord> Spans { get; } = [];
        public bool HasExplicitRoot { get; set; }
        public bool HasServerRoot { get; set; }
    }
}
