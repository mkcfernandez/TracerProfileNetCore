using AlgoriaCore.TraceProfiler;
using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Enrichment;
using AlgoriaCore.TraceProfiler.Http;
using AlgoriaCore.TraceProfiler.Mapping;
using AlgoriaCore.TraceProfiler.Processing;
using AlgoriaCore.TraceProfiler.Redaction;
using AlgoriaCore.TraceProfiler.Sampling;
using AlgoriaCore.TraceProfiler.Storage;
using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Benchmarks;

[MemoryDiagnoser]
public class HttpClientBenchmarks : IDisposable
{
    private HttpClient _direct = null!;
    private HttpClient _instrumented = null!;
    private HttpClient _disabled = null!;
    private HttpClient _sampled = null!;
    private readonly List<IAsyncDisposable> _disposables = [];

    [GlobalSetup]
    public void Setup()
    {
        _direct = new HttpClient(new BenchmarkStubHandler(), disposeHandler: true)
        {
            BaseAddress = new Uri("https://payments.example/")
        };
        _instrumented = Create("instrumented", options => options.Sampling.Strategy = SamplingStrategy.Always);
        _disabled = Create("disabled", options => options.Http.Enabled = false);
        _sampled = Create("sampled", options => options.Sampling.Strategy = SamplingStrategy.Never);
    }

    [Benchmark(Baseline = true)]
    public Task<HttpResponseMessage> Direct_call() => _direct.GetAsync("/ok");

    [Benchmark]
    public Task<HttpResponseMessage> Instrumented() => _instrumented.GetAsync("/ok");

    [Benchmark]
    public Task<HttpResponseMessage> Instrumented_disabled() => _disabled.GetAsync("/ok");

    [Benchmark]
    public Task<HttpResponseMessage> Instrumented_sampling_disabled() => _sampled.GetAsync("/ok");

    public void Dispose()
    {
        _direct.Dispose();
        _instrumented.Dispose();
        _disabled.Dispose();
        _sampled.Dispose();
        foreach (var disposable in _disposables)
        {
            disposable.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private HttpClient Create(string name, Action<TraceProfilerOptions> configure)
    {
        var options = new TraceProfilerOptions
        {
            Enabled = true,
            ServiceName = $"http-bench-{name}",
            ActivitySourceName = $"Algoria.TraceProfiler.HttpBench.{name}.{Guid.NewGuid():N}"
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
        return new HttpClient(new AlgoriaHttpClientProfilingHandler(profiler, opts)
        {
            InnerHandler = new BenchmarkStubHandler()
        })
        {
            BaseAddress = new Uri("https://payments.example/")
        };
    }
}

internal sealed class BenchmarkStubHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
}
