using System.Diagnostics;
using System.Net;
using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Enrichment;
using AlgoriaCore.TraceProfiler.Http;
using AlgoriaCore.TraceProfiler.Mapping;
using AlgoriaCore.TraceProfiler.Redaction;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Tests.Http;

public sealed class HttpClientInstrumentationTests
{
    [Fact]
    public async Task Raw_http_client_creates_client_span_under_manager()
    {
        await using var harness = ProfilerHarness.Create();
        using var client = CreateClient(harness);
        TraceId traceId;
        SpanId parentId;
        using (var http = harness.Profiler.StartServerSpan("GET /api/orders/1"))
        using (var manager = harness.Profiler.StartInternalSpan("Orders.PaymentService.AuthorizeAsync"))
        {
            traceId = http.TraceId;
            parentId = manager.SpanId;
            (await client.GetAsync("https://payments.example/external/payments")).EnsureSuccessStatusCode();
        }

        await harness.FlushAsync();
        var spans = await harness.Storage.GetSpansAsync(traceId);
        var clientSpan = spans.Single(span => span.Kind == SpanKind.Client);
        Assert.Equal(parentId, clientSpan.ParentSpanId);
        Assert.Equal(traceId, clientSpan.TraceId);
        Assert.Equal("GET", Tag(clientSpan, "http.request.method"));
        Assert.Equal("payments.example", Tag(clientSpan, "server.address"));
        Assert.Equal("200", Tag(clientSpan, "http.response.status_code"));
        Assert.Equal("https://payments.example/external/payments", Tag(clientSpan, "url.full"));
        Assert.True(clientSpan.Duration >= TimeSpan.Zero);
        Assert.Equal(SpanStatus.Ok, clientSpan.Status);
        Assert.Equal(32, clientSpan.TraceId.Value.Length);
        Assert.Equal(16, clientSpan.SpanId.Value.Length);
    }

