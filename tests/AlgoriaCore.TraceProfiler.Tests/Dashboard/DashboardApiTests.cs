using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.AspNetCore;
using AlgoriaCore.TraceProfiler.Tests.AspNetCore;

namespace AlgoriaCore.TraceProfiler.Tests.Dashboard;

public sealed class DashboardApiTests
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters =
        {
            new System.Text.Json.Serialization.JsonStringEnumConverter(),
            new TraceIdJsonConverter(),
            new SpanIdJsonConverter(),
            new NullableSpanIdJsonConverter()
        }
    };

    [Fact]
    public async Task Api_lists_traces_with_pagination_and_search()
    {
        await using var host = await AspNetCoreTestHost.StartAsync();
        (await host.Client.GetAsync("/ok")).EnsureSuccessStatusCode();
        (await host.Client.GetAsync("/orders/7")).EnsureSuccessStatusCode();
        await host.FlushAsync();

        var page = await host.Client.GetFromJsonAsync<PagedResult<TraceSummary>>("/api/traces?take=1&skip=0", Json);
        Assert.NotNull(page);
        Assert.True(page!.TotalCount >= 2);
        Assert.Single(page.Items);

        var second = await host.Client.GetFromJsonAsync<PagedResult<TraceSummary>>("/api/traces?take=1&skip=1", Json);
        Assert.Single(second!.Items);
        Assert.NotEqual(page.Items[0].TraceId, second.Items[0].TraceId);

        var filtered = await host.Client.GetFromJsonAsync<PagedResult<TraceSummary>>("/api/traces?route=/orders", Json);
        Assert.Contains(filtered!.Items, item => (item.Route ?? item.RootName).Contains("/orders", StringComparison.OrdinalIgnoreCase));
        Assert.All(filtered.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.TraceId)));
    }

    [Fact]
    public async Task Api_returns_trace_detail_spans_and_legacy_endpoint()
    {
        await using var host = await AspNetCoreTestHost.StartAsync();
        (await host.Client.GetAsync("/ok")).EnsureSuccessStatusCode();
        await host.FlushAsync();

        var list = await host.Client.GetFromJsonAsync<PagedResult<TraceSummary>>("/api/traces?take=10", Json);
        var id = list!.Items[0].TraceId;

        var detail = await host.Client.GetFromJsonAsync<TraceDetail>($"/api/traces/{id}", Json);
        Assert.NotNull(detail);
        Assert.NotEmpty(detail!.Spans);
        Assert.NotEmpty(detail.Tree);

        var spans = await host.Client.GetFromJsonAsync<List<SpanRecord>>($"/api/traces/{id}/spans", Json);
        Assert.Equal(detail.Spans.Count, spans!.Count);

        var legacy = await host.Client.GetAsync($"/algoria/traces/{id}");
        legacy.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Api_metrics_and_slow_queries_are_paginated()
    {
        await using var host = await AspNetCoreTestHost.StartAsync(options =>
        {
            options.Sampling.SlowThresholdMs = 0;
            options.EntityFramework.SlowQueryThresholdMs = 0;
        });
        (await host.Client.GetAsync("/ok")).EnsureSuccessStatusCode();
        _ = await host.Client.GetAsync("/fail");
        await host.FlushAsync();

        var metrics = await host.Client.GetFromJsonAsync<DashboardMetrics>("/api/metrics?top=5", Json);
        Assert.NotNull(metrics);
        Assert.True(metrics!.TraceCount >= 2);
        Assert.True(metrics.RequestsPerMinute >= 0);
        Assert.True(metrics.P95Ms >= metrics.P50Ms || metrics.TraceCount < 2);

        var slow = await host.Client.GetFromJsonAsync<PagedResult<SlowQuerySummary>>("/api/slow-queries?take=1&skip=0", Json);
        Assert.NotNull(slow);
        Assert.True(slow!.Items.Count <= 1);
    }

    [Fact]
    public async Task Search_by_trace_id_status_and_exception()
    {
        await using var host = await AspNetCoreTestHost.StartAsync();
        (await host.Client.GetAsync("/ok")).EnsureSuccessStatusCode();
        _ = await host.Client.GetAsync("/boom");
        await host.FlushAsync();

        var all = await host.Client.GetFromJsonAsync<PagedResult<TraceSummary>>("/api/traces?take=20", Json);
        var ok = all!.Items.First(item => !item.HasError);
        var byId = await host.Client.GetFromJsonAsync<PagedResult<TraceSummary>>($"/api/traces?traceId={ok.TraceId}", Json);
        Assert.Single(byId!.Items);
        Assert.Equal(ok.TraceId, byId.Items[0].TraceId);

        var errors = await host.Client.GetFromJsonAsync<PagedResult<TraceSummary>>("/api/traces?status=Error", Json);
        Assert.All(errors!.Items, item => Assert.Equal(SpanStatus.Error, item.Status));

        var boom = await host.Client.GetFromJsonAsync<PagedResult<TraceSummary>>("/api/traces?exception=boom", Json);
        Assert.NotEmpty(boom!.Items);
    }

    [Fact]
    public async Task Dashboard_ui_is_served_without_framework_bundle()
    {
        await using var host = await AspNetCoreTestHost.StartAsync();
        var html = await host.Client.GetAsync("/algoria/ui");
        Assert.Equal(HttpStatusCode.OK, html.StatusCode);
        var body = await html.Content.ReadAsStringAsync();
        Assert.Contains("Algoria Trace Profiler", body);
        Assert.DoesNotContain("react", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("angular", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("vue", body, StringComparison.OrdinalIgnoreCase);

        var js = await host.Client.GetAsync("/algoria/ui/app.js");
        js.EnsureSuccessStatusCode();
        var script = await js.Content.ReadAsStringAsync();
        Assert.Contains("/api/traces", script);
        Assert.Contains("/api/metrics", script);
    }
}
