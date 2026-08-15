using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Autofac;
using Autofac;
using Castle.DynamicProxy;

namespace AlgoriaCore.TraceProfiler.Tests.Autofac;

public sealed class AutofacInstrumentationTests
{
    [Fact]
    public async Task Manager_and_repository_form_a_parent_child_hierarchy()
    {
        await using var host = AutofacContainerHost.Create();
        using (host.Harness.Profiler.StartServerSpan("GET /api/orders/7"))
        {
            Assert.Equal(7, await host.Resolve<IOrderManager>().GetAsync(7));
        }

        await host.FlushAsync();
        var traces = await host.Storage.QueryAsync(new TraceQuery { Take = 10 });
        var spans = await host.Storage.GetSpansAsync(new TraceId(traces.Items[0].TraceId));
        var http = spans.Single(span => span.Name.StartsWith("GET", StringComparison.Ordinal));
        var manager = spans.Single(span => span.Name.EndsWith("OrderManager.GetAsync", StringComparison.Ordinal));
        var repository = spans.Single(span => span.Name.EndsWith("OrderRepository.GetAsync", StringComparison.Ordinal));

        Assert.Equal(http.TraceId, manager.TraceId);
        Assert.Equal(http.TraceId, repository.TraceId);
        Assert.Equal(http.SpanId, manager.ParentSpanId);
        Assert.Equal(manager.SpanId, repository.ParentSpanId);
        Assert.Equal("AlgoriaCore.TraceProfiler.Tests.Autofac.OrderManager.GetAsync", manager.Name);
    }

