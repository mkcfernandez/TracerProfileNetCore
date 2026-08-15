using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;
using AlgoriaCore.TraceProfiler.Abstractions;

namespace AlgoriaCore.TraceProfiler.Http;

internal sealed class AlgoriaHttpMessageHandlerBuilderFilter : IHttpMessageHandlerBuilderFilter
{
    private readonly IServiceProvider _services;

    public AlgoriaHttpMessageHandlerBuilderFilter(IServiceProvider services)
    {
        _services = services;
    }

    public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next)
    {
        return builder =>
        {
            next(builder);
            var options = _services.GetService<IOptions<TraceProfilerOptions>>()?.Value;
            if (options is { Enabled: true, Instrumentation.HttpClient: true, Http.Enabled: true })
            {
                var handler = (builder.Services ?? _services).GetRequiredService<AlgoriaHttpClientProfilingHandler>();
                builder.AdditionalHandlers.Add(handler);
            }
        };
    }
}
