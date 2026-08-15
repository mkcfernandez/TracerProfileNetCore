using AlgoriaCore.TraceProfiler.EntityFramework;

namespace AlgoriaCore.TraceProfiler.Tests.EntityFramework;

public sealed class EfQueryCorrelationTests
{
    [Fact]
    public void Evicts_oldest_trace_states_when_over_capacity()
    {
        var correlation = new EfQueryCorrelation(maxTraces: 32);
        for (var i = 0; i < 80; i++)
        {
            correlation.OnQuery($"{i:x32}", "SELECT ?", nPlusOneThreshold: 5);
        }

        Assert.True(correlation.TraceCount <= 32, $"Quedaron {correlation.TraceCount} estados N+1");
    }

    [Fact]
    public void Forget_removes_a_trace()
    {
        var correlation = new EfQueryCorrelation(maxTraces: 32);
        correlation.OnQuery("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "SELECT ?", 5);
        correlation.Forget("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
        Assert.Equal(0, correlation.TraceCount);
    }
}
