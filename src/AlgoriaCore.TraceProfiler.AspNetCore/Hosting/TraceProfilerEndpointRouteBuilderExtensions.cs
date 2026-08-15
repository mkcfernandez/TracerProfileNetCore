using AlgoriaCore.TraceProfiler.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace AlgoriaCore.TraceProfiler.AspNetCore;

public static class TraceProfilerEndpointRouteBuilderExtensions
{
    public static IEndpointRouteBuilder MapAlgoriaTraceProfilerApi(this IEndpointRouteBuilder endpoints)
    {
        MapLegacyAlgoriaApi(endpoints);
        MapPublicApi(endpoints);
        return endpoints;
    }

    public static IEndpointRouteBuilder MapAlgoriaTraceProfilerDashboard(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/algoria/ui/{**path}", (HttpContext context, string? path) =>
        {
            var file = string.IsNullOrWhiteSpace(path) || path == "/" ? "index.html" : path;
            if (!DashboardAssetProvider.TryGet(file, out var content, out var contentType))
            {
                return Results.NotFound();
            }

            return Results.File(content, contentType);
        });
        endpoints.MapGet("/algoria/ui", () =>
        {
            DashboardAssetProvider.TryGet("index.html", out var content, out var contentType);
            return Results.File(content, contentType);
        });
        return endpoints;
    }

    private static void MapLegacyAlgoriaApi(IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/algoria").WithTags("AlgoriaTraceProfiler");
        api.MapGet("/status", async (ITraceQueryService queries, CancellationToken cancellationToken) =>
            Results.Ok(await queries.GetStatusAsync(cancellationToken).ConfigureAwait(false)));
        api.MapGet("/traces", async (
            ITraceQueryService queries,
            int take = 50,
            int skip = 0,
            string? service = null,
            SpanStatus? status = null,
            CancellationToken cancellationToken = default) =>
        {
            var result = await queries.GetRecentAsync(new RecentTracesQuery
            {
                Take = take,
                Skip = skip,
                ServiceName = service,
                Status = status
            }, cancellationToken).ConfigureAwait(false);
            return Results.Ok(result);
        });
        api.MapGet("/traces/{traceId}", GetTraceById);
    }

    private static void MapPublicApi(IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/api").WithTags("AlgoriaTraceProfilerApi");
        api.MapGet("/traces", async (
            ITraceQueryService queries,
            int take = 50,
            int skip = 0,
            string? traceId = null,
            string? route = null,
            string? method = null,
            SpanStatus? status = null,
            string? exception = null,
            double? minDurationMs = null,
            double? maxDurationMs = null,
            DateTimeOffset? from = null,
            DateTimeOffset? to = null,
            string? service = null,
            CancellationToken cancellationToken = default) =>
        {
            var result = await queries.GetTracesAsync(new TraceQuery
            {
                Take = take,
                Skip = skip,
                TraceId = traceId,
                Route = route,
                RootNameContains = route,
                HttpMethod = method,
                Status = status,
                ExceptionContains = exception,
                MinDurationMs = minDurationMs,
                MaxDurationMs = maxDurationMs,
                From = from,
                To = to,
                ServiceName = service
            }, cancellationToken).ConfigureAwait(false);
            return Results.Ok(result);
        });

        api.MapGet("/traces/{traceId}", GetTraceById);
        api.MapGet("/traces/{traceId}/spans", async (
            string traceId,
            ITraceQueryService queries,
            CancellationToken cancellationToken) =>
        {
            if (!TraceId.TryParse(traceId, out var id))
            {
                return Results.BadRequest(new { error = "TraceId inválido." });
            }

            var spans = await queries.GetSpansAsync(id, cancellationToken).ConfigureAwait(false);
            return Results.Ok(spans);
        });

        api.MapGet("/metrics", async (
            ITraceQueryService queries,
            DateTimeOffset? from = null,
            DateTimeOffset? to = null,
            int slowRequestThresholdMs = 0,
            int slowSqlThresholdMs = 0,
            int top = 10,
            CancellationToken cancellationToken = default) =>
        {
            var metrics = await queries.GetMetricsAsync(new MetricsQuery
            {
                From = from,
                To = to,
                SlowRequestThresholdMs = slowRequestThresholdMs,
                SlowSqlThresholdMs = slowSqlThresholdMs,
                Top = top
            }, cancellationToken).ConfigureAwait(false);
            return Results.Ok(metrics);
        });

        api.MapGet("/slow-queries", async (
            ITraceQueryService queries,
            int take = 50,
            int skip = 0,
            double? minDurationMs = null,
            DateTimeOffset? from = null,
            DateTimeOffset? to = null,
            CancellationToken cancellationToken = default) =>
        {
            var result = await queries.GetSlowQueriesAsync(new SlowQueryQuery
            {
                Take = take,
                Skip = skip,
                MinDurationMs = minDurationMs,
                From = from,
                To = to
            }, cancellationToken).ConfigureAwait(false);
            return Results.Ok(result);
        });
    }

    private static async Task<IResult> GetTraceById(
        string traceId,
        ITraceQueryService queries,
        CancellationToken cancellationToken)
    {
        if (!TraceId.TryParse(traceId, out var id))
        {
            return Results.BadRequest(new { error = "TraceId inválido." });
        }

        var detail = await queries.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        return detail is null ? Results.NotFound() : Results.Ok(detail);
    }
}
