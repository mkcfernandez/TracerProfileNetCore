using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Profiling;
using AlgoriaCore.TraceProfiler.Redaction;
using Castle.DynamicProxy;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Autofac;

public sealed class ProfilingInterceptor : IInterceptor
{
    private static readonly ConcurrentDictionary<Type, AsyncInvoker> AsyncHandlers = new();

    private readonly ITraceProfiler _profiler;
    private readonly IOptions<TraceProfilerOptions> _options;
    private readonly IDataRedactor _redactor;

    public ProfilingInterceptor(ITraceProfiler profiler)
        : this(profiler, Options.Create(new TraceProfilerOptions()), new DefaultDataRedactor(Options.Create(new TraceProfilerOptions())))
    {
    }

    public ProfilingInterceptor(
        ITraceProfiler profiler,
        IOptions<TraceProfilerOptions> options,
        IDataRedactor redactor)
    {
        _profiler = profiler;
        _options = options;
        _redactor = redactor;
    }

    public void Intercept(IInvocation invocation)
    {
        if (ReentrancyGuard.IsActive)
        {
            invocation.Proceed();
            return;
        }

        var options = _options.Value;
        var implementation = invocation.TargetType ?? invocation.Method.DeclaringType;
        var method = invocation.MethodInvocationTarget ?? invocation.Method;
        if (implementation is null ||
            !InvocationFilter.ShouldInstrumentMethod(implementation, method, options) ||
            !ShouldSampleLocally(options, method.Name))
        {
            invocation.Proceed();
            return;
        }

        var name = SpanNameFormatter.Format(implementation, method, options.Autofac);
        if (IsDuplicate(name))
        {
            invocation.Proceed();
            return;
        }

        var returnType = invocation.Method.ReturnType;
        if (returnType == typeof(Task))
        {
            invocation.ReturnValue = InterceptTask(invocation, name, implementation, method, options);
            return;
        }

        if (returnType == typeof(ValueTask))
        {
            invocation.ReturnValue = InterceptValueTask(invocation, name, implementation, method, options);
            return;
        }

        if (returnType.IsGenericType)
        {
            var definition = returnType.GetGenericTypeDefinition();
            if (definition == typeof(Task<>) || definition == typeof(ValueTask<>))
            {
                var handler = AsyncHandlers.GetOrAdd(returnType, CreateAsyncInvoker);
                invocation.ReturnValue = handler.Invoke(this, invocation, OpenScope(name, implementation, method, options));
                return;
            }
        }

        InterceptSynchronous(invocation, name, implementation, method, options);
    }

    private void InterceptSynchronous(
        IInvocation invocation,
        string name,
        Type implementation,
        MethodInfo method,
        TraceProfilerOptions options)
    {
        var started = Stopwatch.GetTimestamp();
        using var scope = OpenScope(name, implementation, method, options);
        if (!scope.IsSampled)
        {
            invocation.Proceed();
            return;
        }

        try
        {
            InvocationTagWriter.ApplyArguments(scope, method, invocation.Arguments, options, _redactor);
            invocation.Proceed();
            InvocationTagWriter.ApplyReturnValue(scope, invocation.ReturnValue, options, _redactor);
            scope.SetStatus(SpanStatus.Ok);
            SuppressIfTooFast(started, options, hadError: false);
        }
        catch (Exception ex)
        {
            scope.RecordException(ex);
            throw;
        }
    }

    private async Task InterceptTask(
        IInvocation invocation,
        string name,
        Type implementation,
        MethodInfo method,
        TraceProfilerOptions options)
    {
        var started = Stopwatch.GetTimestamp();
        await using var scope = OpenScope(name, implementation, method, options);
        if (!scope.IsSampled)
        {
            invocation.Proceed();
            if (invocation.ReturnValue is Task pending)
            {
                await pending.ConfigureAwait(false);
            }

            return;
        }

        try
        {
            InvocationTagWriter.ApplyArguments(scope, method, invocation.Arguments, options, _redactor);
            invocation.Proceed();
            if (invocation.ReturnValue is Task task)
            {
                await task.ConfigureAwait(false);
            }

            scope.SetStatus(SpanStatus.Ok);
            SuppressIfTooFast(started, options, hadError: false);
        }
        catch (Exception ex)
        {
            scope.RecordException(ex);
            throw;
        }
    }

    private async Task<T> InterceptTaskOfT<T>(IInvocation invocation, ISpanScope scope)
    {
        var options = _options.Value;
        var started = Stopwatch.GetTimestamp();
        var method = invocation.MethodInvocationTarget ?? invocation.Method;
        try
        {
            if (!scope.IsSampled)
            {
                invocation.Proceed();
                return invocation.ReturnValue is Task<T> unsampled
                    ? await unsampled.ConfigureAwait(false)
                    : default!;
            }

            InvocationTagWriter.ApplyArguments(scope, method, invocation.Arguments, options, _redactor);
            invocation.Proceed();
            var result = invocation.ReturnValue is Task<T> task
                ? await task.ConfigureAwait(false)
                : default!;
            InvocationTagWriter.ApplyReturnValue(scope, result, options, _redactor);
            scope.SetStatus(SpanStatus.Ok);
            SuppressIfTooFast(started, options, hadError: false);
            return result;
        }
        catch (Exception ex)
        {
            scope.RecordException(ex);
            throw;
        }
        finally
        {
            await scope.DisposeAsync().ConfigureAwait(false);
        }
    }

