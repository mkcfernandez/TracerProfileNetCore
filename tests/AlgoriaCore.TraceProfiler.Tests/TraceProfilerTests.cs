using AlgoriaCore.TraceProfiler.Abstractions;

namespace AlgoriaCore.TraceProfiler.Tests;

public sealed class TraceProfilerTests
{
    [Fact]
    public async Task Creates_trace_and_root_span()
    {
        await using var harness = ProfilerHarness.Create();
        using (var scope = harness.Profiler.StartServerSpan("GET /api/orders"))
        {
            Assert.True(scope.IsSampled);
            Assert.NotEqual("00000000000000000000000000000000", scope.TraceId.Value);
            Assert.NotEqual("0000000000000000", scope.SpanId.Value);
        }

        await harness.FlushAsync();
        var stats = harness.Storage.GetStats();
        Assert.Equal(1, stats.TraceCount);
        Assert.Equal(1, stats.SpanCount);

        var recent = await harness.Storage.QueryAsync(new TraceQuery { Take = 10 });
        Assert.Equal("GET /api/orders", recent.Items[0].RootName);
    }

    [Fact]
    public async Task Creates_parent_child_relationship_with_same_trace_id()
    {
        await using var harness = ProfilerHarness.Create();
        SpanId parentId;
        SpanId childId;
        TraceId traceId;

        using (var parent = harness.Profiler.StartServerSpan("GET /api/orders/1"))
        {
            traceId = parent.TraceId;
            parentId = parent.SpanId;
            using var child = harness.Profiler.StartInternalSpan("OrderManager.GetAsync");
            childId = child.SpanId;
            Assert.Equal(traceId, child.TraceId);
            Assert.NotEqual(parentId, childId);
        }

        await harness.FlushAsync();
        var spans = await harness.Storage.GetSpansAsync(traceId);
        var childSpan = spans.Single(span => span.SpanId == childId);
        var parentSpan = spans.Single(span => span.SpanId == parentId);

        Assert.Null(parentSpan.ParentSpanId);
        Assert.Equal(parentId, childSpan.ParentSpanId);
        Assert.Equal(traceId, childSpan.TraceId);
        Assert.Equal(SpanKind.Server, parentSpan.Kind);
        Assert.Equal(SpanKind.Internal, childSpan.Kind);
    }

    [Fact]
    public async Task Client_span_is_child_of_internal_span()
    {
        await using var harness = ProfilerHarness.Create();
        using (harness.Profiler.StartServerSpan("GET /api/orders/1"))
        using (var manager = harness.Profiler.StartInternalSpan("OrderManager.GetAsync"))
        using (var client = harness.Profiler.StartClientSpan("HTTP POST /payments"))
        {
            Assert.Equal(manager.TraceId, client.TraceId);
        }

        await harness.FlushAsync();
        var recent = await harness.Storage.QueryAsync(new TraceQuery());
        var spans = await harness.Storage.GetSpansAsync(new TraceId(recent.Items[0].TraceId));
        var clientSpan = spans.Single(span => span.Kind == SpanKind.Client);
        var managerSpan = spans.Single(span => span.Name == "OrderManager.GetAsync");
        Assert.Equal(managerSpan.SpanId, clientSpan.ParentSpanId);
    }

    [Fact]
    public async Task Measures_duration()
    {
        await using var harness = ProfilerHarness.Create();
        using (harness.Profiler.StartInternalSpan("slow-work"))
        {
            await Task.Delay(25);
        }

        await harness.FlushAsync();
        var recent = await harness.Storage.QueryAsync(new TraceQuery());
        var spans = await harness.Storage.GetSpansAsync(new TraceId(recent.Items[0].TraceId));
        Assert.True(spans[0].Duration.TotalMilliseconds >= 20);
        Assert.True(spans[0].EndTime >= spans[0].StartTime);
    }

    [Fact]
    public async Task Records_error_status_and_exception()
    {
        await using var harness = ProfilerHarness.Create();
        using (var scope = harness.Profiler.StartServerSpan("GET /api/orders/boom"))
        {
            scope.RecordException(new InvalidOperationException("fallo de negocio"));
        }

        await harness.FlushAsync();
        var recent = await harness.Storage.QueryAsync(new TraceQuery());
        var detail = await harness.Storage.GetTraceAsync(new TraceId(recent.Items[0].TraceId));
        var spans = await harness.Storage.GetSpansAsync(new TraceId(recent.Items[0].TraceId));

        Assert.Equal(SpanStatus.Error, detail!.Status);
        Assert.Equal(1, detail.ErrorCount);
        Assert.Equal("InvalidOperationException", spans[0].Exception?.Type?.Split('.').Last());
        Assert.Contains("fallo de negocio", spans[0].Exception!.Message);
        Assert.Contains(spans[0].Events, item => item.Name == "exception");
    }

    [Fact]
    public async Task Async_start_respects_cancellation()
    {
        await using var harness = ProfilerHarness.Create();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            harness.Profiler.StartServerSpanAsync("cancelled", cancellationToken: cts.Token).AsTask());
    }

    [Fact]
    public async Task Current_exposes_activity_context()
    {
        await using var harness = ProfilerHarness.Create();
        using var scope = harness.Profiler.StartServerSpan("root");
        var current = harness.Profiler.Current;
        Assert.NotNull(current);
        Assert.Equal(scope.TraceId, current!.TraceId);
        Assert.Equal(scope.SpanId, current.SpanId);
        Assert.NotEqual(default, current.ActivityContext);
    }

    [Fact]
    public async Task Does_not_open_child_spans_when_current_activity_is_not_recorded()
    {
        await using var harness = ProfilerHarness.Create();
        using var hold = new Activity("unsampled-parent");
        hold.SetIdFormat(ActivityIdFormat.W3C);
        hold.ActivityTraceFlags = ActivityTraceFlags.None;
        hold.Start();
        Assert.False(hold.Recorded);

        using var child = harness.Profiler.StartInternalSpan("OrderManager.GetAsync");
        Assert.False(child.IsSampled);

        hold.Stop();
        await harness.FlushAsync();
        Assert.Equal(0, harness.Storage.GetStats().SpanCount);
    }

    [Fact]
    public async Task Server_span_reuses_the_same_trace_id_passed_as_parent_context()
    {
        await using var harness = ProfilerHarness.Create();
        var traceId = ActivityTraceId.CreateRandom();
        var parent = new ActivityContext(traceId, default, ActivityTraceFlags.None);
        using (var scope = harness.Profiler.StartServerSpan("GET /orders", parentContext: parent))
        {
            Assert.True(scope.IsSampled);
            Assert.Equal(traceId.ToHexString(), scope.TraceId.Value);
        }

        await harness.FlushAsync();
        var stored = await harness.Storage.GetTraceAsync(new TraceId(traceId.ToHexString()));
        Assert.NotNull(stored);
        Assert.Equal("GET /orders", stored!.RootName);
    }
}
