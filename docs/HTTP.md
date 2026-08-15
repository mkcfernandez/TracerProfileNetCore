# Algoria Trace Profiler — HttpClient

La Fase 5 captura llamadas salientes de `HttpClient` y las cuelga de `Activity.Current`.

## Estrategia

`DelegatingHandler` + `IHttpMessageHandlerBuilderFilter` (API oficial de `IHttpClientFactory`).

Si ya existe un Activity de cliente HTTP (`System.Net.Http` u OpenTelemetry), **no** se abre otro span: se reutiliza y, si no es del `ActivitySource` de Algoria, se colecta al terminar.

## Registro

```csharp
builder.Services.AddAlgoriaTraceProfiler(builder.Configuration);
builder.Services.AddAlgoriaHttpProfiler();
builder.Services.AddHttpClient("payments", client => client.BaseAddress = new Uri(baseUrl));
```

`AddAlgoriaHttpProfiler()` instrumenta todos los clientes del factory.

`HttpClient` manual:

```csharp
using var client = services.CreateAlgoriaHttpClient(new HttpClientHandler());
// o
using var client = new HttpClient(new AlgoriaHttpClientProfilingHandler(profiler, options)
{
    InnerHandler = new HttpClientHandler()
});
```

## Qué se captura

Method, URL sanitizada, host, status, duración, éxito/error, TraceId, SpanId, ParentSpanId.

Por defecto **no** se capturan Authorization, cookies, tokens, API keys ni bodies.

Query string: se incluye sanitizada (`access_token`, `api_key`, `password`, etc. ⇒ `[REDACTED]`). La userinfo `user:pass@host` nunca se guarda.

## Opciones (`AlgoriaTraceProfiler:Http`)

| Opción | Default |
| --- | --- |
| `Enabled` | `true` |
| `CaptureQueryString` | `false` (si se habilita, valores sensibles se redactan) |
| `CaptureHeaders` | `false` |
| `CaptureRequestBody` | `false` |
| `CaptureResponseBody` | `false` |
| `ExcludedHosts` | vacío |
| `SensitiveQueryParameters` | access_token, api_key, token, … |

`Instrumentation:HttpClient` también puede apagar la integración.

## Benchmarks

```bash
dotnet run -c Release --project benchmarks/AlgoriaCore.TraceProfiler.Benchmarks --filter Http
```
