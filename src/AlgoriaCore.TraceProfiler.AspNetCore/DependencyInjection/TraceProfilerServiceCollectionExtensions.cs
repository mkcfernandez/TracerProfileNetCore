using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.DependencyInjection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AlgoriaCore.TraceProfiler.AspNetCore;

public static class TraceProfilerServiceCollectionExtensions
{
    public static IServiceCollection AddAlgoriaTraceProfiler(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<TraceProfilerOptions>(
            configuration.GetSection(TraceProfilerOptions.SectionName));
        return services.AddAlgoriaTraceProfiler();
    }

    public static IServiceCollection AddAlgoriaTraceProfiler(
        this IServiceCollection services,
        Action<TraceProfilerOptions>? configure = null)
    {
        if (configure is not null)
        {
            services.Configure(configure);
        }

        services.AddAlgoriaTraceProfilerCore();
        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.Converters.Add(new TraceIdJsonConverter());
            options.SerializerOptions.Converters.Add(new SpanIdJsonConverter());
            options.SerializerOptions.Converters.Add(new NullableSpanIdJsonConverter());
            options.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        });
        return services;
    }

    internal static bool IsExcluded(PathString path, IEnumerable<string> prefixes) =>
        prefixes.Any(prefix => path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase));
}
