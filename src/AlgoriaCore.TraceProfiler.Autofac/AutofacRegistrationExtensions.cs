using System.Reflection;
using Autofac;
using Autofac.Builder;

namespace AlgoriaCore.TraceProfiler.Autofac;

public static class AutofacRegistrationExtensions
{
    public static ContainerBuilder AddAlgoriaTraceProfiler(this ContainerBuilder builder)
    {
        builder.RegisterModule<AlgoriaTraceProfilerModule>();
        return builder;
    }

    public static ContainerBuilder AddAlgoriaTraceProfilerInterceptors(this ContainerBuilder builder)
    {
        builder.RegisterType<ProfilingInterceptor>()
            .AsSelf()
            .SingleInstance()
            .IfNotRegistered(typeof(ProfilingInterceptor));
        return builder;
    }

    public static ContainerBuilder RegisterAlgoriaInterceptedTypes(
        this ContainerBuilder builder,
        Assembly assembly,
        params string[] typeNameSuffixes)
    {
        builder.AddAlgoriaTraceProfiler();
        var suffixes = typeNameSuffixes.Length == 0
            ? ["Manager", "Service", "Repository"]
            : typeNameSuffixes;

        builder.RegisterAssemblyTypes(assembly)
            .Where(type => suffixes.Any(suffix => type.Name.EndsWith(suffix, StringComparison.Ordinal))
                           && type.GetInterfaces().Length > 0)
            .AsImplementedInterfaces()
            .InstancePerLifetimeScope();

        return builder;
    }

    public static IRegistrationBuilder<TLimit, TActivatorData, TStyle> EnableAlgoriaProfiling<TLimit, TActivatorData, TStyle>(
        this IRegistrationBuilder<TLimit, TActivatorData, TStyle> registration)
        where TActivatorData : ReflectionActivatorData
    {
        return registration
            .WithMetadata(AlgoriaProfilingMetadata.ForceKey, true)
            .ConfigurePipeline(pipeline => pipeline.Use(AlgoriaProfilingResolveMiddleware.Shared));
    }
}
