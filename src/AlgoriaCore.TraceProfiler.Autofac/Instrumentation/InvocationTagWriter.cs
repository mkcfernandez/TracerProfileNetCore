using System.Collections;
using System.Reflection;
using AlgoriaCore.TraceProfiler.Abstractions;

namespace AlgoriaCore.TraceProfiler.Autofac;

internal static class InvocationTagWriter
{
    private static readonly HashSet<Type> SkippedArgumentTypes =
    [
        typeof(CancellationToken),
        typeof(CancellationTokenSource),
        typeof(Stream),
        typeof(TextReader),
        typeof(TextWriter)
    ];

    public static void ApplyTypeTags(ISpanScope scope, Type implementationType, MethodInfo method)
    {
        scope.SetTag("code.namespace", implementationType.Namespace ?? "");
        scope.SetTag("code.function", method.Name);
        scope.SetTag("code.type", implementationType.FullName ?? implementationType.Name);
        if (implementationType.Name.EndsWith("Repository", StringComparison.Ordinal))
        {
            scope.SetTag("algoria.component", "repository");
        }
        else if (implementationType.Name.EndsWith("Manager", StringComparison.Ordinal))
        {
            scope.SetTag("algoria.component", "manager");
        }
        else if (implementationType.Name.EndsWith("Service", StringComparison.Ordinal))
        {
            scope.SetTag("algoria.component", "service");
        }
    }

    public static void ApplyArguments(
        ISpanScope scope,
        MethodInfo method,
        object?[] arguments,
        TraceProfilerOptions options,
        IDataRedactor redactor)
    {
        var autofac = options.Autofac;
        var mode = options.Capture.Arguments;
        if (!autofac.CaptureArguments && mode == ArgumentCaptureMode.Off)
        {
            return;
        }

        var parameters = method.GetParameters();
        for (var i = 0; i < parameters.Length && i < arguments.Length; i++)
        {
            var parameter = parameters[i];
            if (ShouldSkipArgument(parameter))
            {
                continue;
            }

            if (mode == ArgumentCaptureMode.AllowList &&
                !options.Capture.ArgumentAllowList.Contains(parameter.Name ?? "", StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var key = $"code.function.parameter.{parameter.Name}";
            if (mode == ArgumentCaptureMode.NamesOnly && !autofac.CaptureArguments)
            {
                scope.SetTag(key, parameter.ParameterType.Name);
                continue;
            }

            scope.SetTag(key, redactor.RedactTag(parameter.Name ?? key, FormatValue(arguments[i], options)));
        }
    }

    public static void ApplyReturnValue(
        ISpanScope scope,
        object? value,
        TraceProfilerOptions options,
        IDataRedactor redactor)
    {
        if (!options.Autofac.CaptureReturnValue)
        {
            return;
        }

        scope.SetTag("code.function.return", redactor.RedactTag("return", FormatValue(value, options)));
    }

    private static bool ShouldSkipArgument(ParameterInfo parameter)
    {
        var type = parameter.ParameterType;
        return SkippedArgumentTypes.Contains(type) ||
               typeof(Delegate).IsAssignableFrom(type) ||
               typeof(Stream).IsAssignableFrom(type);
    }

    private static object? FormatValue(object? value, TraceProfilerOptions options)
    {
        if (value is null)
        {
            return null;
        }

        if (value is string text)
        {
            return Truncate(text, options);
        }

        if (value.GetType().IsPrimitive || value is decimal or DateTime or DateTimeOffset or Guid or TimeSpan)
        {
            return value;
        }

        if (value is IEnumerable enumerable and not IEnumerable<char>)
        {
            var count = 0;
            foreach (var _ in enumerable)
            {
                count++;
                if (count > 8)
                {
                    break;
                }
            }

            return $"[{count}{(count > 8 ? "+" : "")}]";
        }

        return Truncate(value.ToString(), options);
    }

    private static string? Truncate(string? value, TraceProfilerOptions options)
    {
        if (value is null)
        {
            return null;
        }

        var max = Math.Max(32, options.Capture.MaxTagValueLength);
        return value.Length <= max ? value : value[..max];
    }
}
