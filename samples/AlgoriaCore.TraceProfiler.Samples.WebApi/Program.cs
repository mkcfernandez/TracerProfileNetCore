using System.Reflection;
using AlgoriaCore.TraceProfiler.AspNetCore;
using AlgoriaCore.TraceProfiler.Autofac;
using AlgoriaCore.TraceProfiler.EntityFramework;
using AlgoriaCore.TraceProfiler.Http;
using AlgoriaCore.TraceProfiler.Samples.WebApi.Data;
using Autofac;
using Autofac.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseServiceProviderFactory(new AutofacServiceProviderFactory());
builder.Host.ConfigureContainer<ContainerBuilder>(container =>
{
    container.AddAlgoriaTraceProfiler();
    container.RegisterAlgoriaInterceptedTypes(Assembly.GetExecutingAssembly());
});

builder.Services.AddAlgoriaTraceProfiler(builder.Configuration);
builder.Services.AddAlgoriaEntityFrameworkProfiler();
builder.Services.AddAlgoriaHttpProfiler();
builder.Services.AddControllers();
builder.Services.AddHttpClient("payments", (sp, client) =>
{
    var addresses = sp.GetRequiredService<IConfiguration>()["Urls"]
                    ?? "http://localhost:5088";
    var baseUrl = addresses.Split(';')[0].Trim();
    client.BaseAddress = new Uri(baseUrl);
});
builder.Services.AddDbContext<AppDbContext>((sp, options) =>
{
    options.UseSqlite(builder.Configuration.GetConnectionString("Orders") ?? "Data Source=sample.db");
    options.AddAlgoriaTraceProfiler(sp);
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
    if (!db.Orders.Any())
    {
        db.Orders.AddRange(
            new Order { Id = 1, Customer = "Ada Lovelace", Total = 120.50m },
            new Order { Id = 2, Customer = "Grace Hopper", Total = 80.00m });
        db.SaveChanges();
    }
}

app.UseAlgoriaTraceProfiler();
app.MapControllers();
app.MapAlgoriaTraceProfilerApi();
app.MapAlgoriaTraceProfilerDashboard();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapPost("/external/payments", (PaymentRequest request) =>
    Results.Ok(new { accepted = true, orderId = request.OrderId, authorization = "AUTH-42" }));

app.Run();

public sealed record PaymentRequest(int OrderId, decimal Amount);
