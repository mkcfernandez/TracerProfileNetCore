# Algoria Trace Profiler — integración Autofac

La Fase 3 instrumenta Managers, Services y Repositories registrados en Autofac **sin** `ActivitySource.StartActivity()` en cada método.

## Estrategia

Se usa el **pipeline de resolución de Autofac** más **Castle DynamicProxy** (interceptores de interfaz).

| Alternativa | Por qué no es la principal |
| --- | --- |
| Decorators | Exigen un decorator por interfaz; no es automático. |
| Solo registration pipeline | Puede envolver la instancia, pero no intercepta métodos sin un proxy. |
| Class interceptors | Requieren métodos `virtual` y tipos no `sealed`. |
| DispatchProxy | Solo interfaces y más lento que Castle. |

El proxy de interfaz es el mejor equilibrio: encaja con el patrón Manager/Service/Repository, soporta `void`, `Task`, `Task<T>`, `ValueTask` y `ValueTask<T>`, y el sampling del núcleo evita crear `Activity` cuando no toca.

Los tipos deben exponerse por **interfaz**. Las clases `sealed` (como en el sample) funcionan.

## Registro mínimo

```csharp
builder.Host.UseServiceProviderFactory(new AutofacServiceProviderFactory());
builder.Host.ConfigureContainer<ContainerBuilder>(container =>
{
    container.AddAlgoriaTraceProfiler();
    container.RegisterAlgoriaInterceptedTypes(Assembly.GetExecutingAssembly());
});

builder.Services.AddAlgoriaTraceProfiler(builder.Configuration);
```

`AddAlgoriaTraceProfiler()` en el `ContainerBuilder` registra el interceptor y envuelve, al resolver, los tipos que coincidan con el filtro.

`RegisterAlgoriaInterceptedTypes` registra las implementaciones `*Manager`, `*Service` y `*Repository` de un ensamblado. Si ya las registras tú, basta con `AddAlgoriaTraceProfiler()`.

## Opt-in por registro

Para un tipo que no termina en Manager/Service/Repository:

```csharp
container.RegisterType<OrderWorker>()
    .As<IOrderWorker>()
    .EnableAlgoriaProfiling();
```

## Jerarquía resultante

```
GET /api/orders/{id}          ← middleware ASP.NET
 └── Namespace.OrderManager.GetAsync
      └── Namespace.OrderRepository.GetAsync
           └── SQL            ← Fase EF (aún no)
```

El nombre por defecto es `{Namespace}.{Type}.{Method}` (tipo de implementación).

## Opciones (`AlgoriaTraceProfiler:Autofac`)

| Opción | Default | Notas |
| --- | --- | --- |
| `Enabled` | `true` | Apaga solo la instrumentación Autofac. |
| `SpanNameFormat` | `{Namespace}.{Type}.{Method}` | Tokens: `{Namespace}`, `{Type}`, `{FullType}`, `{Method}`. |
| `TypeNameSuffixes` | Manager, Service, Repository | |
| `IncludeNamespaces` / `ExcludeNamespaces` | vacíos | Exclude gana. Prefijo de namespace. |
| `IncludeTypes` / `ExcludeTypes` | vacíos | Nombre, nombre completo o wildcard (`*Repository`). |
| `IncludeMethods` / `ExcludeMethods` | vacíos | |
| `MinimumDurationMs` | `0` | Descarta spans rápidos y sin error. |
| `CaptureArguments` | `false` | No capturar por seguridad y rendimiento. |
| `CaptureReturnValue` | `false` | |
| `Sampling` | `null` | `null` = sampler global. `Never` evita el span. |
| `SamplingProbability` | `0.1` | Solo si `Sampling = Probability`. |

Passwords, tokens y claves denegadas se redactan si se activan argumentos.

## Benchmarks

```bash
dotnet run -c Release --project benchmarks/AlgoriaCore.TraceProfiler.Benchmarks
```

Compara llamada directa, instrumentada, instrumentada con sampling y instrumentada con profiler deshabilitado.
