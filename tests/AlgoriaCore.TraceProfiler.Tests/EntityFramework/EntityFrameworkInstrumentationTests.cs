using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.EntityFramework;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AlgoriaCore.TraceProfiler.Tests.EntityFramework;

public sealed class EntityFrameworkInstrumentationTests
{
    [Fact]
    public async Task Query_creates_client_span_under_current_trace()
    {
        await using var host = await EfTestHost.CreateAsync();
        TraceId traceId;
        SpanId parentId;
        using (var parent = host.Harness.Profiler.StartInternalSpan("Orders.OrderRepository.GetAsync"))
        {
            traceId = parent.TraceId;
            parentId = parent.SpanId;
            _ = await host.Db.Orders.AsNoTracking().SingleAsync(order => order.Id == 1);
        }

        await host.FlushAsync();
        var spans = await host.Storage.GetSpansAsync(traceId);
        var sql = spans.Single(span => span.Kind == SpanKind.Client);
        Assert.Equal(traceId, sql.TraceId);
        Assert.Equal(parentId, sql.ParentSpanId);
        Assert.Equal(32, sql.TraceId.Value.Length);
        Assert.Equal(16, sql.SpanId.Value.Length);
        Assert.Equal("sqlite", Tag(sql, "db.system"));
        Assert.Equal("SELECT", Tag(sql, "db.operation"));
        Assert.NotNull(Tag(sql, "db.command_type"));
        Assert.NotNull(Tag(sql, "server.address"));
        Assert.True(sql.Duration >= TimeSpan.Zero);
        Assert.Equal(SpanStatus.Ok, sql.Status);
    }

    [Fact]
    public async Task Hierarchy_is_http_manager_repository_sql()
    {
        await using var host = await EfTestHost.CreateAsync();
        TraceId traceId;
        using (var http = host.Harness.Profiler.StartServerSpan("GET /api/orders/1"))
        {
            traceId = http.TraceId;
            using (host.Harness.Profiler.StartInternalSpan("Orders.OrderManager.GetAsync"))
            using (host.Harness.Profiler.StartInternalSpan("Orders.OrderRepository.GetAsync"))
            {
                _ = await host.Db.Orders.AsNoTracking().SingleAsync(order => order.Id == 1);
            }
        }

        await host.FlushAsync();
        var spans = (await host.Storage.GetSpansAsync(traceId)).ToList();
        var httpSpan = spans.Single(span => span.Name.StartsWith("GET", StringComparison.Ordinal));
        var manager = spans.Single(span => span.Name.Contains("OrderManager", StringComparison.Ordinal));
        var repository = spans.Single(span => span.Name.Contains("OrderRepository", StringComparison.Ordinal));
        var sql = spans.Single(span => span.Kind == SpanKind.Client);

        Assert.Equal(httpSpan.SpanId, manager.ParentSpanId);
        Assert.Equal(manager.SpanId, repository.ParentSpanId);
        Assert.Equal(repository.SpanId, sql.ParentSpanId);
        Assert.All(spans, span => Assert.Equal(traceId, span.TraceId));
    }

