using System.Diagnostics;
using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Profiling;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Http;

public sealed class AlgoriaHttpClientProfilingHandler : DelegatingHandler
{
    private readonly ITraceProfiler _profiler;
    private readonly IOptions<TraceProfilerOptions> _options;
    private readonly ISpanMapper? _mapper;
    private readonly ITraceCollector? _collector;
    private readonly IDataRedactor? _redactor;
    private readonly ITraceEnricher[] _enrichers;

    public AlgoriaHttpClientProfilingHandler(
        ITraceProfiler profiler,
        IOptions<TraceProfilerOptions> options)
        : this(profiler, options, mapper: null, collector: null, redactor: null, enrichers: null)
    {
    }

    public AlgoriaHttpClientProfilingHandler(
        ITraceProfiler profiler,
        IOptions<TraceProfilerOptions> options,
        ISpanMapper? mapper,
        ITraceCollector? collector,
        IDataRedactor? redactor,
        IEnumerable<ITraceEnricher>? enrichers)
    {
        _profiler = profiler;
        _options = options;
        _mapper = mapper;
        _collector = collector;
        _redactor = redactor;
        _enrichers = enrichers as ITraceEnricher[] ?? enrichers?.ToArray() ?? [];
    }

    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
        SendAsync(request, cancellationToken).GetAwaiter().GetResult();

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var options = _options.Value;
        if (!options.Enabled ||
            !options.Instrumentation.HttpClient ||
            !options.Http.Enabled ||
            ReentrancyGuard.IsActive ||
            HttpClientTagWriter.IsHostExcluded(request.RequestUri, options))
        {
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }

        var existing = Activity.Current;
        if (HttpClientTagWriter.IsOutgoingHttpActivity(existing))
        {
            return await InvokeWithExistingActivityAsync(request, existing!, options, cancellationToken)
                .ConfigureAwait(false);
        }

        var name = HttpClientTagWriter.BuildSpanName(request);
        if (existing is not null &&
            (existing.OperationName.Equals(name, StringComparison.Ordinal) ||
             existing.DisplayName.Equals(name, StringComparison.Ordinal)))
        {
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }

        await using var scope = _profiler.StartClientSpan(name);
        if (!scope.IsSampled)
        {
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }

        HttpClientTagWriter.ApplyRequestTags(scope, request, options);
        try
        {
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            HttpClientTagWriter.ApplyResponseTags(scope, response);
            return response;
        }
        catch (Exception ex)
        {
            scope.RecordException(ex);
            throw;
        }
    }

    private async Task<HttpResponseMessage> InvokeWithExistingActivityAsync(
        HttpRequestMessage request,
        Activity activity,
        TraceProfilerOptions options,
        CancellationToken cancellationToken)
    {
        if (activity.GetTagItem(HttpClientTagWriter.InstrumentedTag) is true or "true")
        {
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }

        HttpClientTagWriter.ApplyRequestTags(activity, request, options);
        try
        {
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            HttpClientTagWriter.ApplyResponseTags(activity, response);
            return response;
        }
        catch (Exception ex)
        {
            activity.SetStatus(ActivityStatusCode.Error, ex.Message);
            activity.AddEvent(new ActivityEvent("exception", tags: new ActivityTagsCollection
            {
                { "exception.type", ex.GetType().FullName },
                { "exception.message", ex.Message },
                { "exception.escaped", true }
            }));
            throw;
        }
        finally
        {
            if (!activity.Source.Name.Equals(options.ActivitySourceName, StringComparison.Ordinal))
            {
                CollectAdopted(activity);
            }
        }
    }

    private void CollectAdopted(Activity activity)
    {
        if (_mapper is null || _collector is null || _redactor is null || ReentrancyGuard.IsActive)
        {
            return;
        }

        using (ReentrancyGuard.Enter())
        {
            var span = _mapper.Map(activity);
            foreach (var enricher in _enrichers)
            {
                enricher.Enrich(span, activity);
            }

            _ = _collector.CollectAsync(_redactor.Redact(span));
        }
    }
}
