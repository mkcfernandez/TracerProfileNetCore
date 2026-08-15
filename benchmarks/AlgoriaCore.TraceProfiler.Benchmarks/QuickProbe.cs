using System.Diagnostics;
using AlgoriaCore.TraceProfiler.Abstractions;

namespace AlgoriaCore.TraceProfiler.Benchmarks;

/// <summary>
/// Medición direccional (no BenchmarkDotNet) para el reporte de auditoría.
/// Invocar: dotnet run -c Release -- --probe
/// </summary>
internal static class QuickProbe
{
    public static async Task RunAsync()
    {
        Console.WriteLine("Algoria Trace Profiler — probe de overhead (Release, no BDN)");
        Console.WriteLine();

        await MeasureAsync("sin profiler (trabajo puro)", null, static () => Work());
        await MeasureAsync("Enabled=false", options => options.Enabled = false, static runtime =>
        {
            using var scope = runtime.Profiler.StartInternalSpan("probe");
            Work();
        });
        await MeasureAsync("sampling 100%", options => options.Sampling.Strategy = SamplingStrategy.Always, static runtime =>
        {
            using var scope = runtime.Profiler.StartInternalSpan("probe");
            Work();
        });
        await MeasureAsync("sampling 10%", options =>
        {
            options.Sampling.Strategy = SamplingStrategy.Probability;
            options.Sampling.Probability = 0.10;
        }, static runtime =>
        {
            using var scope = runtime.Profiler.StartInternalSpan("probe");
            Work();
        });
        await MeasureAsync("sampling 1%", options =>
        {
            options.Sampling.Strategy = SamplingStrategy.Probability;
            options.Sampling.Probability = 0.01;
        }, static runtime =>
        {
            using var scope = runtime.Profiler.StartInternalSpan("probe");
            Work();
        });

        await using var volume = BenchmarkFactory.Create("probe-volume", options =>
        {
            options.Sampling.Strategy = SamplingStrategy.Always;
            options.Capture.MaxSpansPerTrace = 10_000;
            options.Storage.MaxTraces = 2_000;
        });

        var sw = Stopwatch.StartNew();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var tasks = Enumerable.Range(0, 1000).Select(_ => Task.Run(() =>
        {
            using var scope = volume.Profiler.StartServerSpan("GET /probe");
            scope.SetStatus(SpanStatus.Ok);
        })).ToArray();
        await Task.WhenAll(tasks);
        await volume.Collector.FlushAsync();
        sw.Stop();
        Console.WriteLine(
            $"1000 requests concurrentes + flush: {sw.Elapsed.TotalMilliseconds:0.0} ms, dropped={volume.Collector.DroppedSpans}, traces={volume.Storage.GetStats().TraceCount}");

        sw.Restart();
        before = GC.GetAllocatedBytesForCurrentThread();
        using (var root = volume.Profiler.StartServerSpan("GET /volume"))
        {
            for (var i = 0; i < 10_000; i++)
            {
                using var child = volume.Profiler.StartInternalSpan("probe.child");
            }
        }

        await volume.Collector.FlushAsync();
        sw.Stop();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        var stats = volume.Storage.GetStats();
        Console.WriteLine(
            $"10_000 spans + flush: {sw.Elapsed.TotalMilliseconds:0.0} ms, alloc≈{allocated / 1024.0:0} KB, dropped={volume.Collector.DroppedSpans}, storedSpans={stats.SpanCount}");
    }

    private static async Task MeasureAsync(string name, Action<TraceProfilerOptions>? configure, Action<BenchmarkRuntime> action)
    {
        await using var runtime = BenchmarkFactory.Create("probe-" + name, configure);
        for (var i = 0; i < 200; i++)
        {
            action(runtime);
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var before = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        const int iterations = 5_000;
        for (var i = 0; i < iterations; i++)
        {
            action(runtime);
        }

        sw.Stop();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine(
            $"{name,-28} {sw.Elapsed.TotalMilliseconds * 1000 / iterations,8:0.0} ns/op   {allocated / (double)iterations,8:0} B/op   dropped={runtime.Collector.DroppedSpans}");
        await Task.CompletedTask;
    }

    private static async Task MeasureAsync(string name, Action<TraceProfilerOptions>? configure, Action action)
    {
        await MeasureAsync(name, configure, _ => action());
    }

    private static int Work() => 1 + 1;
}
