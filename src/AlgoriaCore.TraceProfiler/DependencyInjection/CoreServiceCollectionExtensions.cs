using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Enrichment;
using AlgoriaCore.TraceProfiler.Mapping;
using AlgoriaCore.TraceProfiler.Processing;
using AlgoriaCore.TraceProfiler.Query;
using AlgoriaCore.TraceProfiler.Redaction;
using AlgoriaCore.TraceProfiler.Sampling;
using AlgoriaCore.TraceProfiler.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.DependencyInjection;

public static class CoreServiceCollectionExtensions
{
    public static IServiceCollection AddAlgoriaTraceProfilerCore(this IServiceCollection services)
    {
        services.AddOptions<TraceProfilerOptions>();
        services.TryAddSingleton<ITraceSampler, AlgoriaCompositeSampler>();
        services.TryAddSingleton<ISpanMapper, ActivitySpanMapper>();
        services.TryAddSingleton<IDataRedactor, DefaultDataRedactor>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ITraceEnricher, ResourceSpanEnricher>());
        services.TryAddSingleton<ITraceStorage, InMemoryTraceStorage>();
        services.TryAddSingleton<ITraceCollector, DefaultTraceCollector>();
        services.TryAddSingleton<ITraceQueryService, TraceQueryService>();
        services.TryAddSingleton<ITraceProfiler, TraceProfiler>();
        services.TryAddSingleton(sp =>
        {
            var options = sp.GetRequiredService<IOptions<TraceProfilerOptions>>().Value;
            return new ProfilerSession
            {
                ServiceName = options.ServiceName,
                Status = ProfilerSessionStatus.Running
            };
        });
        return services;
    }
}
