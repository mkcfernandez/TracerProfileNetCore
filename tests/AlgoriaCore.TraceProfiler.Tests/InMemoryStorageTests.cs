using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Storage;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Tests;

public sealed class InMemoryStorageTests
{
    [Fact]
    public async Task Query_returns_recent_traces_and_get_by_id()
    {
        await using var store = Create(maxTraces: 10);
        var traceId = new TraceId("0123456789abcdef0123456789abcdef");
        await store.AppendSpanAsync(SampleSpan(traceId, "GET /api/orders/1"));
        await store.UpsertTraceAsync(SampleTrace(traceId, "GET /api/orders/1"));

        var recent = await store.QueryAsync(new TraceQuery { Take = 10 });
        var loaded = await store.GetTraceAsync(traceId);

        Assert.Single(recent.Items);
        Assert.Equal(traceId.Value, recent.Items[0].TraceId);
        Assert.Equal("GET /api/orders/1", loaded!.RootName);
    }

    [Fact]
    public async Task Append_maintains_trace_incrementally_without_upsert()
    {
        await using var store = Create(maxTraces: 10);
        var traceId = new TraceId("cccccccccccccccccccccccccccccccc");
        var started = DateTimeOffset.UtcNow.AddMilliseconds(-20);
        await store.AppendSpanAsync(new SpanRecord
        {
            TraceId = traceId,
            SpanId = new SpanId("1111111111111111"),
            ParentSpanId = new SpanId("2222222222222222"),
            Name = "sqlite QUERY",
            Kind = SpanKind.Client,
            StartTime = started.AddMilliseconds(5),
            EndTime = started.AddMilliseconds(12),
            Duration = TimeSpan.FromMilliseconds(7)
        });
        await store.AppendSpanAsync(new SpanRecord
        {
            TraceId = traceId,
            SpanId = new SpanId("2222222222222222"),
            Name = "GET /orders",
            Kind = SpanKind.Server,
            StartTime = started,
            EndTime = started.AddMilliseconds(20),
            Duration = TimeSpan.FromMilliseconds(20),
            Status = SpanStatus.Ok,
            Tags = [new TraceTag { Key = "service.name", Value = "orders-api" }]
        });

        var trace = await store.GetTraceAsync(traceId);
        Assert.NotNull(trace);
        Assert.Equal("GET /orders", trace.RootName);
        Assert.Equal("2222222222222222", trace.RootSpanId!.Value.Value);
        Assert.Equal("orders-api", trace.ServiceName);
        Assert.Equal(2, trace.SpanCount);
        Assert.Equal(20, trace.Duration.TotalMilliseconds);
    }

    [Fact]
    public async Task Append_respects_max_spans_per_trace()
    {
        var options = new TraceProfilerOptions();
        options.Storage.MaxTraces = 4;
        options.Storage.CleanupInterval = TimeSpan.FromMinutes(5);
        options.Capture.MaxSpansPerTrace = 2;
        await using var store = new InMemoryTraceStorage(Options.Create(options));
        var id = new TraceId("dddddddddddddddddddddddddddddddd");
        for (var i = 0; i < 5; i++)
        {
            await store.AppendSpanAsync(new SpanRecord
            {
                TraceId = id,
                SpanId = new SpanId($"{i:x16}"),
                Name = $"span-{i}",
                Kind = SpanKind.Internal,
                StartTime = DateTimeOffset.UtcNow,
                EndTime = DateTimeOffset.UtcNow,
                Duration = TimeSpan.Zero
            });
        }

        Assert.Equal(2, (await store.GetSpansAsync(id)).Count);
        Assert.Equal(2, (await store.GetTraceAsync(id))!.SpanCount);
    }

    [Fact]
    public async Task Evicts_oldest_when_over_max_traces()
    {
        await using var store = Create(maxTraces: 2);
        for (var i = 0; i < 5; i++)
        {
            var id = new TraceId($"{i:x32}");
            await store.AppendSpanAsync(SampleSpan(id, $"op-{i}"));
            await store.UpsertTraceAsync(SampleTrace(id, $"op-{i}"));
        }

        store.Cleanup();
        Assert.True(store.GetStats().TraceCount <= 2);
    }

    [Fact]
    public async Task Cleanup_removes_expired_traces()
    {
        await using var store = Create(maxTraces: 10, retention: TimeSpan.FromMilliseconds(1));
        var id = new TraceId("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");
        await store.AppendSpanAsync(SampleSpan(id, "old", DateTimeOffset.UtcNow.AddMinutes(-5)));
        await store.UpsertTraceAsync(SampleTrace(id, "old", DateTimeOffset.UtcNow.AddMinutes(-5)));

        await Task.Delay(5);
        var removed = store.Cleanup();

        Assert.True(removed >= 1);
        Assert.Null(await store.GetTraceAsync(id));
        Assert.True(store.OrderQueueCount <= store.GetStats().TraceCount + 1);
    }

    [Fact]
    public async Task Retention_cleanup_does_not_grow_the_fifo_queue()
    {
        await using var store = Create(maxTraces: 50, retention: TimeSpan.FromMilliseconds(1));
        for (var i = 0; i < 20; i++)
        {
            var id = new TraceId($"{i + 100:x32}");
            await store.AppendSpanAsync(SampleSpan(id, $"old-{i}", DateTimeOffset.UtcNow.AddMinutes(-5)));
        }

        await Task.Delay(5);
        store.Cleanup();
        Assert.True(store.OrderQueueCount <= 2, $"La cola FIFO quedó en {store.OrderQueueCount}");
    }

    [Fact]
    public async Task Concurrent_writes_do_not_throw()
    {
        await using var store = Create(maxTraces: 200);
        await Parallel.ForEachAsync(Enumerable.Range(0, 80), async (i, ct) =>
        {
            var id = new TraceId($"{i:x32}");
            await store.AppendSpanAsync(SampleSpan(id, $"op-{i}"), ct);
            await store.UpsertTraceAsync(SampleTrace(id, $"op-{i}"), ct);
        });

        Assert.True(store.GetStats().TraceCount > 0);
        Assert.True(store.GetStats().SpanCount > 0);
    }

    private static InMemoryTraceStorage Create(int maxTraces, TimeSpan? retention = null)
    {
        var options = new TraceProfilerOptions();
        options.Storage.MaxTraces = maxTraces;
        options.Storage.Retention = retention ?? TimeSpan.FromHours(1);
        options.Storage.CleanupInterval = TimeSpan.FromMinutes(5);
        return new InMemoryTraceStorage(Options.Create(options));
    }

    private static SpanRecord SampleSpan(TraceId traceId, string name, DateTimeOffset? start = null) => new()
    {
        TraceId = traceId,
        SpanId = new SpanId(traceId.Value[..16]),
        Name = name,
        Kind = SpanKind.Server,
        StartTime = start ?? DateTimeOffset.UtcNow,
        EndTime = start ?? DateTimeOffset.UtcNow,
        Duration = TimeSpan.FromMilliseconds(12)
    };

    private static TraceRecord SampleTrace(TraceId traceId, string name, DateTimeOffset? start = null) => new()
    {
        TraceId = traceId,
        RootSpanId = new SpanId(traceId.Value[..16]),
        ServiceName = "core-tests",
        RootName = name,
        StartTime = start ?? DateTimeOffset.UtcNow,
        EndTime = start ?? DateTimeOffset.UtcNow,
        Duration = TimeSpan.FromMilliseconds(12),
        Status = SpanStatus.Ok,
        SpanCount = 1
    };
}
