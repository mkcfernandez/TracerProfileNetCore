using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AlgoriaCore.TraceProfiler.Tests.AspNetCore;

internal sealed class AspNetCoreTestHost : IAsyncDisposable
{
    private readonly WebApplication _app;

    public HttpClient Client { get; }
    public IServiceProvider Services => _app.Services;

    private AspNetCoreTestHost(WebApplication app, HttpClient client)
    {
        _app = app;
        Client = client;
    }

    public static async Task<AspNetCoreTestHost> StartAsync(Action<TraceProfilerOptions>? configure = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddAlgoriaTraceProfiler(options =>
        {
            options.Enabled = true;
            options.ServiceName = "aspnet-tests";
            options.ActivitySourceName = $"Algoria.TraceProfiler.{Guid.NewGuid():N}";
            options.Sampling.Strategy = SamplingStrategy.Always;
            options.CaptureUserAgent = true;
            options.CaptureClientIp = false;
            options.CaptureHeaders = false;
            options.CaptureRequestBody = false;
            options.CaptureResponseBody = false;
            options.CaptureQueryString = false;
            options.ExcludedPaths = ["/health", "/algoria", "/api/traces", "/api/metrics", "/api/slow-queries"];
            configure?.Invoke(options);
        });

        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            try
            {
                await next();
            }
            catch
            {
                if (!context.Response.HasStarted)
                {
                    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                }
            }
        });
        app.UseAlgoriaTraceProfiler();
        app.MapGet("/ok", () => Results.Ok(new { ok = true }));
        app.MapGet("/fail", () => Results.Problem(statusCode: StatusCodes.Status500InternalServerError));
        app.MapGet("/boom", () =>
        {
            throw new InvalidOperationException("boom");
#pragma warning disable CS0162
            return Results.Ok();
#pragma warning restore CS0162
        });
        app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
        app.MapGet("/orders/{id:int}", (int id) => Results.Ok(new { id }));
        app.MapAlgoriaTraceProfilerApi();
        app.MapAlgoriaTraceProfilerDashboard();
        await app.StartAsync();
        return new AspNetCoreTestHost(app, app.GetTestClient());
    }

    public async Task FlushAsync()
    {
        await Services.GetRequiredService<ITraceCollector>().FlushAsync();
    }

    public ITraceStorage Storage => Services.GetRequiredService<ITraceStorage>();

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
