# Algoria Trace Profiler

APM in-process para ASP.NET Core 8. Instrumenta HTTP, EF Core, HttpClient y Autofac sin el SDK de OpenTelemetry.

## Instalación en una API remota

Paquete mínimo (middleware, API de traces y dashboard):

```bash
dotnet add package AlgoriaCore.TraceProfiler.AspNetCore --version 1.0.1
```

Opcionales:

```bash
dotnet add package AlgoriaCore.TraceProfiler.Http --version 1.0.1
dotnet add package AlgoriaCore.TraceProfiler.EntityFramework --version 1.0.1
dotnet add package AlgoriaCore.TraceProfiler.Autofac --version 1.0.1
```

Feed local (si no está en nuget.org):

```xml
<packageSources>
  <add key="algoria-local" value="ruta/a/nupkgs" />
</packageSources>
```

## Registro

```csharp
builder.Services.AddAlgoriaTraceProfiler(builder.Configuration);

var app = builder.Build();
app.UseAlgoriaTraceProfiler();
app.MapControllers();
app.MapAlgoriaTraceProfilerApi();
app.MapAlgoriaTraceProfilerDashboard();
```

Dashboard: `/algoria/ui`

Las rutas `/algoria` y `/api/traces` no traen autenticación. Restríngelas en producción.
