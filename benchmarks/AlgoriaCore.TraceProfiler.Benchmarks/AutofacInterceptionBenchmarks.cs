using AlgoriaCore.TraceProfiler;
using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Autofac;
using AlgoriaCore.TraceProfiler.Enrichment;
using AlgoriaCore.TraceProfiler.Mapping;
using AlgoriaCore.TraceProfiler.Processing;
using AlgoriaCore.TraceProfiler.Redaction;
using AlgoriaCore.TraceProfiler.Sampling;
using AlgoriaCore.TraceProfiler.Storage;
using Autofac;
using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Benchmarks;

[MemoryDiagnoser]
public class AutofacInterceptionBenchmarks : IDisposable
{
    private IWork _direct = null!;
    private IWork _instrumented = null!;
    private IWork _sampled = null!;
    private IWork _disabled = null!;
    private readonly List<IContainer> _containers = [];
    private readonly List<IAsyncDisposable> _disposables = [];

    [GlobalSetup]
    public void Setup()
    {
        _direct = new WorkService();
        _instrumented = Build("instrumented", options => options.Sampling.Strategy = SamplingStrategy.Always);
        _sampled = Build("sampled", options => options.Sampling.Strategy = SamplingStrategy.Never);
        _disabled = Build("disabled", options => options.Autofac.Sampling = SamplingStrategy.Never);
    }

    [Benchmark(Baseline = true)]
    public int Direct_call() => _direct.Compute(1);

    [Benchmark]
    public int Instrumented() => _instrumented.Compute(1);

    [Benchmark]
    public int Instrumented_with_sampling() => _sampled.Compute(1);

    [Benchmark]
    public int Instrumented_sampling_disabled() => _disabled.Compute(1);

    public void Dispose()
    {
        foreach (var container in _containers)
        {
            container.Dispose();
        }

        foreach (var disposable in _disposables)
        {
            disposable.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private IWork Build(string name, Action<TraceProfilerOptions> configure)
    {
        var options = new TraceProfilerOptions
        {
            Enabled = true,
            ServiceName = $"bench-{name}",
            ActivitySourceName = $"Algoria.TraceProfiler.Bench.{name}.{Guid.NewGuid():N}"
        };
        options.Sampling.Strategy = SamplingStrategy.Always;
        options.Storage.MaxTraces = 32;
        options.Storage.CleanupInterval = TimeSpan.FromHours(1);
        configure(options);

        var opts = Options.Create(options);
        var storage = new InMemoryTraceStorage(opts);
        var collector = new DefaultTraceCollector(storage, new DefaultDataRedactor(opts), opts);
        var profiler = new TraceProfiler(
            opts,
            new AlgoriaCompositeSampler(opts),
            new ActivitySpanMapper(opts),
            collector,
            [new ResourceSpanEnricher(opts)],
            options.ActivitySourceName);
        _disposables.Add(profiler);
        _disposables.Add(storage);

        var builder = new ContainerBuilder();
        builder.RegisterInstance(opts).As<IOptions<TraceProfilerOptions>>().ExternallyOwned();
        builder.RegisterInstance(profiler).As<ITraceProfiler>().ExternallyOwned();
        builder.RegisterType<DefaultDataRedactor>().As<IDataRedactor>().SingleInstance();
        builder.AddAlgoriaTraceProfiler();
        builder.RegisterType<WorkService>().As<IWork>().SingleInstance();
        var container = builder.Build();
        _containers.Add(container);
        return container.Resolve<IWork>();
    }
}

public interface IWork
{
    int Compute(int value);
}

public sealed class WorkService : IWork
{
    public int Compute(int value) => value + 1;
}
