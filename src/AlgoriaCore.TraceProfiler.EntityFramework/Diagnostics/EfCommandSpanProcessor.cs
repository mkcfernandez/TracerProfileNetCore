using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using AlgoriaCore.TraceProfiler;
using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Profiling;
using AlgoriaCore.TraceProfiler.Redaction;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.EntityFramework;

internal sealed class EfCommandSpanProcessor
{
    private readonly ITraceProfiler _profiler;
    private readonly IOptions<TraceProfilerOptions> _options;
    private readonly IDataRedactor _redactor;
    private readonly EfQueryCorrelation _correlation;
    private readonly ConcurrentDictionary<Guid, InFlight> _inflight = new();

    public EfCommandSpanProcessor(
        ITraceProfiler profiler,
        IOptions<TraceProfilerOptions> options,
        IDataRedactor redactor,
        EfQueryCorrelation correlation)
    {
        _profiler = profiler;
        _options = options;
        _redactor = redactor;
        _correlation = correlation;
    }

    public void OnExecuting(DbCommand command, CommandEventData eventData, bool requireMatchingActivity)
    {
        var options = _options.Value;
        if (!options.Enabled ||
            !options.Instrumentation.EntityFramework ||
            !options.EntityFramework.Enabled ||
            ReentrancyGuard.IsActive)
        {
            return;
        }

        if (requireMatchingActivity && !IsCurrentActivityFromThisProfiler(options))
        {
            return;
        }

        if (EfActivityTagWriter.CanReuseExistingActivity(Activity.Current) &&
            _inflight.Values.Any(item => item.Scope.SpanId.Value == Activity.Current!.SpanId.ToHexString()))
        {
            return;
        }

        var system = EfActivityTagWriter.ResolveSystem(command.Connection);
        var operation = EfActivityTagWriter.ResolveOperation(command.CommandText, eventData.ExecuteMethod);
        var name = EfActivityTagWriter.BuildSpanName(system, operation);
        if (Activity.Current is { } current &&
            (current.OperationName.Equals(name, StringComparison.Ordinal) ||
             current.DisplayName.Equals(name, StringComparison.Ordinal)))
        {
            return;
        }

        if (_inflight.ContainsKey(eventData.CommandId))
        {
            return;
        }

        var scope = _profiler.StartClientSpan(name);
        if (!_inflight.TryAdd(eventData.CommandId, new InFlight(scope)))
        {
            if (Activity.Current is { } extra)
            {
                extra.SetCustomProperty(TraceProfiler.SuppressActivityProperty, true);
            }

            scope.Dispose();
            return;
        }

        if (scope.IsSampled)
        {
            EfActivityTagWriter.ApplyExecutingTags(scope, command, eventData, options, _redactor);
        }
    }

    public void OnExecuted(CommandExecutedEventData eventData)
    {
        Complete(eventData, eventData.Result, exception: null);
    }

    public void OnError(CommandErrorEventData eventData)
    {
        Complete(eventData, result: null, eventData.Exception);
    }

    private void Complete(CommandEndEventData eventData, object? result, Exception? exception)
    {
        if (!_inflight.TryRemove(eventData.CommandId, out var inflight))
        {
            return;
        }

        try
        {
            var options = _options.Value;
            if (inflight.Scope.IsSampled)
            {
                var fingerprint = SqlSanitizer.Fingerprint(eventData.Command.CommandText, options);
                var traceId = inflight.Scope.TraceId.Value;
                var snapshot = _correlation.OnQuery(traceId, fingerprint, options.EntityFramework.NPlusOneThreshold);
                EfActivityTagWriter.ApplyResultTags(inflight.Scope, eventData, result, snapshot, options);
                if (exception is not null)
                {
                    inflight.Scope.RecordException(exception);
                }
            }
        }
        finally
        {
            inflight.Scope.Dispose();
        }
    }

    private bool IsCurrentActivityFromThisProfiler(TraceProfilerOptions options)
    {
        var current = Activity.Current;
        if (current is null)
        {
            return false;
        }

        return current.Source.Name.Equals(options.ActivitySourceName, StringComparison.Ordinal) ||
               current.Source.Name.StartsWith(options.ActivitySourceName, StringComparison.Ordinal);
    }

    private sealed record InFlight(ISpanScope Scope);
}
