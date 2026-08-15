using System.Reflection;
using AlgoriaCore.TraceProfiler.Abstractions;

namespace AlgoriaCore.TraceProfiler.Autofac;

internal static class SpanNameFormatter
{
    public static string Format(Type implementationType, MethodInfo method, AutofacInstrumentationOptions options)
    {
        var format = string.IsNullOrWhiteSpace(options.SpanNameFormat)
            ? "{Namespace}.{Type}.{Method}"
            : options.SpanNameFormat;

        return format
            .Replace("{Namespace}", implementationType.Namespace ?? "", StringComparison.OrdinalIgnoreCase)
            .Replace("{FullType}", implementationType.FullName ?? implementationType.Name, StringComparison.OrdinalIgnoreCase)
            .Replace("{Type}", implementationType.Name, StringComparison.OrdinalIgnoreCase)
            .Replace("{Method}", method.Name, StringComparison.OrdinalIgnoreCase)
            .Trim('.');
    }
}
