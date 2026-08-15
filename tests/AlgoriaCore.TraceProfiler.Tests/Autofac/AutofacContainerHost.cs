using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Autofac;
using AlgoriaCore.TraceProfiler.Redaction;
using Autofac;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Tests.Autofac;

internal sealed class AutofacContainerHost : IAsyncDisposable
{
    public ProfilerHarness Harness { get; }
    public IContainer Container { get; }

    private AutofacContainerHost(ProfilerHarness harness, IContainer container)
    {
        Harness = harness;
        Container = container;
    }

    public static AutofacContainerHost Create(
        Action<TraceProfilerOptions>? configure = null,
        Action<ContainerBuilder>? configureContainer = null)
    {
        var harness = ProfilerHarness.Create(options =>
        {
            options.ServiceName = "autofac-tests";
            configure?.Invoke(options);
        });

        var builder = new ContainerBuilder();
        builder.RegisterInstance(Options.Create(harness.Options))
            .As<IOptions<TraceProfilerOptions>>()
            .ExternallyOwned();
        builder.RegisterInstance(harness.Profiler).As<ITraceProfiler>().ExternallyOwned();
        builder.RegisterType<DefaultDataRedactor>().As<IDataRedactor>().SingleInstance();
        builder.AddAlgoriaTraceProfiler();
        builder.RegisterType<OrderRepository>().As<IOrderRepository>().InstancePerLifetimeScope();
        builder.RegisterType<OrderManager>().As<IOrderManager>().InstancePerLifetimeScope();
        builder.RegisterType<PaymentService>().As<IPaymentService>().InstancePerLifetimeScope();
        builder.RegisterType<BillingCalculator>().As<IBillingCalculator>().InstancePerLifetimeScope();
        configureContainer?.Invoke(builder);
        return new AutofacContainerHost(harness, builder.Build());
    }

    public T Resolve<T>() where T : notnull => Container.Resolve<T>();

    public async Task FlushAsync() => await Harness.FlushAsync();

    public ITraceStorage Storage => Harness.Storage;

    public async ValueTask DisposeAsync()
    {
        await Container.DisposeAsync();
        await Harness.DisposeAsync();
    }
}
