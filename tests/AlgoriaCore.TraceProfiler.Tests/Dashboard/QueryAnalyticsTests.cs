using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Query;
using AlgoriaCore.TraceProfiler.Storage;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Tests.Dashboard;

public sealed class QueryAnalyticsTests
{
    [Fact]
    public async Task Query_filters_do_not_require_loading_every_span()
    {
        await using var store = Create();
        for (var i = 0; i < 30; i++)
        {
            var id = new TraceId($"{i:x32}");
            await store.AppendSpanAsync(Span(id, $"GET /api/orders/{i}", SpanKind.Server, 10 + i));
            await store.UpsertTraceAsync(Trace(id, $"GET /api/orders/{i}", 10 + i, i == 7 ? SpanStatus.Error : SpanStatus.Ok));
        }

        var page = await store.QueryAsync(new TraceQuery { Route = "/api/orders/7", Take = 10 });
        Assert.Equal(1, page.TotalCount);
        Assert.Equal("GET", page.Items[0].HttpMethod);
        Assert.Equal("/api/orders/7", page.Items[0].Route);

        var slow = await store.QueryAsync(new TraceQuery { MinDurationMs = 35, Take = 50 });
        Assert.All(slow.Items, item => Assert.True(item.DurationMs >= 35));
        Assert.True(slow.Items.Count < 30);
    }

    [Fact]
    public async Task Metrics_return_percentiles_without_exposing_all_traces()
    {
        await using var store = Create();
        foreach (var duration in new[] { 10d, 20d, 30d, 40d, 200d })
        {
            var id = new TraceId($"{(int)duration:x32}");
            await store.AppendSpanAsync(Span(id, "GET /ok", SpanKind.Server, duration));
            await store.UpsertTraceAsync(Trace(id, "GET /ok", duration, duration >= 200 ? SpanStatus.Error : SpanStatus.Ok));
        }

        var metrics = await store.GetMetricsAsync(new MetricsQuery
        {
            From = DateTimeOffset.UtcNow.AddHours(-1),
            To = DateTimeOffset.UtcNow.AddMinutes(1),
            SlowRequestThresholdMs = 100,
            Top = 3
        });

        Assert.Equal(5, metrics.TraceCount);
        Assert.Equal(1, metrics.ErrorCount);
        Assert.True(metrics.P95Ms >= metrics.P50Ms);
        Assert.True(metrics.SlowRequestCount >= 1);
        Assert.True(metrics.SlowRequests.Count <= 3);
    }

    [Fact]
    public void Percentile_is_interpolated()
    {
        var values = new[] { 10d, 20d, 30d, 40d, 50d };
        Assert.Equal(30, TraceDisplay.Percentile(values, 50));
        Assert.True(TraceDisplay.Percentile(values, 95) >= 48);
    }

    private static InMemoryTraceStorage Create()
    {
        var options = new TraceProfilerOptions();
        options.Storage.MaxTraces = 200;
        options.Storage.CleanupInterval = TimeSpan.FromHours(1);
        return new InMemoryTraceStorage(Options.Create(options));
    }

    private static SpanRecord Span(TraceId id, string name, SpanKind kind, double ms) => new()
    {
        TraceId = id,
        SpanId = new SpanId(id.Value[..16]),
        Name = name,
        Kind = kind,
        StartTime = DateTimeOffset.UtcNow,
        EndTime = DateTimeOffset.UtcNow,
        Duration = TimeSpan.FromMilliseconds(ms),
        Status = SpanStatus.Ok
    };

    private static TraceRecord Trace(TraceId id, string name, double ms, SpanStatus status) => new()
    {
        TraceId = id,
        RootName = name,
        ServiceName = "tests",
        StartTime = DateTimeOffset.UtcNow,
        EndTime = DateTimeOffset.UtcNow,
        Duration = TimeSpan.FromMilliseconds(ms),
        Status = status,
        SpanCount = 1,
        ErrorCount = status == SpanStatus.Error ? 1 : 0
    };
}