    [Fact]
    public async Task Sql_is_captured_sanitized_and_parameters_are_off_by_default()
    {
        await using var host = await EfTestHost.CreateAsync();
        TraceId traceId;
        using (var parent = host.Harness.Profiler.StartInternalSpan("repo"))
        {
            traceId = parent.TraceId;
            _ = await host.Db.Orders.AsNoTracking()
                .Where(order => order.Customer == "Ada Lovelace")
                .ToListAsync();
        }

        await host.FlushAsync();
        var sql = (await host.Storage.GetSpansAsync(traceId)).Single(span => span.Kind == SpanKind.Client);
        Assert.NotNull(Tag(sql, "db.statement"));
        Assert.DoesNotContain("Ada Lovelace", Tag(sql, "db.statement"));
        Assert.DoesNotContain(sql.Tags, tag => tag.Key.StartsWith("db.query.parameter", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CaptureSql_false_does_not_store_statement()
    {
        await using var host = await EfTestHost.CreateAsync(options =>
        {
            options.Capture.CaptureSql = false;
            options.EntityFramework.CaptureSql = false;
        });
        TraceId traceId;
        using (var parent = host.Harness.Profiler.StartInternalSpan("repo"))
        {
            traceId = parent.TraceId;
            _ = await host.Db.Orders.AsNoTracking().ToListAsync();
        }

        await host.FlushAsync();
        var sql = (await host.Storage.GetSpansAsync(traceId)).Single(span => span.Kind == SpanKind.Client);
        Assert.Null(Tag(sql, "db.statement"));
    }

    [Fact]
    public async Task Sensitive_parameters_are_redacted_when_capture_is_enabled()
    {
        await using var host = await EfTestHost.CreateAsync(options =>
        {
            options.EntityFramework.CaptureParameters = true;
            options.Capture.CaptureSqlParameters = true;
            options.EntityFramework.SanitizeSql = false;
            options.Capture.SanitizeSql = false;
        });
        TraceId traceId;
        using (var parent = host.Harness.Profiler.StartInternalSpan("repo"))
        {
            traceId = parent.TraceId;
            var password = new SqliteParameter("@password", "super-secret");
            await host.Db.Database.ExecuteSqlRawAsync("SELECT 1 WHERE @password = @password", password);
        }

        await host.FlushAsync();
        var sql = (await host.Storage.GetSpansAsync(traceId)).Single(span => span.Kind == SpanKind.Client);
        Assert.Contains(sql.Tags, tag =>
            tag.Key.Contains("password", StringComparison.OrdinalIgnoreCase) &&
            tag.Value?.ToString() == host.Harness.Options.Redaction.RedactedValue);
        Assert.DoesNotContain(sql.Tags, tag => tag.Value?.ToString()?.Contains("super-secret") == true);
    }

    [Fact]
    public async Task Slow_query_is_marked_when_threshold_is_zero()
    {
        await using var host = await EfTestHost.CreateAsync(options =>
            options.EntityFramework.SlowQueryThresholdMs = 0);
        TraceId traceId;
        using (var parent = host.Harness.Profiler.StartInternalSpan("repo"))
        {
            traceId = parent.TraceId;
            _ = await host.Db.Orders.AsNoTracking().ToListAsync();
        }

        await host.FlushAsync();
        var sql = (await host.Storage.GetSpansAsync(traceId)).Single(span => span.Kind == SpanKind.Client);
        Assert.Equal("true", Tag(sql, "algoria.db.slow")?.ToLowerInvariant());
        Assert.Equal("0", Tag(sql, "algoria.db.slow_threshold_ms"));
    }

    [Fact]
    public async Task Multiple_queries_and_n_plus_one_are_detected()
    {
        await using var host = await EfTestHost.CreateAsync(options =>
            options.EntityFramework.NPlusOneThreshold = 4);
        TraceId traceId;
        using (var parent = host.Harness.Profiler.StartInternalSpan("repo"))
        {
            traceId = parent.TraceId;
            for (var id = 1; id <= 5; id++)
            {
                _ = await host.Db.Orders.AsNoTracking().FirstOrDefaultAsync(order => order.Id == id);
            }
        }

        await host.FlushAsync();
        var sqlSpans = (await host.Storage.GetSpansAsync(traceId))
            .Where(span => span.Kind == SpanKind.Client)
            .ToList();
        Assert.True(sqlSpans.Count >= 4);
        Assert.Contains(sqlSpans, span => Tag(span, "algoria.db.multiple_queries") is not null);
        Assert.Contains(sqlSpans, span => Tag(span, "algoria.db.n_plus_one") is not null);
    }

    [Fact]
    public async Task Sql_error_is_recorded()
    {
        await using var host = await EfTestHost.CreateAsync();
        TraceId traceId;
        using (var parent = host.Harness.Profiler.StartInternalSpan("repo"))
        {
            traceId = parent.TraceId;
            await Assert.ThrowsAsync<SqliteException>(() =>
                host.Db.Database.ExecuteSqlRawAsync("SELECT * FROM table_that_does_not_exist"));
        }

        await host.FlushAsync();
        var sql = (await host.Storage.GetSpansAsync(traceId)).Single(span => span.Kind == SpanKind.Client);
        Assert.Equal(SpanStatus.Error, sql.Status);
        Assert.NotNull(sql.Exception);
    }

    [Fact]
    public async Task Nonquery_captures_rows_affected()
    {
        await using var host = await EfTestHost.CreateAsync();
        TraceId traceId;
        using (var parent = host.Harness.Profiler.StartInternalSpan("repo"))
        {
            traceId = parent.TraceId;
            await host.Db.Database.ExecuteSqlRawAsync("UPDATE Orders SET Total = Total WHERE Id = 1");
        }

        await host.FlushAsync();
        var sql = (await host.Storage.GetSpansAsync(traceId)).Single(span => span.Kind == SpanKind.Client);
        Assert.Equal("1", Tag(sql, "db.response.returned_rows"));
        Assert.Equal("UPDATE", Tag(sql, "db.operation"));
    }

    [Fact]
    public async Task Does_not_create_duplicate_sql_spans_for_the_same_command()
    {
        await using var host = await EfTestHost.CreateAsync();
        using var subscriber = new EfCoreDiagnosticSubscriber(host.Processor);
        await subscriber.StartAsync(CancellationToken.None);

        TraceId traceId;
        using (var parent = host.Harness.Profiler.StartInternalSpan("repo"))
        {
            traceId = parent.TraceId;
            _ = await host.Db.Orders.AsNoTracking().CountAsync();
        }

        await subscriber.StopAsync(CancellationToken.None);
        await host.FlushAsync();
        var sqlSpans = (await host.Storage.GetSpansAsync(traceId))
            .Where(span => span.Kind == SpanKind.Client)
            .ToList();
        Assert.Single(sqlSpans);
    }

    private static string? Tag(SpanRecord span, string key) =>
        span.Tags.FirstOrDefault(tag => tag.Key == key)?.Value?.ToString();
}
