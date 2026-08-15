using AlgoriaCore.TraceProfiler.Abstractions;

namespace AlgoriaCore.TraceProfiler.Tests.AspNetCore;

public sealed class AspNetCoreIntegrationTests
{
    [Fact]
    public async Task Successful_request_creates_server_span()
    {
        await using var host = await AspNetCoreTestHost.StartAsync();
        var response = await host.Client.GetAsync("/ok");
        response.EnsureSuccessStatusCode();
        await host.FlushAsync();

        var traces = await host.Storage.QueryAsync(new TraceQuery { Take = 20 });
        Assert.NotEmpty(traces.Items);
        var spans = await host.Storage.GetSpansAsync(new TraceId(traces.Items[0].TraceId));
        var server = spans.First(span => span.Kind == SpanKind.Server || span.Name.Contains("ok", StringComparison.OrdinalIgnoreCase));

        Assert.Equal("GET", Tag(server, "http.request.method"));
        Assert.Equal("/ok", Tag(server, "url.path"));
        Assert.Equal("200", Tag(server, "http.response.status_code"));
        Assert.NotNull(Tag(server, "http.request.protocol"));
        Assert.NotNull(Tag(server, "server.address"));
        Assert.True(server.Duration >= TimeSpan.Zero);
        Assert.Equal(32, server.TraceId.Value.Length);
        Assert.Null(server.Tags.FirstOrDefault(tag => tag.Key.Contains("authorization", StringComparison.OrdinalIgnoreCase)));
        Assert.Null(server.Tags.FirstOrDefault(tag => tag.Key.Contains("cookie", StringComparison.OrdinalIgnoreCase)));
        Assert.Null(server.Tags.FirstOrDefault(tag => tag.Key == "http.request.body"));
        Assert.Null(server.Tags.FirstOrDefault(tag => tag.Key == "client.address"));
    }

    [Fact]
    public async Task Http_500_marks_span_as_error()
    {
        await using var host = await AspNetCoreTestHost.StartAsync();
        var response = await host.Client.GetAsync("/fail");
        Assert.Equal(500, (int)response.StatusCode);
        await host.FlushAsync();

        var traces = await host.Storage.QueryAsync(new TraceQuery { Take = 20 });
        var spans = await host.Storage.GetSpansAsync(new TraceId(traces.Items[0].TraceId));
        Assert.Contains(spans, span => span.Status == SpanStatus.Error);
        Assert.Equal("500", Tag(spans[0], "http.response.status_code") ?? Tag(spans.Last(), "http.response.status_code"));
    }

    [Fact]
    public async Task Exception_is_recorded_on_the_span()
    {
        await using var host = await AspNetCoreTestHost.StartAsync();
        try
        {
            var response = await host.Client.GetAsync("/boom");
            Assert.Equal(500, (int)response.StatusCode);
        }
        catch (InvalidOperationException ex)
        {
            Assert.Contains("boom", ex.Message, StringComparison.OrdinalIgnoreCase);
        }

        await host.FlushAsync();

        var traces = await host.Storage.QueryAsync(new TraceQuery { Take = 20 });
        Assert.NotEmpty(traces.Items);
        var spans = await host.Storage.GetSpansAsync(new TraceId(traces.Items[0].TraceId));
        Assert.Contains(spans, span =>
            span.Exception is not null ||
            span.Events.Any(item => item.Name == "exception") ||
            span.Status == SpanStatus.Error);
        Assert.Contains(spans, span =>
            span.Exception?.Message.Contains("boom", StringComparison.OrdinalIgnoreCase) == true ||
            span.Events.Any(item => item.Tags.Any(tag => tag.Value?.ToString()?.Contains("boom") == true)));
    }

    [Fact]
    public async Task TraceId_is_shared_by_all_spans_of_the_request()
    {
        await using var host = await AspNetCoreTestHost.StartAsync();
        (await host.Client.GetAsync("/ok")).EnsureSuccessStatusCode();
        await host.FlushAsync();

        var traces = await host.Storage.QueryAsync(new TraceQuery { Take = 1 });
        Assert.NotEmpty(traces.Items);
        Assert.Matches("^[0-9a-fA-F]{32}$", traces.Items[0].TraceId);
        var spans = await host.Storage.GetSpansAsync(new TraceId(traces.Items[0].TraceId));
        Assert.NotEmpty(spans);
        Assert.All(spans, span => Assert.Equal(traces.Items[0].TraceId, span.TraceId.Value));
        Assert.All(spans, span => Assert.Matches("^[0-9a-fA-F]{16}$", span.SpanId.Value));
    }

