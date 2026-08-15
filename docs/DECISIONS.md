# Decisiones de Fase 1 — Algoria Trace Profiler

## Activity es el runtime, no un modelo de producto

`System.Diagnostics.Activity` / `ActivitySource` / `ActivityContext` son el mecanismo de correlación (W3C Trace Context). El modelo público de Algoria es `TraceRecord` + `SpanRecord`. Un `ActivityListener` propio convierte `Activity` detenidas al modelo y las entrega a `ITraceCollector`.

No se usa el SDK de OpenTelemetry en el núcleo. OTel queda para adaptadores de host (ASP.NET) en fases posteriores.

## Nombres del modelo

No se usaron `Trace` ni `Span` como tipos públicos:

- `Trace` choca con `System.Diagnostics.Trace`.
- `Span` choca con `System.Span<T>`.

Equivalencias:

| Pedido | Implementado |
| --- | --- |
| Trace | `TraceRecord` |
| Span | `SpanRecord` |
| SpanEvent | `SpanEvent` |
| TraceException | `TraceException` |
| TraceTag | `TraceTag` |
| TraceContext | `TraceContext` |
| ITraceCollector | `ITraceCollector` |
| ITraceStorage | `ITraceStorage` |
| ITraceSampler | `ITraceSampler` |
| ITraceEnricher | `ITraceEnricher` |

## Sampling en la creación, no después

`ActivityListener.Sample` decide `AllDataAndRecorded` o `None`. Si el sampler descarta, `StartActivity` devuelve `null` y se entrega `NoopSpanScope`. No hay objeto Activity, no hay tags, no hay persistencia.

`Start*Async` no abre el span de forma asíncrona: `Activity.Start` es síncrono. Los métodos async solo respetan `CancellationToken` y permiten `await using`.

## AsyncLocal

`Activity.Current` ya es `AsyncLocal`. No se duplica el contexto. El único `AsyncLocal` propio es `ReentrancyGuard`, para que el collector/mapper no reentrén al profiler.

## Collector no bloquea el request

`ITraceCollector.CollectAsync` escribe en un `Channel` acotado (`DropWrite`). Un pump en background ensambla el `TraceRecord` y llama a `ITraceStorage`. Si el canal está lleno se incrementa `DroppedSpans`.

## Storage in-memory

`InMemoryTraceStorage`:

- `ConcurrentDictionary` + lock por bucket.
- Tope `MaxTraces` (evicción FIFO).
- `Retention` + `Cleanup()` explícito.
- `PeriodicTimer` para limpieza automática.
- `MaxSpansPerTrace` para no crecer un solo árbol sin límite.

## Dependencias del núcleo

Solo `Microsoft.Extensions.Options`, `Logging.Abstractions` y `DependencyInjection.Abstractions`. Sin Hosting, sin OpenTelemetry, sin EF, sin Autofac.

## Fase 2 — ASP.NET Core

El middleware reutiliza `Activity.Current` si ya hay un Activity de servidor (hosting ASP.NET). No abre un segundo server span. Si no hay Activity, llama a `ITraceProfiler.StartServerSpan` y propaga `traceparent`.

Cuerpos, headers, query string e IP van desactivados por defecto. User-Agent se captura porque no es secreto; se puede apagar. Authorization/cookies nunca se guardan aunque `CaptureHeaders` esté en true.

La instrumentación OpenTelemetry de ASP.NET no se registra en `AddAlgoriaTraceProfiler`: duplicaría el server span.

## Fase 3 — Autofac

Se eligió **pipeline de resolución + Castle DynamicProxy (interfaces)** frente a decorators, class interceptors y `DispatchProxy`.

- El middleware de resolve envuelve solo interfaces que pasan el filtro (sufijos Manager/Service/Repository, includes/excludes).
- El interceptor cubre `void`, `Task`, `Task<T>`, `ValueTask` y `ValueTask<T>` y mantiene el span hasta que la tarea termina.
- Si `Activity.Current` ya tiene el mismo nombre, no se abre un span duplicado.
- Argumentos y return van off por defecto. `MinimumDurationMs` marca `algoria.suppress` para que el listener no persista spans rápidos y sin error.
- Las clases `sealed` funcionan porque el proxy es de interfaz.

## Fase 4 — EF Core

No se usa el SDK de OpenTelemetry ni hooks internos del proveedor. La captura sale de `IDbCommandInterceptor` (oficial, por contexto) y de `DiagnosticListener` `Microsoft.EntityFrameworkCore` (oficial, process-wide). El listener solo abre span si `Activity.Current` pertenece al `ActivitySource` de esta instancia, para no mezclar tests en paralelo. `CommandId` deduplica interceptor + diagnostics.

El SQL se sanitiza en el núcleo (`SqlSanitizer`) antes de persistir. Los parámetros van off por defecto. `SlowQueryThresholdMs` (500) marca `algoria.db.slow`. La huella sanitizada detecta N+1.

## Fase 5 — HttpClient

`DelegatingHandler` + `IHttpMessageHandlerBuilderFilter` cubren `IHttpClientFactory` y `HttpClient` manual. Si `Activity.Current` ya es un client span HTTP (runtime u OTel), no se abre otro: se enriquece y se colecta solo si el source no es el de Algoria. Authorization, cookies, tokens, API keys y bodies no se persisten. La URL se reconstruye sin userinfo y con query redactada.

## Fase 6 — API y Dashboard

No había UI en el repo. Se eligió HTML/CSS/JS embebido (sin React/Angular/Vue ni Node) porque el host ya es ASP.NET Core y así el paquete se sirve como Hangfire/Swagger.

La UI solo llama a `/api/*`. Las agregaciones viven en `ITraceStorage` para poder cambiar InMemory por un motor externo sin tocar el frontend. `/algoria/*` se conserva.
