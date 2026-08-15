using AlgoriaCore.TraceProfiler.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http;

namespace AlgoriaCore.TraceProfiler.Http;

public static class HttpServiceCollectionExtensions
{
    public static IServiceCollection AddAlgoriaHttpProfiler(this IServiceCollection services)
    {
        services.AddAlgoriaTraceProfilerCore();
        services.TryAddTransient<AlgoriaHttpClientProfilingHandler>();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IHttpMessageHandlerBuilderFilter, AlgoriaHttpMessageHandlerBuilderFilter>());
        return services;
    }

    public static IHttpClientBuilder AddAlgoriaTraceProfiler(this IHttpClientBuilder builder)
    {
        builder.Services.AddAlgoriaHttpProfiler();
        return builder.AddHttpMessageHandler<AlgoriaHttpClientProfilingHandler>();
    }

    public static HttpClient CreateAlgoriaHttpClient(
        this IServiceProvider services,
        HttpMessageHandler innerHandler)
    {
        var handler = services.GetRequiredService<AlgoriaHttpClientProfilingHandler>();
        handler.InnerHandler = innerHandler;
        return new HttpClient(handler, disposeHandler: true);
    }
}
