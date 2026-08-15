using AlgoriaCore.TraceProfiler;
using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Enrichment;
using AlgoriaCore.TraceProfiler.Mapping;
using AlgoriaCore.TraceProfiler.Processing;
using AlgoriaCore.TraceProfiler.Redaction;
using AlgoriaCore.TraceProfiler.Sampling;
using AlgoriaCore.TraceProfiler.Storage;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Tests;

internal sealed class ProfilerHarness : IAsyncDisposable
{
    public TraceProfiler Profiler { get; }
    public InMemoryTraceStorage Storage { get; }
    public DefaultTraceCollector Collector { get; }
    public TraceProfilerOptions Options { get; }

    private ProfilerHarness(
        TraceProfiler profiler,
        InMemoryTraceStorage storage,
        DefaultTraceCollector collector,
        TraceProfilerOptions options)
    {
        Profiler = profiler;
        Storage = storage;
        Collector = collector;
        Options = options;
    }

    public static ProfilerHarness Create(Action<TraceProfilerOptions>? configure = null)
    {
        var options = new TraceProfilerOptions
        {
            Enabled = true,
            ServiceName = "core-tests",
            ServiceVersion = "1.0.0",
            Environment = "Test"
        };
        options.Sampling.Strategy = SamplingStrategy.Always;
        options.Storage.MaxTraces = 100;
        options.Storage.Retention = TimeSpan.FromHours(1);
        options.Storage.CleanupInterval = TimeSpan.FromMinutes(5);
        configure?.Invoke(options);

        var opts = Microsoft.Extensions.Options.Options.Create(options);
        var storage = new InMemoryTraceStorage(opts);
        var collector = new DefaultTraceCollector(storage, new DefaultDataRedactor(opts), opts);
        var profiler = new TraceProfiler(
            opts,
            new AlgoriaCompositeSampler(opts),
            new ActivitySpanMapper(opts),
            collector,
            [new ResourceSpanEnricher(opts)],
            activitySourceName: $"Algoria.TraceProfiler.{Guid.NewGuid():N}");

        return new ProfilerHarness(profiler, storage, collector, options);
    }

    public async Task FlushAsync() => await Collector.FlushAsync();

    public async ValueTask DisposeAsync()
    {
        await Profiler.DisposeAsync();
        await Storage.DisposeAsync();
    }
}
