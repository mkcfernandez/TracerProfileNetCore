# Algoria Trace Profiler — API y Dashboard

No hay frontend previo en la solución (ni Razor, ni React, ni Angular, ni Vue). El dashboard es **HTML/CSS/JS estático embebido** en `AlgoriaCore.TraceProfiler.AspNetCore`, el mismo patrón que Swagger o Hangfire. La UI solo habla con HTTP; no referencia collector ni storage.

## Registro

```csharp
app.MapAlgoriaTraceProfilerApi();
app.MapAlgoriaTraceProfilerDashboard();
```

UI: `/algoria/ui`

## API

| Método | Ruta | Uso |
| --- | --- | --- |
| GET | `/api/traces` | Lista paginada (`skip`, `take`) |
| GET | `/api/traces/{traceId}` | Trace + spans + árbol |
| GET | `/api/traces/{traceId}/spans` | Solo spans |
| GET | `/api/metrics` | Req/min, p50/p95/p99, errores, SQL lento, dependencias |
| GET | `/api/slow-queries` | SQL lento paginado |

Filtros de `/api/traces`: `traceId`, `route`, `method`, `status`, `exception`, `minDurationMs`, `maxDurationMs`, `from`, `to`.

`/algoria/traces` y `/algoria/status` se mantienen.

## Desacople

El frontend consume JSON. `ITraceQueryService` es el único contrato de lectura. `ITraceStorage` ahora incluye `QueryAsync`, `GetMetricsAsync` y `QuerySlowQueriesAsync` para que PostgreSQL/SQL Server/OpenSearch implementen agregaciones y paginación en el motor, sin cambiar la UI ni la API.

InMemory no materializa todos los traces en la respuesta: filtra en el store, pagina con `Skip`/`Take` y, si hay `TraceId` exacto, hace lookup O(1).
