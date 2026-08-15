using Microsoft.AspNetCore.Builder;

namespace AlgoriaCore.TraceProfiler.AspNetCore;

public static class TraceProfilerApplicationBuilderExtensions
{
    public static IApplicationBuilder UseAlgoriaTraceProfiler(this IApplicationBuilder app) =>
        app.UseMiddleware<AlgoriaHttpProfilingMiddleware>();
}
