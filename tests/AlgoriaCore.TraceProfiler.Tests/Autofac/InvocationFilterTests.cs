using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Autofac;

namespace AlgoriaCore.TraceProfiler.Tests.Autofac;

public sealed class InvocationFilterTests
{
    [Fact]
    public void Default_suffixes_match_manager_service_repository()
    {
        var options = new TraceProfilerOptions();
        Assert.True(InvocationFilter.ShouldInstrumentType(typeof(OrderManager), options));
        Assert.True(InvocationFilter.ShouldInstrumentType(typeof(PaymentService), options));
        Assert.True(InvocationFilter.ShouldInstrumentType(typeof(OrderRepository), options));
        Assert.False(InvocationFilter.ShouldInstrumentType(typeof(OrderWorker), options));
        Assert.False(InvocationFilter.ShouldInstrumentType(typeof(BillingCalculator), options));
    }

    [Fact]
    public void Exclude_namespace_wins()
    {
        var options = new TraceProfilerOptions();
        options.Autofac.ExcludeNamespaces = ["AlgoriaCore.TraceProfiler.Tests.Autofac"];
        Assert.False(InvocationFilter.ShouldInstrumentType(typeof(OrderManager), options));
    }

    [Fact]
    public void Include_namespace_restricts_matches()
    {
        var options = new TraceProfilerOptions();
        options.Autofac.IncludeNamespaces = ["Other.App"];
        Assert.False(InvocationFilter.ShouldInstrumentType(typeof(OrderManager), options));
        options.Autofac.IncludeNamespaces = ["AlgoriaCore.TraceProfiler.Tests.Autofac"];
        Assert.True(InvocationFilter.ShouldInstrumentType(typeof(OrderManager), options));
    }

    [Fact]
    public void Include_types_adds_types_without_suffix()
    {
        var options = new TraceProfilerOptions();
        options.Autofac.IncludeTypes = ["OrderWorker"];
        Assert.True(InvocationFilter.ShouldInstrumentType(typeof(OrderWorker), options));
        Assert.True(InvocationFilter.ShouldInstrumentType(typeof(OrderManager), options));
    }

    [Fact]
    public void Exclude_types_and_methods()
    {
        var options = new TraceProfilerOptions();
        options.Autofac.ExcludeTypes = ["*Repository"];
        Assert.False(InvocationFilter.ShouldInstrumentType(typeof(OrderRepository), options));
        Assert.True(InvocationFilter.ShouldInstrumentType(typeof(OrderManager), options));

        options.Autofac.ExcludeMethods = ["Touch"];
        var method = typeof(OrderManager).GetMethod(nameof(OrderManager.Touch))!;
        Assert.False(InvocationFilter.ShouldInstrumentMethod(typeof(OrderManager), method, options));
        Assert.True(InvocationFilter.ShouldInstrumentMethod(
            typeof(OrderManager),
            typeof(OrderManager).GetMethod(nameof(OrderManager.Get))!,
            options));
    }

    [Fact]
    public void Include_methods_limits_instrumentation()
    {
        var options = new TraceProfilerOptions();
        options.Autofac.IncludeMethods = ["GetAsync"];
        Assert.True(InvocationFilter.ShouldInstrumentMethod(
            typeof(OrderManager),
            typeof(OrderManager).GetMethod(nameof(OrderManager.GetAsync))!,
            options));
        Assert.False(InvocationFilter.ShouldInstrumentMethod(
            typeof(OrderManager),
            typeof(OrderManager).GetMethod(nameof(OrderManager.Get))!,
            options));
    }

    [Fact]
    public void Span_name_uses_namespace_type_method()
    {
        var name = SpanNameFormatter.Format(
            typeof(OrderManager),
            typeof(OrderManager).GetMethod(nameof(OrderManager.GetAsync))!,
            new AutofacInstrumentationOptions());
        Assert.Equal("AlgoriaCore.TraceProfiler.Tests.Autofac.OrderManager.GetAsync", name);
    }

    [Fact]
    public void Wildcard_patterns()
    {
        Assert.True(InvocationFilter.MatchesPattern("OrderRepository", "*Repository"));
        Assert.True(InvocationFilter.MatchesPattern("GetAsync", "Get*"));
        Assert.False(InvocationFilter.MatchesPattern("Touch", "Get*"));
    }
}
