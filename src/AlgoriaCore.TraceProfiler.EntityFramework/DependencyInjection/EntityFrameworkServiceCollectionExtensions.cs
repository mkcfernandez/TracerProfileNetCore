using AlgoriaCore.TraceProfiler.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace AlgoriaCore.TraceProfiler.EntityFramework;

public static class EntityFrameworkServiceCollectionExtensions
{
    public static IServiceCollection AddAlgoriaEntityFrameworkProfiler(this IServiceCollection services)
    {
        services.AddAlgoriaTraceProfilerCore();
        services.TryAddSingleton<EfQueryCorrelation>();
        services.TryAddSingleton<EfCommandSpanProcessor>();
        services.TryAddSingleton<AlgoriaEfCommandInterceptor>();
        services.TryAddSingleton<EfCoreDiagnosticSubscriber>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService>(sp =>
            sp.GetRequiredService<EfCoreDiagnosticSubscriber>()));
        return services;
    }

    public static DbContextOptionsBuilder AddAlgoriaTraceProfiler(
        this DbContextOptionsBuilder builder,
        IServiceProvider services)
    {
        var interceptor = services.GetService<AlgoriaEfCommandInterceptor>();
        if (interceptor is not null)
        {
            builder.AddInterceptors(interceptor);
        }

        return builder;
    }

    public static DbContextOptionsBuilder<TContext> AddAlgoriaTraceProfiler<TContext>(
        this DbContextOptionsBuilder<TContext> builder,
        IServiceProvider services)
        where TContext : DbContext
    {
        ((DbContextOptionsBuilder)builder).AddAlgoriaTraceProfiler(services);
        return builder;
    }

    public static DbContextOptionsBuilder AddAlgoriaTraceProfiler(
        this DbContextOptionsBuilder builder,
        IInterceptor interceptor)
    {
        builder.AddInterceptors(interceptor);
        return builder;
    }

    public static DbContextOptionsBuilder<TContext> AddAlgoriaTraceProfiler<TContext>(
        this DbContextOptionsBuilder<TContext> builder,
        IInterceptor interceptor)
        where TContext : DbContext
    {
        builder.AddInterceptors(interceptor);
        return builder;
    }
}
