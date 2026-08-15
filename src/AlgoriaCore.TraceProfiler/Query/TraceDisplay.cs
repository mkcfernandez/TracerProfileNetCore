using AlgoriaCore.TraceProfiler.Abstractions;

namespace AlgoriaCore.TraceProfiler.Query;

internal static class TraceDisplay
{
    private static readonly string[] Methods = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"];

    public static TraceSummary ToSummary(TraceRecord trace)
    {
        ParseRoute(trace.RootName, out var method, out var route);
        return new TraceSummary
        {
            TraceId = trace.TraceId.Value,
            RootName = trace.RootName,
            HttpMethod = method,
            Route = route,
            ServiceName = trace.ServiceName,
            StartTime = trace.StartTime,
            DurationMs = trace.Duration.TotalMilliseconds,
            Status = trace.Status,
            HasError = trace.Status == SpanStatus.Error || trace.ErrorCount > 0,
            SpanCount = trace.SpanCount,
            ErrorCount = trace.ErrorCount
        };
    }

    public static void ParseRoute(string rootName, out string? method, out string? route)
    {
        method = null;
        route = rootName;
        if (string.IsNullOrWhiteSpace(rootName))
        {
            return;
        }

        var space = rootName.IndexOf(' ');
        if (space <= 0)
        {
            return;
        }

        var candidate = rootName[..space];
        if (Methods.Any(item => item.Equals(candidate, StringComparison.OrdinalIgnoreCase)))
        {
            method = candidate.ToUpperInvariant();
            route = rootName[(space + 1)..];
        }
    }

    public static IReadOnlyList<SpanNode> BuildTree(IReadOnlyList<SpanRecord> spans)
    {
        var ids = spans.Select(span => span.SpanId.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var children = spans
            .Where(span => span.ParentSpanId is { } parent && ids.Contains(parent.Value))
            .ToLookup(span => span.ParentSpanId!.Value.Value, StringComparer.OrdinalIgnoreCase);
        var roots = spans
            .Where(span => span.ParentSpanId is null || !ids.Contains(span.ParentSpanId.Value.Value))
            .OrderBy(span => span.StartTime)
            .ToList();

        return roots.Select(root => BuildNode(root, children)).ToList();
    }

    private static SpanNode BuildNode(SpanRecord span, ILookup<string, SpanRecord> children) =>
        new()
        {
            Span = span,
            Children = children[span.SpanId.Value]
                .OrderBy(child => child.StartTime)
                .Select(child => BuildNode(child, children))
                .ToList()
        };

    public static bool IsSqlSpan(SpanRecord span) =>
        span.Tags.Any(tag =>
            tag.Key.Equals("db.statement", StringComparison.OrdinalIgnoreCase) ||
            tag.Key.Equals("db.system", StringComparison.OrdinalIgnoreCase));

    public static bool IsExternalHttpSpan(SpanRecord span) =>
        span.Kind == SpanKind.Client &&
        (span.Tags.Any(tag => tag.Key.Equals("http.request.method", StringComparison.OrdinalIgnoreCase)) ||
         span.Name.StartsWith("HTTP ", StringComparison.OrdinalIgnoreCase));

    public static string? Tag(SpanRecord span, string key) =>
        span.Tags.FirstOrDefault(tag => tag.Key.Equals(key, StringComparison.OrdinalIgnoreCase))?.Value?.ToString();

    public static SlowQuerySummary ToSlowQuery(SpanRecord span, int slowThresholdMs)
    {
        var duration = span.Duration.TotalMilliseconds;
        var parameters = span.Tags
            .Where(tag => tag.Key.StartsWith("db.query.parameter", StringComparison.OrdinalIgnoreCase))
            .ToList();
        return new SlowQuerySummary
        {
            TraceId = span.TraceId.Value,
            SpanId = span.SpanId.Value,
            Query = Tag(span, "db.statement") ?? Tag(span, "db.query.text") ?? span.Name,
            DurationMs = duration,
            Database = Tag(span, "db.name") ?? Tag(span, "db.namespace"),
            System = Tag(span, "db.system"),
            Slow = duration >= slowThresholdMs ||
                   string.Equals(Tag(span, "algoria.db.slow"), "true", StringComparison.OrdinalIgnoreCase),
            StartTime = span.StartTime,
            Parameters = parameters
        };
    }

    public static double Percentile(IReadOnlyList<double> sorted, double percentile)
    {
        if (sorted.Count == 0)
        {
            return 0;
        }

        if (sorted.Count == 1)
        {
            return sorted[0];
        }

        var index = (percentile / 100d) * (sorted.Count - 1);
        var low = (int)Math.Floor(index);
        var high = (int)Math.Ceiling(index);
        if (low == high)
        {
            return sorted[low];
        }

        var weight = index - low;
        return sorted[low] + (sorted[high] - sorted[low]) * weight;
    }
}
