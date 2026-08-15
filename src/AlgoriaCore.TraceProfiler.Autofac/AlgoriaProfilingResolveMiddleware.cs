using Autofac;
using Autofac.Core;
using Autofac.Core.Resolving.Pipeline;
using AlgoriaCore.TraceProfiler.Abstractions;
using Castle.DynamicProxy;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Autofac;

internal sealed class AlgoriaProfilingResolveMiddleware : IResolveMiddleware
{
    public static readonly AlgoriaProfilingResolveMiddleware Shared = new();
    private static readonly ProxyGenerator Generator = new();

    public PipelinePhase Phase => PipelinePhase.Activation;

    public void Execute(ResolveRequestContext context, Action<ResolveRequestContext> next)
    {
        next(context);
        var instance = context.Instance;
        if (instance is null || ProxyUtil.IsProxy(instance))
        {
            return;
        }

        if (context.Service is not IServiceWithType typed || !typed.ServiceType.IsInterface)
        {
            return;
        }

        var serviceType = typed.ServiceType;
        if (serviceType.IsGenericTypeDefinition ||
            InvocationFilter.IsInfrastructure(serviceType) ||
            serviceType == typeof(ProfilingInterceptor) ||
            typeof(IInterceptor).IsAssignableFrom(serviceType))
        {
            return;
        }

        if (!context.TryResolve<IOptions<TraceProfilerOptions>>(out var optionsAccessor))
        {
            return;
        }

        var options = optionsAccessor.Value;
        if (!options.Instrumentation.AutofacInterceptors || !options.Autofac.Enabled)
        {
            return;
        }

        var implementation = instance.GetType();
        var forced = context.Registration.Metadata.TryGetValue(AlgoriaProfilingMetadata.ForceKey, out var marker) &&
                     marker is true;
        if (!forced && !InvocationFilter.MatchesTypeFilter(implementation, options))
        {
            return;
        }

        if (!context.TryResolve<ProfilingInterceptor>(out var interceptor))
        {
            return;
        }

        context.Instance = Wrap(serviceType, instance, interceptor);
    }

    private static object Wrap(Type serviceType, object target, IInterceptor interceptor)
    {
        var extras = target.GetType().GetInterfaces()
            .Where(candidate =>
                candidate != serviceType &&
                candidate.IsPublic &&
                !candidate.IsGenericTypeDefinition &&
                !InvocationFilter.IsInfrastructure(candidate))
            .Distinct()
            .ToArray();

        return extras.Length == 0
            ? Generator.CreateInterfaceProxyWithTarget(serviceType, target, interceptor)
            : Generator.CreateInterfaceProxyWithTarget(serviceType, extras, target, interceptor);
    }
}
