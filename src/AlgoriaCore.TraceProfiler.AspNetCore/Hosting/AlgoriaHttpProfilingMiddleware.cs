using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Profiling;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.AspNetCore;

public sealed class AlgoriaHttpProfilingMiddleware
{
    private readonly RequestDelegate _next;

    public AlgoriaHttpProfilingMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        ITraceProfiler profiler,
        ITraceSampler sampler,
        ISpanMapper mapper,
        ITraceCollector collector,
        IDataRedactor redactor,
        IEnumerable<ITraceEnricher> enrichers,
        IOptions<TraceProfilerOptions> optionsAccessor)
    {
        var options = optionsAccessor.Value;
        if (!options.Enabled || !HttpPathFilter.ShouldInstrument(context.Request.Path, options))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        var existing = Activity.Current;
        if (HttpActivityTagWriter.CanReuseExistingActivity(existing))
        {
            await InvokeWithAdoptedActivityAsync(context, existing!, mapper, collector, redactor, enrichers, options)
                .ConfigureAwait(false);
            return;
        }

        var parent = ResolveParentContext(context, existing);
        if (!ShouldSample(context, parent, sampler))
        {
            await InvokeUnsampledAsync(context, collector, mapper, redactor, enrichers, options, parent)
                .ConfigureAwait(false);
            return;
        }

        await using var scope = profiler.StartServerSpan(HttpActivityTagWriter.BuildSpanName(context), parentContext: parent);
        if (!scope.IsSampled)
        {
            await InvokeUnsampledAsync(context, collector, mapper, redactor, enrichers, options, parent)
                .ConfigureAwait(false);
            return;
        }

        var activity = Activity.Current;
        if (activity is not null)
        {
            HttpActivityTagWriter.ApplyRequestTags(activity, context, options);
        }

        try
        {
            await _next(context).ConfigureAwait(false);
            if (Activity.Current is { } current)
            {
                HttpActivityTagWriter.ApplyResponseTags(current, context, options);
            }
        }
        catch (Exception ex)
        {
            scope.RecordException(ex);
            if (Activity.Current is { } current)
            {
                HttpActivityTagWriter.ApplyResponseTags(current, context, options);
            }

            throw;
        }
    }

    private async Task InvokeWithAdoptedActivityAsync(
        HttpContext context,
        Activity activity,
        ISpanMapper mapper,
        ITraceCollector collector,
        IDataRedactor redactor,
        IEnumerable<ITraceEnricher> enrichers,
        TraceProfilerOptions options)
    {
        HttpActivityTagWriter.ApplyRequestTags(activity, context, options);
        try
        {
            await _next(context).ConfigureAwait(false);
            HttpActivityTagWriter.ApplyResponseTags(activity, context, options);
        }
        catch (Exception ex)
        {
            HttpActivityTagWriter.RecordException(activity, ex);
            HttpActivityTagWriter.ApplyResponseTags(activity, context, options);
            throw;
        }
        finally
        {
            Collect(activity, mapper, enrichers, redactor, collector);
        }
    }

    private async Task InvokeUnsampledAsync(
        HttpContext context,
        ITraceCollector collector,
        ISpanMapper mapper,
        IDataRedactor redactor,
        IEnumerable<ITraceEnricher> enrichers,
        TraceProfilerOptions options,
        ActivityContext parent)
    {
        Activity? hold = null;
        if (Activity.Current is null)
        {
            hold = new Activity("algoria.unsampled");
            hold.SetIdFormat(ActivityIdFormat.W3C);
            if (parent != default)
            {
                hold.SetParentId(parent.TraceId, parent.SpanId, parent.TraceFlags);
            }

            hold.ActivityTraceFlags = ActivityTraceFlags.None;
            hold.Start();
        }

        try
        {
            await _next(context).ConfigureAwait(false);
            if (options.Sampling.AlwaysRecordErrors && context.Response.StatusCode >= 500)
            {
                await WriteSyntheticErrorAsync(context, collector, mapper, redactor, enrichers, options, exception: null)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            if (options.Sampling.AlwaysRecordErrors)
            {
                await WriteSyntheticErrorAsync(context, collector, mapper, redactor, enrichers, options, ex)
                    .ConfigureAwait(false);
            }

            throw;
        }
        finally
        {
            hold?.Dispose();
        }
    }

    private static ActivityContext ResolveParentContext(HttpContext context, Activity? current)
    {
        if (HttpActivityTagWriter.TryParseIncomingContext(context.Request, out var incoming))
        {
            return incoming;
        }

        if (current is not null)
        {
            return current.Context;
        }

        return new ActivityContext(ActivityTraceId.CreateRandom(), default, ActivityTraceFlags.None);
    }

    private static bool ShouldSample(HttpContext context, ActivityContext parent, ITraceSampler sampler) =>
        sampler.ShouldSample(new SamplingParameters(
            TraceId.FromActivity(parent.TraceId),
            HttpActivityTagWriter.BuildSpanName(context),
            SpanKind.Server,
            parent,
            context.Request.Path.Value,
            context.Request.Method)).Sampled;

    private static void Collect(
        Activity activity,
        ISpanMapper mapper,
        IEnumerable<ITraceEnricher> enrichers,
        IDataRedactor redactor,
        ITraceCollector collector)
    {
        if (ReentrancyGuard.IsActive)
        {
            return;
        }

        using (ReentrancyGuard.Enter())
        {
            var span = mapper.Map(activity);
            foreach (var enricher in enrichers)
            {
                enricher.Enrich(span, activity);
            }

            _ = collector.CollectAsync(redactor.Redact(span));
        }
    }

    private static async Task WriteSyntheticErrorAsync(
        HttpContext context,
        ITraceCollector collector,
        ISpanMapper mapper,
        IDataRedactor redactor,
        IEnumerable<ITraceEnricher> enrichers,
        TraceProfilerOptions options,
        Exception? exception)
    {
        using var source = new ActivitySource(TraceProfiler.ActivitySourceName + ".Synthetic");
        using var activity = new Activity(HttpActivityTagWriter.BuildSpanName(context));
        activity.SetIdFormat(ActivityIdFormat.W3C);
        activity.Start();
        HttpActivityTagWriter.ApplyRequestTags(activity, context, options);
        if (exception is not null)
        {
            HttpActivityTagWriter.RecordException(activity, exception);
        }

        HttpActivityTagWriter.ApplyResponseTags(activity, context, options);
        Collect(activity, mapper, enrichers, redactor, collector);
        activity.Stop();
        await Task.CompletedTask.ConfigureAwait(false);
    }
}
