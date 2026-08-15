using System.Diagnostics;
using AlgoriaCore.TraceProfiler.Abstractions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.AspNetCore;

public sealed class AlgoriaExceptionRecordingMiddleware
{
    private readonly RequestDelegate _next;

    public AlgoriaExceptionRecordingMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        ITraceStorage store,
        IOptions<TraceProfilerOptions> optionsAccessor)
    {
        var options = optionsAccessor.Value;
        try
        {
            await _next(context).ConfigureAwait(false);
            if (ShouldRecordUnsampledError(options, context.Response.StatusCode, exception: null))
            {
                await WriteSyntheticAsync(context, store, options, exception: null, context.RequestAborted)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            if (ShouldRecordUnsampledError(options, StatusCodes.Status500InternalServerError, ex))
            {
                await WriteSyntheticAsync(context, store, options, ex, context.RequestAborted)
                    .ConfigureAwait(false);
            }

            throw;
        }
    }

    private static bool ShouldRecordUnsampledError(
        TraceProfilerOptions options,
        int statusCode,
        Exception? exception)
    {
        if (!options.Enabled || !options.Sampling.AlwaysRecordErrors)
        {
            return false;
        }

        if (Activity.Current is { Recorded: true })
        {
            return false;
        }

        return exception is not null || statusCode >= 500;
    }

    private static async Task WriteSyntheticAsync(
        HttpContext context,
        ITraceStorage store,
        TraceProfilerOptions options,
        Exception? exception,
        CancellationToken cancellationToken)
    {
        if (TraceProfilerServiceCollectionExtensions.IsExcluded(
                context.Request.Path,
                options.Instrumentation.ExcludedPathPrefixes))
        {
            return;
        }

        var activity = Activity.Current;
        var traceId = activity is not null
            ? TraceId.FromActivity(activity.TraceId)
            : new TraceId(ActivityTraceId.CreateRandom().ToHexString());
        var spanId = activity is not null
            ? SpanId.FromActivity(activity.SpanId)
            : new SpanId(ActivitySpanId.CreateRandom().ToHexString());
        var now = DateTimeOffset.UtcNow;
        var name = $"{context.Request.Method} {context.Request.Path}";

        var span = new SpanRecord
        {
            TraceId = traceId,
            SpanId = spanId,
            Name = name,
            Kind = SpanKind.Server,
            StartTime = now,
            EndTime = now,
            Duration = TimeSpan.Zero,
            Status = SpanStatus.Error,
            StatusMessage = exception?.Message ?? $"HTTP {context.Response.StatusCode}",
            Tags =
            [
                new TraceTag { Key = "service.name", Value = options.ServiceName },
                new TraceTag { Key = "http.request.method", Value = context.Request.Method },
                new TraceTag { Key = "url.path", Value = context.Request.Path.Value },
                new TraceTag { Key = "http.response.status_code", Value = context.Response.StatusCode }
            ],
            Exception = exception is null
                ? null
                : new TraceException
                {
                    Type = exception.GetType().FullName ?? "Exception",
                    Message = exception.Message,
                    StackTrace = exception.StackTrace,
                    Escaped = true
                }
        };

        await store.AppendSpanAsync(span, cancellationToken).ConfigureAwait(false);
        await store.UpsertTraceAsync(new TraceRecord
        {
            TraceId = traceId,
            RootSpanId = spanId,
            ServiceName = options.ServiceName,
            RootName = name,
            StartTime = now,
            EndTime = now,
            Duration = TimeSpan.Zero,
            Status = SpanStatus.Error,
            SpanCount = 1,
            ErrorCount = 1
        }, cancellationToken).ConfigureAwait(false);
    }
}
