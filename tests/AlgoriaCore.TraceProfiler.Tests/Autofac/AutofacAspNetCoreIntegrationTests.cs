using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.AspNetCore;
using AlgoriaCore.TraceProfiler.Autofac;
using Autofac;
using Autofac.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AlgoriaCore.TraceProfiler.Tests.Autofac;

public sealed class AutofacAspNetCoreIntegrationTests
{
    [Fact]
    public async Task Http_request_nests_manager_and_repository_spans()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Host.UseServiceProviderFactory(new AutofacServiceProviderFactory());
        builder.Host.ConfigureContainer<ContainerBuilder>(container =>
        {
            container.AddAlgoriaTraceProfiler();
            container.RegisterType<OrderRepository>().As<IOrderRepository>().InstancePerLifetimeScope();
            container.RegisterType<OrderManager>().As<IOrderManager>().InstancePerLifetimeScope();
        });
        builder.Services.AddAlgoriaTraceProfiler(options =>
        {
            options.Enabled = true;
            options.ServiceName = "autofac-web-tests";
            options.ActivitySourceName = $"Algoria.TraceProfiler.{Guid.NewGuid():N}";
            options.Sampling.Strategy = SamplingStrategy.Always;
        });

        var app = builder.Build();
        app.UseAlgoriaTraceProfiler();
        app.MapGet("/orders/{id:int}", async (int id, IOrderManager orders) =>
            Results.Ok(await orders.GetAsync(id)));
        await app.StartAsync();

        try
        {
            using var client = app.GetTestClient();
            (await client.GetAsync("/orders/3")).EnsureSuccessStatusCode();
            await app.Services.GetRequiredService<ITraceCollector>().FlushAsync();

            var storage = app.Services.GetRequiredService<ITraceStorage>();
            var traces = await storage.QueryAsync(new TraceQuery { Take = 10 });
            Assert.NotEmpty(traces.Items);
            var spans = await storage.GetSpansAsync(new TraceId(traces.Items[0].TraceId));
            Assert.Contains(spans, span => span.Kind == SpanKind.Server || span.Name.Contains("/orders", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(spans, span => span.Name.EndsWith("OrderManager.GetAsync", StringComparison.Ordinal));
            Assert.Contains(spans, span => span.Name.EndsWith("OrderRepository.GetAsync", StringComparison.Ordinal));

            var manager = spans.Single(span => span.Name.EndsWith("OrderManager.GetAsync", StringComparison.Ordinal));
            var repository = spans.Single(span => span.Name.EndsWith("OrderRepository.GetAsync", StringComparison.Ordinal));
            Assert.Equal(manager.SpanId, repository.ParentSpanId);
            Assert.Equal(manager.TraceId, repository.TraceId);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