    [Fact]
    public async Task Factory_client_is_instrumented()
    {
        await using var harness = ProfilerHarness.Create();
        var services = new ServiceCollection();
        services.AddSingleton<ITraceProfiler>(harness.Profiler);
        services.AddSingleton<IOptions<TraceProfilerOptions>>(Options.Create(harness.Options));
        services.AddAlgoriaHttpProfiler();
        services.AddHttpClient("payments")
            .ConfigurePrimaryHttpMessageHandler(() => new StubHttpHandler(HttpStatusCode.Created));
        await using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IHttpClientFactory>();
        var client = factory.CreateClient("payments");

        TraceId traceId;
        using (var parent = harness.Profiler.StartInternalSpan("Orders.PaymentService.AuthorizeAsync"))
        {
            traceId = parent.TraceId;
            using var response = await client.PostAsync("https://payments.example/external/payments", null);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

        await harness.FlushAsync();
        var spans = await harness.Storage.GetSpansAsync(traceId);
        var clientSpan = spans.Single(span => span.Kind == SpanKind.Client);
        Assert.Equal("POST", Tag(clientSpan, "http.request.method"));
        Assert.Equal("201", Tag(clientSpan, "http.response.status_code"));
    }

    [Fact]
    public async Task Http_500_marks_span_as_error()
    {
        await using var harness = ProfilerHarness.Create();
        using var client = CreateClient(harness, new StubHttpHandler(HttpStatusCode.InternalServerError));
        TraceId traceId;
        using (var parent = harness.Profiler.StartInternalSpan("manager"))
        {
            traceId = parent.TraceId;
            _ = await client.GetAsync("https://payments.example/fail");
        }

        await harness.FlushAsync();
        var clientSpan = (await harness.Storage.GetSpansAsync(traceId)).Single(span => span.Kind == SpanKind.Client);
        Assert.Equal(SpanStatus.Error, clientSpan.Status);
        Assert.Equal("500", Tag(clientSpan, "http.response.status_code"));
    }

    [Fact]
    public async Task Exception_is_recorded()
    {
        await using var harness = ProfilerHarness.Create();
        using var client = CreateClient(harness, StubHttpHandler.Throws(new HttpRequestException("boom")));
        TraceId traceId;
        using (var parent = harness.Profiler.StartInternalSpan("manager"))
        {
            traceId = parent.TraceId;
            await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync("https://payments.example/boom"));
        }

        await harness.FlushAsync();
        var clientSpan = (await harness.Storage.GetSpansAsync(traceId)).Single(span => span.Kind == SpanKind.Client);
        Assert.Equal(SpanStatus.Error, clientSpan.Status);
        Assert.Contains("boom", clientSpan.Exception?.Message ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Does_not_capture_authorization_cookies_or_bodies()
    {
        await using var harness = ProfilerHarness.Create(options =>
        {
            options.Http.CaptureHeaders = true;
            options.CaptureHeaders = true;
        });
        using var client = CreateClient(harness);
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://payments.example/pay?access_token=super-secret");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer super-secret");
        request.Headers.TryAddWithoutValidation("Cookie", "session=abc");
        request.Content = new StringContent("""{"password":"hunter2"}""");

        TraceId traceId;
        using (var parent = harness.Profiler.StartInternalSpan("manager"))
        {
            traceId = parent.TraceId;
            _ = await client.SendAsync(request);
        }

        await harness.FlushAsync();
        var tags = (await harness.Storage.GetSpansAsync(traceId))
            .Single(span => span.Kind == SpanKind.Client)
            .Tags;
        Assert.DoesNotContain(tags, tag => tag.Key.Contains("authorization", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(tags, tag => tag.Key.Contains("cookie", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(tags, tag => tag.Key is "http.request.body" or "http.response.body");
        Assert.DoesNotContain(tags, tag => tag.Value?.ToString()?.Contains("hunter2") == true);
        Assert.DoesNotContain(tags, tag => tag.Value?.ToString()?.Contains("super-secret") == true);
        Assert.DoesNotContain(tags, tag => tag.Key == "url.full" && tag.Value?.ToString()?.Contains("access_token") == true);
    }

    [Fact]
    public async Task Disabled_instrumentation_does_not_create_spans()
    {
        await using var harness = ProfilerHarness.Create(options => options.Http.Enabled = false);
        using var client = CreateClient(harness);
        using (harness.Profiler.StartInternalSpan("manager"))
        {
            (await client.GetAsync("https://payments.example/ok")).EnsureSuccessStatusCode();
        }

        await harness.FlushAsync();
        Assert.Empty(await CollectAllClientSpans(harness));
    }

    [Fact]
    public async Task Does_not_create_duplicate_span_when_runtime_activity_exists()
    {
        await using var harness = ProfilerHarness.Create();
        var opts = Options.Create(harness.Options);
        var handler = new AlgoriaHttpClientProfilingHandler(
            harness.Profiler,
            opts,
            new ActivitySpanMapper(opts),
            harness.Collector,
            new DefaultDataRedactor(opts),
            [new ResourceSpanEnricher(opts)])
        {
            InnerHandler = new StubHttpHandler()
        };
        using var client = new HttpClient(handler);
        using var source = new ActivitySource("System.Net.Http");
        using var listener = new ActivityListener
        {
            ShouldListenTo = candidate => candidate.Name == "System.Net.Http",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded
        };
        ActivitySource.AddActivityListener(listener);

        TraceId? traceId = null;
        using (var parent = harness.Profiler.StartInternalSpan("manager"))
        using (var runtime = source.StartActivity("HTTP GET payments.example/ok", ActivityKind.Client))
        {
            Assert.NotNull(runtime);
            traceId = parent.TraceId;
            (await client.GetAsync("https://payments.example/ok")).EnsureSuccessStatusCode();
        }

        await harness.FlushAsync();
        var clients = (await harness.Storage.GetSpansAsync(traceId!.Value))
            .Where(span => span.Kind == SpanKind.Client)
            .ToList();
        Assert.Single(clients);
        Assert.Equal("GET", Tag(clients[0], "http.request.method"));
    }

    private static HttpClient CreateClient(ProfilerHarness harness, HttpMessageHandler? inner = null)
    {
        var handler = new AlgoriaHttpClientProfilingHandler(
            harness.Profiler,
            Options.Create(harness.Options))
        {
            InnerHandler = inner ?? new StubHttpHandler()
        };
        return new HttpClient(handler);
    }

    private static async Task<List<SpanRecord>> CollectAllClientSpans(ProfilerHarness harness)
    {
        var traces = await harness.Storage.QueryAsync(new TraceQuery { Take = 50 });
        var spans = new List<SpanRecord>();
        foreach (var trace in traces.Items)
        {
            spans.AddRange(await harness.Storage.GetSpansAsync(new TraceId(trace.TraceId)));
        }

        return spans.Where(span => span.Kind == SpanKind.Client).ToList();
    }

    private static string? Tag(SpanRecord span, string key) =>
        span.Tags.FirstOrDefault(tag => tag.Key == key)?.Value?.ToString();
}
