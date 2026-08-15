using AlgoriaCore.TraceProfiler.Abstractions;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Enrichment;

public sealed class ResourceSpanEnricher : ITraceEnricher
{
    private readonly TraceProfilerOptions _options;

    public ResourceSpanEnricher(IOptions<TraceProfilerOptions> options)
    {
        _options = options.Value;
    }

    public void Enrich(SpanRecord span, Activity? activity = null)
    {
        if (span.Tags.All(tag => tag.Key != "service.name"))
        {
            span.Tags.Add(new TraceTag { Key = "service.name", Value = _options.ServiceName });
        }

        if (!string.IsNullOrWhiteSpace(_options.ServiceVersion) &&
            span.Tags.All(tag => tag.Key != "service.version"))
        {
            span.Tags.Add(new TraceTag { Key = "service.version", Value = _options.ServiceVersion });
        }

        if (span.Tags.All(tag => tag.Key != "deployment.environment"))
        {
            span.Tags.Add(new TraceTag { Key = "deployment.environment", Value = _options.Environment });
        }
    }
}
