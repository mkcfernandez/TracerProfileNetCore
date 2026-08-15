using System.Reflection;
using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler;

namespace AlgoriaCore.TraceProfiler.Autofac;

internal static class InvocationFilter
{
    private static readonly HashSet<string> ObjectMethods =
        new(StringComparer.Ordinal)
        {
            nameof(GetHashCode),
            nameof(Equals),
            nameof(ToString),
            nameof(GetType),
            nameof(MemberwiseClone)
        };

    public static bool ShouldInstrumentType(Type implementationType, TraceProfilerOptions options) =>
        options.Enabled &&
        options.Instrumentation.AutofacInterceptors &&
        options.Autofac.Enabled &&
        MatchesTypeFilter(implementationType, options);

    public static bool MatchesTypeFilter(Type implementationType, TraceProfilerOptions options)
    {
        var autofac = options.Autofac;
        if (IsInfrastructure(implementationType))
        {
            return false;
        }

        var ns = implementationType.Namespace ?? "";
        if (MatchesAny(ns, autofac.ExcludeNamespaces, prefix: true) ||
            MatchesAny(implementationType, autofac.ExcludeTypes))
        {
            return false;
        }

        if (autofac.IncludeNamespaces.Length > 0 && !MatchesAny(ns, autofac.IncludeNamespaces, prefix: true))
        {
            return false;
        }

        if (MatchesAny(implementationType, autofac.IncludeTypes))
        {
            return true;
        }

        return HasInstrumentedSuffix(implementationType, options);
    }

    public static bool ShouldInstrumentMethod(Type implementationType, MethodInfo method, TraceProfilerOptions options)
    {
        if (!options.Enabled ||
            !options.Instrumentation.AutofacInterceptors ||
            !options.Autofac.Enabled)
        {
            return false;
        }

        var autofac = options.Autofac;
        var ns = implementationType.Namespace ?? "";
        if (MatchesAny(ns, autofac.ExcludeNamespaces, prefix: true) ||
            MatchesAny(implementationType, autofac.ExcludeTypes))
        {
            return false;
        }

        if (method.IsSpecialName ||
            method.IsConstructor ||
            ObjectMethods.Contains(method.Name) ||
            method.Name is "Dispose" or "DisposeAsync" or "Finalize")
        {
            return false;
        }

        var qualified = $"{implementationType.Name}.{method.Name}";
        if (MatchesAny(method.Name, autofac.ExcludeMethods) ||
            MatchesAny(qualified, autofac.ExcludeMethods))
        {
            return false;
        }

        if (autofac.IncludeMethods.Length == 0)
        {
            return true;
        }

        return MatchesAny(method.Name, autofac.IncludeMethods) ||
               MatchesAny(qualified, autofac.IncludeMethods);
    }

    public static bool HasInstrumentedSuffix(Type type, TraceProfilerOptions options)
    {
        var suffixes = options.Autofac.TypeNameSuffixes.Length > 0
            ? options.Autofac.TypeNameSuffixes
            : options.Instrumentation.InterceptTypeNameSuffixes;

        return suffixes.Any(suffix =>
            !string.IsNullOrWhiteSpace(suffix) &&
            type.Name.EndsWith(suffix, StringComparison.Ordinal));
    }

    public static bool IsInfrastructure(Type type)
    {
        var ns = type.Namespace ?? "";
        if (ns.StartsWith("System", StringComparison.Ordinal) ||
            ns.StartsWith("Microsoft", StringComparison.Ordinal) ||
            ns.StartsWith("Autofac", StringComparison.Ordinal) ||
            ns.StartsWith("Castle", StringComparison.Ordinal))
        {
            return true;
        }

        var assembly = type.Assembly;
        return assembly == typeof(ITraceProfiler).Assembly ||
               assembly == typeof(TraceProfiler).Assembly ||
               assembly == typeof(ProfilingInterceptor).Assembly;
    }

    private static bool MatchesAny(Type type, string[] patterns) =>
        patterns.Any(pattern =>
            MatchesPattern(type.Name, pattern) ||
            MatchesPattern(type.FullName ?? type.Name, pattern));

    private static bool MatchesAny(string value, string[] patterns, bool prefix = false) =>
        patterns.Any(pattern =>
            prefix && value.StartsWith(pattern, StringComparison.OrdinalIgnoreCase) ||
            MatchesPattern(value, pattern));

    internal static bool MatchesPattern(string value, string pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return false;
        }

        if (pattern.Equals(value, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!pattern.Contains('*', StringComparison.Ordinal))
        {
            return false;
        }

        var parts = pattern.Split('*', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return true;
        }

        var start = 0;
        if (!pattern.StartsWith('*') && !value.StartsWith(parts[0], StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        foreach (var part in parts)
        {
            var index = value.IndexOf(part, start, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return false;
            }

            start = index + part.Length;
        }

        return pattern.EndsWith('*') || start == value.Length;
    }
}
