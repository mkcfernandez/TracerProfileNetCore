using AlgoriaCore.TraceProfiler.Abstractions;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Redaction;

public sealed class DefaultDataRedactor : IDataRedactor
{
    private static readonly string[] SqlKeys = ["db.statement", "db.query.text"];
    private static readonly string[] SqlParameterPrefixes = ["db.query.parameter", "db.parameter"];
    private static readonly string[] HeaderPrefixes = ["http.request.header", "http.response.header"];

    private readonly TraceProfilerOptions _options;

    public DefaultDataRedactor(IOptions<TraceProfilerOptions> options)
    {
        _options = options.Value;
    }

    public SpanRecord Redact(SpanRecord span)
    {
        var tags = new List<TraceTag>(span.Tags.Count);
        foreach (var tag in span.Tags)
        {
            if (!ShouldKeepTag(tag.Key))
            {
                continue;
            }

            tags.Add(new TraceTag { Key = tag.Key, Value = RedactTag(tag.Key, tag.Value) });
        }

        var exception = span.Exception;
        if (exception is not null)
        {
            exception = new TraceException
            {
                Type = exception.Type,
                Message = Truncate(RedactIfSensitive(exception.Message)?.ToString())?.ToString() ?? "",
                StackTrace = Truncate(exception.StackTrace, 4000)?.ToString(),
                Escaped = exception.Escaped
            };
        }

        return span.WithTags(tags).WithException(exception);
    }

    public object? RedactTag(string key, object? value)
    {
        if (IsDenied(key))
        {
            return _options.Redaction.RedactedValue;
        }

        if (IsSqlKey(key))
        {
            return RedactSql(value?.ToString());
        }

        return Truncate(value);
    }

    public string? RedactSql(string? commandText)
    {
        if (string.IsNullOrWhiteSpace(commandText))
        {
            return commandText;
        }

        return SqlSanitizer.ShouldSanitize(_options)
            ? SqlSanitizer.Sanitize(commandText, _options)
            : Truncate(commandText, SqlSanitizer.EffectiveMaxLength(_options))?.ToString();
    }

    private bool ShouldKeepTag(string key)
    {
        if (!SqlSanitizer.ShouldCaptureSql(_options) && IsSqlKey(key))
        {
            return false;
        }

        if (!SqlSanitizer.ShouldCaptureParameters(_options) && IsSqlParameter(key))
        {
            return false;
        }

        if (!_options.CaptureHeaders && !_options.Capture.CaptureHeaders && !_options.Capture.CaptureHttpHeaders && IsHeader(key))
        {
            return false;
        }

        return true;
    }

    private bool IsDenied(string key) =>
        _options.Redaction.DeniedKeyFragments.Any(fragment =>
            key.Contains(fragment, StringComparison.OrdinalIgnoreCase));

    private object? RedactIfSensitive(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        return _options.Redaction.DeniedKeyFragments.Any(fragment =>
            value.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            ? _options.Redaction.RedactedValue
            : value;
    }

    private object? Truncate(object? value, int? max = null)
    {
        if (value is not string text)
        {
            return value;
        }

        var limit = max ?? _options.Capture.MaxTagValueLength;
        return text.Length <= limit ? text : text[..limit];
    }

    private static bool IsSqlKey(string key) =>
        SqlKeys.Any(item => key.Equals(item, StringComparison.OrdinalIgnoreCase));

    private static bool IsSqlParameter(string key) =>
        SqlParameterPrefixes.Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static bool IsHeader(string key) =>
        HeaderPrefixes.Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
}
