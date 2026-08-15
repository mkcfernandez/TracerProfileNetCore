using AlgoriaCore.TraceProfiler.Abstractions;
using BenchmarkDotNet.Attributes;

namespace AlgoriaCore.TraceProfiler.Benchmarks;

/// <summary>
/// Escenarios 1–4: aplicación sin profiler vs sampling 100% / 10% / 1%.
/// Objetivo: el trabajo de usuario (sumar un entero) no debe crecer más de
/// lo indicado en el reporte de auditoría cuando el sampler descarta.
/// </summary>
[MemoryDiagnoser]
public class SamplingOverheadBenchmarks : IAsyncDisposable
{
    private BenchmarkRuntime _disabled = null!;
    private BenchmarkRuntime _always = null!;
    private BenchmarkRuntime _tenPercent = null!;
    private BenchmarkRuntime _onePercent = null!;

    [GlobalSetup]
    public void Setup()
    {
        _disabled = BenchmarkFactory.Create("off", options => options.Enabled = false);
        _always = BenchmarkFactory.Create("p100", options => options.Sampling.Strategy = SamplingStrategy.Always);
        _tenPercent = BenchmarkFactory.Create("p10", options =>
        {
            options.Sampling.Strategy = SamplingStrategy.Probability;
            options.Sampling.Probability = 0.10;
        });
        _onePercent = BenchmarkFactory.Create("p1", options =>
        {
            options.Sampling.Strategy = SamplingStrategy.Probability;
            options.Sampling.Probability = 0.01;
        });
    }

    [Benchmark(Baseline = true)]
    public int Application_without_profiler() => Work(1);

    [Benchmark]
    public int Profiler_disabled()
    {
        using var scope = _disabled.Profiler.StartInternalSpan("bench.work");
        return Work(1);
    }

    [Benchmark]
    public int Profiler_sampling_100()
    {
        using var scope = _always.Profiler.StartInternalSpan("bench.work");
        return Work(1);
    }

    [Benchmark]
    public int Profiler_sampling_10()
    {
        using var scope = _tenPercent.Profiler.StartInternalSpan("bench.work");
        return Work(1);
    }

    [Benchmark]
    public int Profiler_sampling_1()
    {
        using var scope = _onePercent.Profiler.StartInternalSpan("bench.work");
        return Work(1);
    }

    public async ValueTask DisposeAsync()
    {
        await _disabled.DisposeAsync();
        await _always.DisposeAsync();
        await _tenPercent.DisposeAsync();
        await _onePercent.DisposeAsync();
    }

    private static int Work(int value) => value + 1;
}
