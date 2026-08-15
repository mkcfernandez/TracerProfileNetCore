# Algoria Trace Profiler — EF Core y SQL

La Fase 4 captura comandos de EF Core y los cuelga del `Activity.Current` (HTTP → Manager → Repository → SQL).

## Estrategia

Se usan solo APIs oficiales:

1. `IDbCommandInterceptor` (`DbCommandInterceptor`) por `DbContext`.
2. `DiagnosticListener` `Microsoft.EntityFrameworkCore` como respaldo cuando el request ya tiene un Activity de Algoria.
3. Spans vía `ITraceProfiler.StartClientSpan` (Activity W3C).

El mismo `CommandId` evita spans duplicados si interceptor y diagnostics disparan juntos. No se parsea el pipeline interno de EF ni se reescribe el proveedor.

## Registro

```csharp
builder.Services.AddAlgoriaTraceProfiler(builder.Configuration);
builder.Services.AddAlgoriaEntityFrameworkProfiler();
builder.Services.AddDbContext<AppDbContext>((sp, options) =>
{
    options.UseSqlite(connectionString);
    options.AddAlgoriaTraceProfiler(sp);
});
```

`AddAlgoriaEntityFrameworkProfiler()` registra el interceptor y el subscriber de diagnostics. `AddAlgoriaTraceProfiler(sp)` lo engancha al `DbContext`.

## Opciones (`AlgoriaTraceProfiler:EntityFramework`)

| Opción | Default | Notas |
| --- | --- | --- |
| `Enabled` | `true` | |
| `CaptureSql` | `true` | El texto se sanitiza por defecto. |
| `CaptureParameters` | `false` | No guardar valores de parámetros. |
| `SanitizeSql` | `true` | Literales `'...'`, hex y asignaciones sensibles. |
| `MaxSqlLength` | `2048` | |
| `SlowQueryThresholdMs` | `500` | `duration >= threshold` ⇒ `algoria.db.slow`. `0` marca todas. |
| `NPlusOneThreshold` | `5` | Misma huella SQL en el mismo trace. |

También aplican `Capture:CaptureSql`, `Capture:CaptureSqlParameters`, `Capture:SanitizeSql` y `Capture:MaxSqlLength`.

No se guarda la connection string. Passwords, tokens y secrets en SQL o nombres de parámetro se redactan.

## Detección

- SQL lento: `algoria.db.slow`
- Varias queries: `algoria.db.multiple_queries` + `db.query.sequence`
- Posible N+1: `algoria.db.n_plus_one`
- Error SQL: `SpanStatus.Error` + `TraceException`

## Benchmarks

```bash
dotnet run -c Release --project benchmarks/AlgoriaCore.TraceProfiler.Benchmarks
```
