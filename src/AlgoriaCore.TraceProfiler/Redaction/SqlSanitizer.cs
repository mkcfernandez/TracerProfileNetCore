using System.Text;
using System.Text.RegularExpressions;
using AlgoriaCore.TraceProfiler.Abstractions;

namespace AlgoriaCore.TraceProfiler.Redaction;

public static partial class SqlSanitizer
{
    public static string Sanitize(string? sql, TraceProfilerOptions options)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            return sql ?? "";
        }

        var redacted = options.Redaction.RedactedValue;
        var text = ReplaceStringLiterals(sql, "?");
        text = HexLiteralRegex().Replace(text, "0x?");
        text = RedactSensitiveAssignments(text, options, redacted);
        return Truncate(text, EffectiveMaxLength(options));
    }

    public static string Fingerprint(string? sql, TraceProfilerOptions options)
    {
        var sanitized = Sanitize(sql, options);
        sanitized = NumericLiteralRegex().Replace(sanitized, "?");
        return WhitespaceRegex().Replace(sanitized, " ").Trim();
    }

    public static int EffectiveMaxLength(TraceProfilerOptions options) =>
        Math.Max(32, Math.Max(options.Capture.MaxSqlLength, options.EntityFramework.MaxSqlLength));

    public static bool ShouldCaptureSql(TraceProfilerOptions options) =>
        options.Capture.CaptureSql && options.EntityFramework.CaptureSql;

    public static bool ShouldCaptureParameters(TraceProfilerOptions options) =>
        options.Capture.CaptureSqlParameters || options.EntityFramework.CaptureParameters;

    public static bool ShouldSanitize(TraceProfilerOptions options) =>
        options.Capture.SanitizeSql && options.EntityFramework.SanitizeSql;

    public static bool IsSensitiveName(string? name, TraceProfilerOptions options)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        return options.Redaction.DeniedKeyFragments.Any(fragment =>
            name.Contains(fragment, StringComparison.OrdinalIgnoreCase));
    }

    internal static string ReplaceStringLiterals(string sql, string replacement)
    {
        var builder = new StringBuilder(sql.Length);
        for (var i = 0; i < sql.Length; i++)
        {
            var current = sql[i];
            if (current == '\'' || (current is 'N' or 'n' && i + 1 < sql.Length && sql[i + 1] == '\''))
            {
                if (current is 'N' or 'n')
                {
                    i++;
                }

                i++;
                while (i < sql.Length)
                {
                    if (sql[i] == '\'')
                    {
                        if (i + 1 < sql.Length && sql[i + 1] == '\'')
                        {
                            i += 2;
                            continue;
                        }

                        break;
                    }

                    i++;
                }

                builder.Append(replacement);
                continue;
            }

            builder.Append(current);
        }

        return builder.ToString();
    }

    private static string RedactSensitiveAssignments(string sql, TraceProfilerOptions options, string redacted)
    {
        var result = sql;
        foreach (var fragment in options.Redaction.DeniedKeyFragments)
        {
            result = Regex.Replace(
                result,
                $@"(?i)\b{Regex.Escape(fragment)}\b\s*=\s*(?:'[^']*'|""[^""]*""|\S+)",
                $"{fragment}={redacted}",
                RegexOptions.CultureInvariant);
        }

        return result;
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max];

    [GeneratedRegex(@"\b0x[0-9a-fA-F]+\b", RegexOptions.CultureInvariant)]
    private static partial Regex HexLiteralRegex();

    [GeneratedRegex(@"\b\d+(?:\.\d+)?\b", RegexOptions.CultureInvariant)]
    private static partial Regex NumericLiteralRegex();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();
}
