using Autofac;
using Autofac.Core;
using Autofac.Core.Registration;

namespace AlgoriaCore.TraceProfiler.Autofac;

internal sealed class AlgoriaTraceProfilerModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<ProfilingInterceptor>()
            .AsSelf()
            .SingleInstance()
            .IfNotRegistered(typeof(ProfilingInterceptor));
    }

    protected override void AttachToComponentRegistration(
        IComponentRegistryBuilder componentRegistry,
        IComponentRegistration registration)
    {
        registration.PipelineBuilding += (_, pipeline) =>
            pipeline.Use(AlgoriaProfilingResolveMiddleware.Shared);
    }
}
