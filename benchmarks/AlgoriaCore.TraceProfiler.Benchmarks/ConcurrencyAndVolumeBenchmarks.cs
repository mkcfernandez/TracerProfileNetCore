using AlgoriaCore.TraceProfiler.Abstractions;
using BenchmarkDotNet.Attributes;

namespace AlgoriaCore.TraceProfiler.Benchmarks;

/// <summary>
/// Escenarios 9–10: 1000 requests concurrentes y 10_000 spans.
/// Miden ingestión + persistencia, no solo StartActivity.
/// </summary>
[MemoryDiagnoser]
public class ConcurrencyAndVolumeBenchmarks : IAsyncDisposable
{
    private BenchmarkRuntime _runtime = null!;

    [GlobalSetup]
    public void Setup()
    {
        _runtime = BenchmarkFactory.Create("volume", options =>
        {
            options.Sampling.Strategy = SamplingStrategy.Always;
            options.Storage.MaxTraces = 2_000;
            options.Capture.MaxSpansPerTrace = 10_000;
        });
    }

    [Benchmark]
    public async Task Concurrent_1000_requests()
    {
        var tasks = new Task[1000];
        for (var i = 0; i < tasks.Length; i++)
        {
            tasks[i] = Task.Run(() =>
            {
                using var scope = _runtime.Profiler.StartServerSpan("GET /bench");
                scope.SetTag("http.request.method", "GET");
                scope.SetStatus(SpanStatus.Ok);
            });
        }

        await Task.WhenAll(tasks);
        await _runtime.Collector.FlushAsync();
    }

    [Benchmark]
    public async Task Volume_10000_spans()
    {
        using var root = _runtime.Profiler.StartServerSpan("GET /volume");
        for (var i = 0; i < 10_000; i++)
        {
            using var child = _runtime.Profiler.StartInternalSpan("bench.child");
            child.SetStatus(SpanStatus.Ok);
        }

        await _runtime.Collector.FlushAsync();
    }

    public ValueTask DisposeAsync() => _runtime.DisposeAsync();
}