    private ValueTask InterceptValueTask(
        IInvocation invocation,
        string name,
        Type implementation,
        MethodInfo method,
        TraceProfilerOptions options)
    {
        var started = Stopwatch.GetTimestamp();
        var scope = OpenScope(name, implementation, method, options);
        if (!scope.IsSampled)
        {
            scope.Dispose();
            invocation.Proceed();
            return invocation.ReturnValue is ValueTask valueTask ? valueTask : default;
        }

        try
        {
            InvocationTagWriter.ApplyArguments(scope, method, invocation.Arguments, options, _redactor);
            invocation.Proceed();
            var pending = invocation.ReturnValue is ValueTask valueTask ? valueTask : default;
            if (pending.IsCompleted)
            {
                pending.GetAwaiter().GetResult();
                scope.SetStatus(SpanStatus.Ok);
                SuppressIfTooFast(started, options, hadError: false);
                scope.Dispose();
                return pending;
            }

            return AwaitValueTask(pending, scope, started, options);
        }
        catch (Exception ex)
        {
            scope.RecordException(ex);
            scope.Dispose();
            throw;
        }
    }

    private async ValueTask AwaitValueTask(
        ValueTask pending,
        ISpanScope scope,
        long started,
        TraceProfilerOptions options)
    {
        try
        {
            await pending.ConfigureAwait(false);
            scope.SetStatus(SpanStatus.Ok);
            SuppressIfTooFast(started, options, hadError: false);
        }
        catch (Exception ex)
        {
            scope.RecordException(ex);
            throw;
        }
        finally
        {
            await scope.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async ValueTask<T> InterceptValueTaskOfT<T>(IInvocation invocation, ISpanScope scope)
    {
        var options = _options.Value;
        var started = Stopwatch.GetTimestamp();
        var method = invocation.MethodInvocationTarget ?? invocation.Method;
        try
        {
            if (!scope.IsSampled)
            {
                invocation.Proceed();
                return invocation.ReturnValue is ValueTask<T> unsampled
                    ? await unsampled.ConfigureAwait(false)
                    : default!;
            }

            InvocationTagWriter.ApplyArguments(scope, method, invocation.Arguments, options, _redactor);
            invocation.Proceed();
            var pending = invocation.ReturnValue is ValueTask<T> valueTask ? valueTask : default;
            var result = pending.IsCompleted
                ? pending.GetAwaiter().GetResult()
                : await pending.ConfigureAwait(false);
            InvocationTagWriter.ApplyReturnValue(scope, result, options, _redactor);
            scope.SetStatus(SpanStatus.Ok);
            SuppressIfTooFast(started, options, hadError: false);
            return result;
        }
        catch (Exception ex)
        {
            scope.RecordException(ex);
            throw;
        }
        finally
        {
            await scope.DisposeAsync().ConfigureAwait(false);
        }
    }

    private ISpanScope OpenScope(string name, Type implementation, MethodInfo method, TraceProfilerOptions options)
    {
        var scope = _profiler.StartInternalSpan(name);
        if (scope.IsSampled)
        {
            InvocationTagWriter.ApplyTypeTags(scope, implementation, method);
        }

        return scope;
    }

    private static bool ShouldSampleLocally(TraceProfilerOptions options, string methodName)
    {
        var sampling = options.Autofac.Sampling;
        if (sampling is null or SamplingStrategy.Always or SamplingStrategy.RuleBased)
        {
            return true;
        }

        if (sampling == SamplingStrategy.Never)
        {
            return false;
        }

        var probability = options.Autofac.SamplingProbability;
        if (probability >= 1)
        {
            return true;
        }

        if (probability <= 0)
        {
            return false;
        }

        var seed = Activity.Current?.TraceId.ToHexString() ?? methodName;
        var hash = (uint)HashCode.Combine(seed, methodName);
        return hash / (double)uint.MaxValue < probability;
    }

    private static bool IsDuplicate(string name)
    {
        var current = Activity.Current;
        return current is not null &&
               (current.OperationName.Equals(name, StringComparison.Ordinal) ||
                current.DisplayName.Equals(name, StringComparison.Ordinal));
    }

    private static void SuppressIfTooFast(long started, TraceProfilerOptions options, bool hadError)
    {
        var minimum = options.Autofac.MinimumDurationMs;
        if (hadError || minimum <= 0)
        {
            return;
        }

        var elapsed = Stopwatch.GetElapsedTime(started);
        if (elapsed.TotalMilliseconds < minimum && Activity.Current is { } activity)
        {
            activity.SetCustomProperty(TraceProfiler.SuppressActivityProperty, true);
        }
    }

    private static AsyncInvoker CreateAsyncInvoker(Type returnType)
    {
        var resultType = returnType.GenericTypeArguments[0];
        var invokerType = returnType.GetGenericTypeDefinition() == typeof(Task<>)
            ? typeof(TaskInvoker<>).MakeGenericType(resultType)
            : typeof(ValueTaskInvoker<>).MakeGenericType(resultType);
        return (AsyncInvoker)Activator.CreateInstance(invokerType)!;
    }

    private abstract class AsyncInvoker
    {
        public abstract object Invoke(ProfilingInterceptor interceptor, IInvocation invocation, ISpanScope scope);
    }

    private sealed class TaskInvoker<T> : AsyncInvoker
    {
        public override object Invoke(ProfilingInterceptor interceptor, IInvocation invocation, ISpanScope scope) =>
            interceptor.InterceptTaskOfT<T>(invocation, scope);
    }

    private sealed class ValueTaskInvoker<T> : AsyncInvoker
    {
        public override object Invoke(ProfilingInterceptor interceptor, IInvocation invocation, ISpanScope scope) =>
            interceptor.InterceptValueTaskOfT<T>(invocation, scope);
    }
}
