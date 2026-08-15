using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Sampling;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Tests;

public sealed class SamplerTests
{
    [Fact]
    public void Probability_is_deterministic_for_the_same_trace_id()
    {
        var sampler = Create(options =>
        {
            options.Sampling.Strategy = SamplingStrategy.Probability;
            options.Sampling.Probability = 0.5;
        });
        var traceId = new TraceId("0123456789abcdef0123456789abcdef");
        var first = sampler.ShouldSample(Params(traceId));
        var second = sampler.ShouldSample(Params(traceId));

        Assert.Equal(first.Sampled, second.Sampled);
        Assert.Equal("Probability", first.SamplerName);
    }

    [Fact]
    public void Excluded_paths_are_never_sampled()
    {
        var sampler = Create();
        var decision = sampler.ShouldSample(Params(new TraceId("0123456789abcdef0123456789abcdef"), "/health"));
        Assert.False(decision.Sampled);
        Assert.Equal("ExcludedPath", decision.SamplerName);
    }

    [Fact]
    public void Never_strategy_discards()
    {
        var sampler = Create(options => options.Sampling.Strategy = SamplingStrategy.Never);
        Assert.False(sampler.ShouldSample(Params(new TraceId("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"))).Sampled);
    }

    [Fact]
    public async Task Discarded_spans_are_not_created_or_stored()
    {
        await using var harness = ProfilerHarness.Create(options => options.Sampling.Strategy = SamplingStrategy.Never);
        using (var scope = harness.Profiler.StartServerSpan("GET /api/orders"))
        {
            Assert.False(scope.IsSampled);
            Assert.Equal("0000000000000000", scope.SpanId.Value);
        }

        await harness.FlushAsync();
        Assert.Equal(0, harness.Storage.GetStats().SpanCount);
        Assert.Equal(0, harness.Storage.GetStats().TraceCount);
    }

    [Fact]
    public void Hash_ratio_is_stable_and_within_range()
    {
        var ratio = AlgoriaCompositeSampler.HashRatio("ffffffffffffffffffffffffffffffff");
        Assert.InRange(ratio, 0, 1);
        Assert.Equal(AlgoriaCompositeSampler.HashRatio("ffffffffffffffffffffffffffffffff"), ratio);
    }

    private static AlgoriaCompositeSampler Create(Action<TraceProfilerOptions>? configure = null)
    {
        var options = new TraceProfilerOptions();
        configure?.Invoke(options);
        return new AlgoriaCompositeSampler(Options.Create(options));
    }

    private static SamplingParameters Params(TraceId traceId, string? path = "/api/orders") =>
        new(traceId, "GET /api/orders", SpanKind.Server, default, path, "GET");
}
