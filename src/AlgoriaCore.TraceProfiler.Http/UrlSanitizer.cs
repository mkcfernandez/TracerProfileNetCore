using System.Text;
using AlgoriaCore.TraceProfiler.Abstractions;

namespace AlgoriaCore.TraceProfiler.Http;

public static class UrlSanitizer
{
    public static string Sanitize(Uri? uri, TraceProfilerOptions options)
    {
        if (uri is null)
        {
            return "";
        }

        var builder = new StringBuilder();
        builder.Append(uri.Scheme).Append("://").Append(uri.IdnHost);
        if (!uri.IsDefaultPort)
        {
            builder.Append(':').Append(uri.Port);
        }

        builder.Append(string.IsNullOrEmpty(uri.AbsolutePath) ? "/" : uri.AbsolutePath);
        if (ShouldCaptureQuery(options) && !string.IsNullOrEmpty(uri.Query))
        {
            builder.Append(SanitizeQuery(uri.Query, options));
        }

        return Truncate(builder.ToString(), options);
    }

    public static string SanitizeQuery(string query, TraceProfilerOptions options)
    {
        var text = query.StartsWith('?') ? query[1..] : query;
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        var builder = new StringBuilder().Append('?');
        var first = true;
        foreach (var pair in text.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(parts[0]);
            var value = parts.Length > 1 && !IsSensitiveQueryKey(key, options)
                ? parts[1]
                : options.Redaction.RedactedValue;
            if (!first)
            {
                builder.Append('&');
            }

            first = false;
            builder.Append(parts[0]).Append('=').Append(value);
        }

        return builder.ToString();
    }

    public static bool IsSensitiveQueryKey(string key, TraceProfilerOptions options)
    {
        if (options.Redaction.DeniedKeyFragments.Any(fragment =>
                key.Contains(fragment, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return options.Http.SensitiveQueryParameters.Any(parameter =>
            key.Equals(parameter, StringComparison.OrdinalIgnoreCase) ||
            key.Contains(parameter, StringComparison.OrdinalIgnoreCase));
    }

    public static bool ShouldCaptureQuery(TraceProfilerOptions options) =>
        options.Http.CaptureQueryString || options.CaptureQueryString || options.Capture.CaptureQueryString;

    private static string Truncate(string value, TraceProfilerOptions options)
    {
        var max = Math.Max(64, options.Capture.MaxTagValueLength * 4);
        return value.Length <= max ? value : value[..max];
    }
}
