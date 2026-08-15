using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Autofac;
using AlgoriaCore.TraceProfiler.Profiling;
using Autofac;
using Autofac.Extras.DynamicProxy;

namespace AlgoriaCore.TraceProfiler.Tests;

public sealed class ConcurrencyAndReentrancyTests
{
    [Fact]
    public async Task Parallel_start_span_is_thread_safe()
    {
        await using var harness = ProfilerHarness.Create();
        await Parallel.ForEachAsync(Enumerable.Range(0, 40), async (i, ct) =>
        {
            await using var scope = await harness.Profiler.StartInternalSpanAsync($"work-{i}", cancellationToken: ct);
            scope.SetTag("i", i);
        });

        await harness.FlushAsync();
        Assert.True(harness.Storage.GetStats().SpanCount >= 40);
    }

    [Fact]
    public async Task Interceptor_does_not_recurse_when_guard_is_active()
    {
        var profiler = new CountingProfiler();
        var builder = new ContainerBuilder();
        builder.RegisterInstance<ITraceProfiler>(profiler);
        builder.RegisterType<ProfilingInterceptor>().AsSelf().SingleInstance();
        builder.RegisterType<SampleManager>()
            .As<ISampleManager>()
            .EnableInterfaceInterceptors()
            .InterceptedBy(typeof(ProfilingInterceptor));
        var container = builder.Build();

        using (ReentrancyGuard.Enter())
        {
            await container.Resolve<ISampleManager>().WorkAsync();
        }

        Assert.Equal(0, profiler.Starts);
    }

    [Fact]
    public async Task Interceptor_creates_a_single_span_per_call()
    {
        var profiler = new CountingProfiler();
        var builder = new ContainerBuilder();
        builder.RegisterInstance<ITraceProfiler>(profiler);
        builder.RegisterType<ProfilingInterceptor>().AsSelf().SingleInstance();
        builder.RegisterType<SampleManager>()
            .As<ISampleManager>()
            .EnableInterfaceInterceptors()
            .InterceptedBy(typeof(ProfilingInterceptor));
        var container = builder.Build();

        await container.Resolve<ISampleManager>().WorkAsync();
        Assert.Equal(1, profiler.Starts);
    }

    public interface ISampleManager
    {
        Task WorkAsync();
    }

    public sealed class SampleManager : ISampleManager
    {
        public Task WorkAsync() => Task.CompletedTask;
    }

    private sealed class CountingProfiler : ITraceProfiler
    {
        public int Starts;
        public TraceContext? Current => null;

        public ISpanScope StartSpan(string name, SpanKind kind = SpanKind.Internal, IEnumerable<TraceTag>? tags = null, ActivityContext parentContext = default)
        {
            Interlocked.Increment(ref Starts);
            return NoopSpanScope.Instance;
        }

        public ISpanScope StartServerSpan(string name, IEnumerable<TraceTag>? tags = null, ActivityContext parentContext = default) =>
            StartSpan(name, SpanKind.Server, tags, parentContext);

        public ISpanScope StartInternalSpan(string name, IEnumerable<TraceTag>? tags = null, ActivityContext parentContext = default) =>
            StartSpan(name, SpanKind.Internal, tags, parentContext);

        public ISpanScope StartClientSpan(string name, IEnumerable<TraceTag>? tags = null, ActivityContext parentContext = default) =>
            StartSpan(name, SpanKind.Client, tags, parentContext);

        public ValueTask<ISpanScope> StartSpanAsync(string name, SpanKind kind = SpanKind.Internal, IEnumerable<TraceTag>? tags = null, ActivityContext parentContext = default, CancellationToken cancellationToken = default) =>
            new(StartSpan(name, kind, tags, parentContext));

        public ValueTask<ISpanScope> StartServerSpanAsync(string name, IEnumerable<TraceTag>? tags = null, ActivityContext parentContext = default, CancellationToken cancellationToken = default) =>
            StartSpanAsync(name, SpanKind.Server, tags, parentContext, cancellationToken);

        public ValueTask<ISpanScope> StartInternalSpanAsync(string name, IEnumerable<TraceTag>? tags = null, ActivityContext parentContext = default, CancellationToken cancellationToken = default) =>
            StartSpanAsync(name, SpanKind.Internal, tags, parentContext, cancellationToken);

        public ValueTask<ISpanScope> StartClientSpanAsync(string name, IEnumerable<TraceTag>? tags = null, ActivityContext parentContext = default, CancellationToken cancellationToken = default) =>
            StartSpanAsync(name, SpanKind.Client, tags, parentContext, cancellationToken);
    }
}
