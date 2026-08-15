using System.Runtime.CompilerServices;
using AlgoriaCore.TraceProfiler.Abstractions;
using Microsoft.AspNetCore.Http;

namespace AlgoriaCore.TraceProfiler.AspNetCore;

internal static class HttpPathFilter
{
    private static readonly ConditionalWeakTable<TraceProfilerOptions, CachedPaths> Cache = new();

    public static bool ShouldInstrument(PathString path, TraceProfilerOptions options)
    {
        var value = path.HasValue ? path.Value! : "/";
        var cached = Cache.GetValue(options, static source => new CachedPaths(source));
        if (cached.Included.Length > 0 && !MatchesAny(value, cached.Included))
        {
            return false;
        }

        return !MatchesAny(value, cached.Excluded);
    }

    public static IEnumerable<string> Excluded(TraceProfilerOptions options) =>
        Cache.GetValue(options, static source => new CachedPaths(source)).Excluded;

    private static bool MatchesAny(string path, string[] prefixes)
    {
        for (var i = 0; i < prefixes.Length; i++)
        {
            if (path.StartsWith(prefixes[i], StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private sealed class CachedPaths
    {
        public CachedPaths(TraceProfilerOptions options)
        {
            Included = Distinct(options.IncludedPaths, options.Instrumentation.IncludedPaths);
            Excluded = Distinct(
                options.ExcludedPaths,
                options.Instrumentation.ExcludedPaths,
                options.Instrumentation.ExcludedPathPrefixes);
        }

        public string[] Included { get; }
        public string[] Excluded { get; }

        private static string[] Distinct(params IEnumerable<string>[] sets) =>
            sets.SelectMany(set => set)
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
    }
}
