using System.Data.Common;
using System.Diagnostics;
using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Redaction;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AlgoriaCore.TraceProfiler.EntityFramework;

internal static class EfActivityTagWriter
{
    public static bool CanReuseExistingActivity(Activity? activity) =>
        activity is { Recorded: true } &&
        (activity.Source.Name.Contains("EntityFrameworkCore", StringComparison.OrdinalIgnoreCase) ||
         activity.OperationName.Contains("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase));

    public static string BuildSpanName(string system, string operation) => $"{system} {operation}";

    public static string ResolveOperation(string? commandText, DbCommandMethod method)
    {
        var keyword = FirstKeyword(commandText);
        if (keyword is not null)
        {
            return keyword;
        }

        return method switch
        {
            DbCommandMethod.ExecuteNonQuery => "NONQUERY",
            DbCommandMethod.ExecuteScalar => "SCALAR",
            _ => "QUERY"
        };
    }

    public static string ResolveSystem(DbConnection? connection)
    {
        var typeName = connection?.GetType().Name ?? "";
        if (typeName.Contains("Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            return "sqlite";
        }

        if (typeName.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) ||
            typeName.Contains("Postgres", StringComparison.OrdinalIgnoreCase))
        {
            return "postgresql";
        }

        if (typeName.Contains("MySql", StringComparison.OrdinalIgnoreCase))
        {
            return "mysql";
        }

        if (typeName.Contains("SqlConnection", StringComparison.OrdinalIgnoreCase) ||
            typeName.Contains("SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            return "mssql";
        }

        return "other_sql";
    }

    public static void ApplyExecutingTags(
        ISpanScope scope,
        DbCommand command,
        CommandEventData eventData,
        TraceProfilerOptions options,
        IDataRedactor redactor)
    {
        var connection = command.Connection;
        var system = ResolveSystem(connection);
        var operation = ResolveOperation(command.CommandText, eventData.ExecuteMethod);
        scope.SetTag("db.system", system);
        scope.SetTag("db.operation", operation);
        scope.SetTag("db.command_type", command.CommandType.ToString());
        scope.SetTag("db.command_method", eventData.ExecuteMethod.ToString());
        if (!string.IsNullOrWhiteSpace(connection?.Database))
        {
            scope.SetTag("db.namespace", connection.Database);
            scope.SetTag("db.name", connection.Database);
        }

        var dataSource = connection?.DataSource;
        if (string.IsNullOrWhiteSpace(dataSource) && system == "sqlite")
        {
            dataSource = ":memory:";
        }

        if (!string.IsNullOrWhiteSpace(dataSource))
        {
            scope.SetTag("server.address", dataSource);
        }

        if (eventData.CommandSource != CommandSource.Unknown)
        {
            scope.SetTag("db.ef.command_source", eventData.CommandSource.ToString());
        }

        if (SqlSanitizer.ShouldCaptureSql(options))
        {
            var sql = SqlSanitizer.ShouldSanitize(options)
                ? SqlSanitizer.Sanitize(command.CommandText, options)
                : TruncateSql(command.CommandText, options);
            var safe = redactor.RedactSql(sql);
            scope.SetTag("db.statement", safe);
            scope.SetTag("db.query.text", safe);
        }

        if (SqlSanitizer.ShouldCaptureParameters(options))
        {
            foreach (DbParameter parameter in command.Parameters)
            {
                var rawName = parameter.ParameterName ?? "p";
                var name = rawName.TrimStart('@', ':', '?');
                if (string.IsNullOrWhiteSpace(name))
                {
                    name = "p";
                }

                var key = $"db.query.parameter.{name}";
                var value = SqlSanitizer.IsSensitiveName(rawName, options) ||
                            SqlSanitizer.IsSensitiveName(name, options) ||
                            SqlSanitizer.IsSensitiveName(parameter.Value?.ToString(), options)
                    ? options.Redaction.RedactedValue
                    : redactor.RedactTag(name, parameter.Value?.ToString());
                scope.SetTag(key, value);
            }
        }
    }

    public static void ApplyResultTags(
        ISpanScope scope,
        CommandEndEventData eventData,
        object? result,
        QuerySnapshot snapshot,
        TraceProfilerOptions options)
    {
        var durationMs = eventData.Duration.TotalMilliseconds;
        scope.SetTag("db.query.sequence", snapshot.Sequence);
        scope.SetTag("db.query.fingerprint_count", snapshot.FingerprintCount);
        if (snapshot.MultipleQueries)
        {
            scope.SetTag("algoria.db.multiple_queries", true);
        }

        if (snapshot.PossibleNPlusOne)
        {
            scope.SetTag("algoria.db.n_plus_one", true);
        }

        var threshold = options.EntityFramework.SlowQueryThresholdMs;
        if (threshold >= 0 && durationMs >= threshold)
        {
            scope.SetTag("algoria.db.slow", true);
            scope.SetTag("algoria.db.slow_threshold_ms", threshold);
        }

        if (TryGetRowsAffected(result, out var rows))
        {
            scope.SetTag("db.response.returned_rows", rows);
        }

        if (eventData is CommandErrorEventData)
        {
            scope.SetStatus(SpanStatus.Error, "SQL error");
        }
        else
        {
            scope.SetStatus(SpanStatus.Ok);
        }
    }

    private static string TruncateSql(string sql, TraceProfilerOptions options)
    {
        var max = SqlSanitizer.EffectiveMaxLength(options);
        return sql.Length <= max ? sql : sql[..max];
    }

    private static bool TryGetRowsAffected(object? result, out int rows)
    {
        switch (result)
        {
            case int value when value >= 0:
                rows = value;
                return true;
            case DbDataReader reader:
                try
                {
                    rows = reader.RecordsAffected;
                    return rows >= 0;
                }
                catch (Exception)
                {
                    rows = 0;
                    return false;
                }
            default:
                rows = 0;
                return false;
        }
    }

    private static string? FirstKeyword(string? sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            return null;
        }

        var span = sql.AsSpan().Trim();
        while (span.StartsWith("--") || span.StartsWith("/*"))
        {
            break;
        }

        var end = 0;
        while (end < span.Length && char.IsLetter(span[end]))
        {
            end++;
        }

        return end == 0 ? null : span[..end].ToString().ToUpperInvariant();
    }
}
