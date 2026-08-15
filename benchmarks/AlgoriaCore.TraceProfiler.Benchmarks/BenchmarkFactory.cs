using AlgoriaCore.TraceProfiler;
using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Enrichment;
using AlgoriaCore.TraceProfiler.Mapping;
using AlgoriaCore.TraceProfiler.Processing;
using AlgoriaCore.TraceProfiler.Redaction;
using AlgoriaCore.TraceProfiler.Sampling;
using AlgoriaCore.TraceProfiler.Storage;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Benchmarks;

internal sealed class BenchmarkRuntime : IAsyncDisposable
{
    public required TraceProfilerOptions Options { get; init; }
    public required IOptions<TraceProfilerOptions> OptionsAccessor { get; init; }
    public required InMemoryTraceStorage Storage { get; init; }
    public required DefaultTraceCollector Collector { get; init; }
    public required TraceProfiler Profiler { get; init; }

    public async ValueTask DisposeAsync()
    {
        await Profiler.DisposeAsync().ConfigureAwait(false);
        await Collector.DisposeAsync().ConfigureAwait(false);
        await Storage.DisposeAsync().ConfigureAwait(false);
    }
}

internal static class BenchmarkFactory
{
    public static BenchmarkRuntime Create(string name, Action<TraceProfilerOptions>? configure = null)
    {
        var options = new TraceProfilerOptions
        {
            Enabled = true,
            ServiceName = $"bench-{name}",
            ActivitySourceName = $"Algoria.TraceProfiler.Bench.{name}.{Guid.NewGuid():N}"
        };
        options.Sampling.Strategy = SamplingStrategy.Always;
        options.Storage.MaxTraces = 2_000;
        options.Storage.ChannelCapacity = 16_384;
        options.Storage.CleanupInterval = TimeSpan.FromHours(1);
        options.Capture.MaxSpansPerTrace = 10_000;
        configure?.Invoke(options);

        var accessor = Options.Create(options);
        var storage = new InMemoryTraceStorage(accessor);
        var collector = new DefaultTraceCollector(storage, new DefaultDataRedactor(accessor), accessor);
        var profiler = new TraceProfiler(
            accessor,
            new AlgoriaCompositeSampler(accessor),
            new ActivitySpanMapper(accessor),
            collector,
            [new ResourceSpanEnricher(accessor)],
            options.ActivitySourceName);

        return new BenchmarkRuntime
        {
            Options = options,
            OptionsAccessor = accessor,
            Storage = storage,
            Collector = collector,
            Profiler = profiler
        };
    }
}