    [Fact]
    public async Task Concurrent_requests_create_independent_traces()
    {
        await using var host = await AspNetCoreTestHost.StartAsync();
        await Parallel.ForEachAsync(Enumerable.Range(0, 16), async (_, ct) =>
        {
            var response = await host.Client.GetAsync("/ok", ct);
            response.EnsureSuccessStatusCode();
        });
        await host.FlushAsync();

        var traces = await host.Storage.QueryAsync(new TraceQuery { Take = 100 });
        Assert.True(traces.TotalCount >= 16, $"Se esperaban al menos 16 traces, hubo {traces.TotalCount}");
        Assert.Equal(traces.Items.Count, traces.Items.Select(item => item.TraceId).Distinct().Count());
    }

    [Fact]
    public async Task Sampling_never_does_not_store_successful_requests()
    {
        await using var host = await AspNetCoreTestHost.StartAsync(options =>
        {
            options.Sampling.Strategy = SamplingStrategy.Never;
            options.Sampling.AlwaysRecordErrors = false;
        });
        (await host.Client.GetAsync("/ok")).EnsureSuccessStatusCode();
        await host.FlushAsync();

        Assert.Equal(0, host.Storage.GetStats().TraceCount);
    }

    [Fact]
    public async Task Unsampled_request_does_not_create_orphan_internal_traces()
    {
        await using var host = await AspNetCoreTestHost.StartAsync(options =>
        {
            options.Sampling.Strategy = SamplingStrategy.Never;
            options.Sampling.AlwaysRecordErrors = false;
        });
        (await host.Client.GetAsync("/ok")).EnsureSuccessStatusCode();
        await host.FlushAsync();
        Assert.Equal(0, host.Storage.GetStats().TraceCount);
        Assert.Equal(0, host.Storage.GetStats().SpanCount);
    }

    [Fact]
    public async Task Excluded_paths_are_not_traced()
    {
        await using var host = await AspNetCoreTestHost.StartAsync();
        (await host.Client.GetAsync("/health")).EnsureSuccessStatusCode();
        (await host.Client.GetAsync("/ok")).EnsureSuccessStatusCode();
        await host.FlushAsync();

        var traces = await host.Storage.QueryAsync(new TraceQuery { Take = 50 });
        Assert.DoesNotContain(traces.Items, item => item.RootName.Contains("/health", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(traces.Items, item => item.RootName.Contains("/ok", StringComparison.OrdinalIgnoreCase) || item.RootName.Contains("GET /ok"));
    }

    [Fact]
    public async Task Incoming_traceparent_becomes_parent_span_id()
    {
        await using var host = await AspNetCoreTestHost.StartAsync();
        var remoteTrace = ActivityTraceId.CreateRandom().ToHexString();
        var remoteSpan = ActivitySpanId.CreateRandom().ToHexString();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/ok");
        request.Headers.TryAddWithoutValidation("traceparent", $"00-{remoteTrace}-{remoteSpan}-01");

        (await host.Client.SendAsync(request)).EnsureSuccessStatusCode();
        await host.FlushAsync();

        var traces = await host.Storage.QueryAsync(new TraceQuery { Take = 20 });
        var match = traces.Items.FirstOrDefault(item => item.TraceId.Equals(remoteTrace, StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(match);
        var spans = await host.Storage.GetSpansAsync(new TraceId(match!.TraceId));
        Assert.Contains(spans, span =>
            span.ParentSpanId is { } parent &&
            parent.Value.Equals(remoteSpan, StringComparison.OrdinalIgnoreCase));
        Assert.All(spans, span => Assert.Equal(remoteTrace, span.TraceId.Value));
    }

    [Fact]
    public async Task Authorization_header_is_not_captured_even_when_headers_are_enabled()
    {
        await using var host = await AspNetCoreTestHost.StartAsync(options => options.CaptureHeaders = true);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/ok");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer super-secret");
        request.Headers.TryAddWithoutValidation("X-Request-Id", "req-1");
        (await host.Client.SendAsync(request)).EnsureSuccessStatusCode();
        await host.FlushAsync();

        var traces = await host.Storage.QueryAsync(new TraceQuery { Take = 10 });
        var spans = await host.Storage.GetSpansAsync(new TraceId(traces.Items[0].TraceId));
        Assert.DoesNotContain(spans.SelectMany(span => span.Tags), tag =>
            tag.Key.Contains("authorization", StringComparison.OrdinalIgnoreCase) &&
            tag.Value?.ToString()?.Contains("super-secret") == true);
    }

    private static string? Tag(SpanRecord span, string key) =>
        span.Tags.FirstOrDefault(tag => tag.Key == key)?.Value?.ToString();
}