    [Fact]
    public async Task Supports_void_task_valuetask_and_sync_results()
    {
        await using var host = AutofacContainerHost.Create();
        var manager = host.Resolve<IOrderManager>();
        manager.Touch(1);
        Assert.Equal(2, manager.Get(2));
        await manager.PingAsync();
        Assert.Equal(3, await manager.GetAsync(3));
        Assert.Equal(4, await host.Resolve<IOrderRepository>().GetValueAsync(4));
        await host.FlushAsync();

        var traces = await host.Storage.QueryAsync(new TraceQuery { Take = 20 });
        var names = new List<string>();
        foreach (var trace in traces.Items)
        {
            names.AddRange((await host.Storage.GetSpansAsync(new TraceId(trace.TraceId))).Select(span => span.Name));
        }

        Assert.Contains(names, name => name.EndsWith("OrderManager.Touch", StringComparison.Ordinal));
        Assert.Contains(names, name => name.EndsWith("OrderManager.Get", StringComparison.Ordinal));
        Assert.Contains(names, name => name.EndsWith("OrderManager.PingAsync", StringComparison.Ordinal));
        Assert.Contains(names, name => name.EndsWith("OrderManager.GetAsync", StringComparison.Ordinal));
        Assert.Contains(names, name => name.EndsWith("OrderRepository.GetValueAsync", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Exception_is_recorded_on_async_span()
    {
        await using var host = AutofacContainerHost.Create();
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.Resolve<IOrderManager>().FailAsync());
        await host.FlushAsync();

        var traces = await host.Storage.QueryAsync(new TraceQuery { Take = 10 });
        var spans = await host.Storage.GetSpansAsync(new TraceId(traces.Items[0].TraceId));
        Assert.Contains(spans, span =>
            span.Status == SpanStatus.Error &&
            span.Exception?.Message.Contains("boom", StringComparison.OrdinalIgnoreCase) == true);
    }

    [Fact]
    public async Task Does_not_create_duplicate_span_when_equivalent_activity_exists()
    {
        await using var host = AutofacContainerHost.Create();
        var name = "AlgoriaCore.TraceProfiler.Tests.Autofac.OrderManager.Get";
        using (host.Harness.Profiler.StartInternalSpan(name))
        {
            Assert.Equal(8, host.Resolve<IOrderManager>().Get(8));
        }

        await host.FlushAsync();
        var traces = await host.Storage.QueryAsync(new TraceQuery { Take = 10 });
        var spans = await host.Storage.GetSpansAsync(new TraceId(traces.Items[0].TraceId));
        Assert.Equal(1, spans.Count(span => span.Name == name));
        Assert.Contains(spans, span => span.Name.EndsWith("OrderRepository.Get", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Autofac_sampling_never_does_not_store_method_spans()
    {
        await using var host = AutofacContainerHost.Create(options =>
            options.Autofac.Sampling = SamplingStrategy.Never);
        Assert.Equal(1, await host.Resolve<IOrderManager>().GetAsync(1));
        await host.FlushAsync();
        Assert.Equal(0, host.Storage.GetStats().SpanCount);
    }

    [Fact]
    public async Task Excluded_namespace_is_not_proxied()
    {
        await using var host = AutofacContainerHost.Create(options =>
            options.Autofac.ExcludeNamespaces = ["AlgoriaCore.TraceProfiler.Tests.Autofac"]);
        var manager = host.Resolve<IOrderManager>();
        Assert.False(ProxyUtil.IsProxy(manager));
        Assert.Equal(1, await manager.GetAsync(1));
        await host.FlushAsync();
        Assert.Equal(0, host.Storage.GetStats().SpanCount);
    }

    [Fact]
    public async Task EnableAlgoriaProfiling_instruments_types_without_suffix()
    {
        await using var host = AutofacContainerHost.Create(
            configureContainer: builder =>
            {
                builder.RegisterType<OrderWorker>()
                    .As<IOrderWorker>()
                    .EnableAlgoriaProfiling()
                    .InstancePerLifetimeScope();
            });

        Assert.Equal(10, host.Resolve<IOrderWorker>().Run(5));
        await host.FlushAsync();
        var traces = await host.Storage.QueryAsync(new TraceQuery { Take = 10 });
        var spans = await host.Storage.GetSpansAsync(new TraceId(traces.Items[0].TraceId));
        Assert.Contains(spans, span => span.Name.EndsWith("OrderWorker.Run", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Does_not_capture_arguments_or_return_by_default()
    {
        await using var host = AutofacContainerHost.Create();
        Assert.True(await host.Resolve<IPaymentService>().AuthorizeAsync(1, "super-secret"));
        await host.FlushAsync();

        var traces = await host.Storage.QueryAsync(new TraceQuery { Take = 10 });
        var spans = await host.Storage.GetSpansAsync(new TraceId(traces.Items[0].TraceId));
        Assert.DoesNotContain(spans.SelectMany(span => span.Tags), tag =>
            tag.Key.StartsWith("code.function.parameter", StringComparison.Ordinal) ||
            tag.Key == "code.function.return");
    }

    [Fact]
    public async Task Captures_arguments_when_enabled_and_redacts_secrets()
    {
        await using var host = AutofacContainerHost.Create(options =>
        {
            options.Autofac.CaptureArguments = true;
            options.Autofac.CaptureReturnValue = true;
        });
        Assert.True(await host.Resolve<IPaymentService>().AuthorizeAsync(9, "super-secret"));
        await host.FlushAsync();

        var traces = await host.Storage.QueryAsync(new TraceQuery { Take = 10 });
        var tags = (await host.Storage.GetSpansAsync(new TraceId(traces.Items[0].TraceId)))
            .SelectMany(span => span.Tags)
            .ToList();
        Assert.Contains(tags, tag => tag.Key == "code.function.parameter.orderId" && tag.Value?.ToString() == "9");
        Assert.Contains(tags, tag =>
            tag.Key == "code.function.parameter.password" &&
            tag.Value?.ToString() == host.Harness.Options.Redaction.RedactedValue);
        Assert.Contains(tags, tag => tag.Key == "code.function.return");
        Assert.DoesNotContain(tags, tag => tag.Value?.ToString()?.Contains("super-secret") == true);
    }

    [Fact]
    public async Task Minimum_duration_drops_fast_successful_spans()
    {
        await using var host = AutofacContainerHost.Create(options =>
            options.Autofac.MinimumDurationMs = 10_000);
        Assert.Equal(1, host.Resolve<IOrderManager>().Get(1));
        await host.FlushAsync();
        Assert.Equal(0, host.Storage.GetStats().SpanCount);
    }

    [Fact]
    public async Task Concurrent_calls_keep_independent_traces()
    {
        await using var host = AutofacContainerHost.Create();
        await Parallel.ForEachAsync(Enumerable.Range(0, 16), async (value, _) =>
        {
            using (host.Harness.Profiler.StartServerSpan($"GET /{value}"))
            {
                await host.Resolve<IOrderManager>().GetAsync(value);
            }
        });
        await host.FlushAsync();

        var traces = await host.Storage.QueryAsync(new TraceQuery { Take = 100 });
        Assert.True(traces.TotalCount >= 16, $"Se esperaban 16 traces, hubo {traces.TotalCount}");
        Assert.Equal(traces.Items.Count, traces.Items.Select(item => item.TraceId).Distinct().Count());
    }

    [Fact]
    public async Task Calculator_without_suffix_is_not_instrumented()
    {
        await using var host = AutofacContainerHost.Create();
        Assert.Equal(3, host.Resolve<IBillingCalculator>().Add(1, 2));
        await host.FlushAsync();
        Assert.Equal(0, host.Storage.GetStats().SpanCount);
        Assert.False(ProxyUtil.IsProxy(host.Resolve<IBillingCalculator>()));
    }
}
