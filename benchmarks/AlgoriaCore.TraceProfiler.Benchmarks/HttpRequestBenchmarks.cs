using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.AspNetCore;
using BenchmarkDotNet.Attributes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AlgoriaCore.TraceProfiler.Benchmarks;

/// <summary>
/// Escenario 5: request HTTP con y sin middleware de Algoria.
/// </summary>
[MemoryDiagnoser]
public class HttpRequestBenchmarks : IAsyncDisposable
{
    private HttpClient _plain = null!;
    private HttpClient _instrumented = null!;
    private HttpClient _sampled = null!;
    private WebApplication _plainApp = null!;
    private WebApplication _instrumentedApp = null!;
    private WebApplication _sampledApp = null!;

    [GlobalSetup]
    public async Task Setup()
    {
        (_plainApp, _plain) = await StartAsync("plain", instrument: false, _ => { });
        (_instrumentedApp, _instrumented) = await StartAsync("http100", instrument: true, options =>
            options.Sampling.Strategy = SamplingStrategy.Always);
        (_sampledApp, _sampled) = await StartAsync("http10", instrument: true, options =>
        {
            options.Sampling.Strategy = SamplingStrategy.Probability;
            options.Sampling.Probability = 0.10;
        });
    }

    [Benchmark(Baseline = true)]
    public Task<HttpResponseMessage> Http_without_profiler() => _plain.GetAsync("/ok");

    [Benchmark]
    public Task<HttpResponseMessage> Http_profiler_sampling_100() => _instrumented.GetAsync("/ok");

    [Benchmark]
    public Task<HttpResponseMessage> Http_profiler_sampling_10() => _sampled.GetAsync("/ok");

    public async ValueTask DisposeAsync()
    {
        _plain.Dispose();
        _instrumented.Dispose();
        _sampled.Dispose();
        await _plainApp.StopAsync();
        await _instrumentedApp.StopAsync();
        await _sampledApp.StopAsync();
        await _plainApp.DisposeAsync();
        await _instrumentedApp.DisposeAsync();
        await _sampledApp.DisposeAsync();
    }

    private static async Task<(WebApplication App, HttpClient Client)> StartAsync(
        string name,
        bool instrument,
        Action<TraceProfilerOptions> configure)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        if (instrument)
        {
            builder.Services.AddAlgoriaTraceProfiler(options =>
            {
                options.Enabled = true;
                options.ServiceName = $"http-bench-{name}";
                options.ActivitySourceName = $"Algoria.TraceProfiler.HttpReq.{name}.{Guid.NewGuid():N}";
                options.Storage.MaxTraces = 256;
                options.Storage.CleanupInterval = TimeSpan.FromHours(1);
                configure(options);
            });
        }

        var app = builder.Build();
        if (instrument)
        {
            app.UseAlgoriaTraceProfiler();
        }

        app.MapGet("/ok", () => Results.Ok(new { ok = true }));
        await app.StartAsync();
        return (app, app.GetTestClient());
    }
}
