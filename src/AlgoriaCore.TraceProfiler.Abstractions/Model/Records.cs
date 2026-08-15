namespace AlgoriaCore.TraceProfiler.Abstractions;

/// <summary>Metadato clave/valor de un span. Se llama TraceTag para no chocar con Tag de otros frameworks.</summary>
public sealed class TraceTag
{
    public required string Key { get; init; }
    public object? Value { get; init; }
}

public sealed class SpanEvent
{
    public DateTimeOffset Timestamp { get; init; }
    public required string Name { get; init; }
    public IReadOnlyList<TraceTag> Tags { get; init; } = [];
}

public sealed class TraceException
{
    public required string Type { get; init; }
    public required string Message { get; init; }
    public string? StackTrace { get; init; }
    public bool Escaped { get; init; } = true;
}

/// <summary>Operación individual. SpanRecord evita el choque con System.Diagnostics y con "Span" de memoria.</summary>
public sealed class SpanRecord
{
    public required TraceId TraceId { get; init; }
    public required SpanId SpanId { get; init; }
    public SpanId? ParentSpanId { get; init; }
    public required string Name { get; init; }
    public SpanKind Kind { get; init; } = SpanKind.Internal;
    public DateTimeOffset StartTime { get; init; }
    public DateTimeOffset EndTime { get; init; }
    public TimeSpan Duration { get; init; }
    public SpanStatus Status { get; init; } = SpanStatus.Unset;
    public string? StatusMessage { get; init; }
    public List<TraceTag> Tags { get; init; } = [];
    public IReadOnlyList<SpanEvent> Events { get; init; } = [];
    public TraceException? Exception { get; init; }

    public SpanRecord WithTags(IReadOnlyList<TraceTag> tags) => Clone(tags: [.. tags]);

    public SpanRecord WithException(TraceException? exception) => Clone(exception: exception);

    private SpanRecord Clone(IReadOnlyList<TraceTag>? tags = null, TraceException? exception = null) => new()
    {
        TraceId = TraceId,
        SpanId = SpanId,
        ParentSpanId = ParentSpanId,
        Name = Name,
        Kind = Kind,
        StartTime = StartTime,
        EndTime = EndTime,
        Duration = Duration,
        Status = Status,
        StatusMessage = StatusMessage,
        Tags = tags is List<TraceTag> list ? list : tags is null ? Tags : [.. tags],
        Events = Events,
        Exception = exception ?? Exception
    };
}

/// <summary>Árbol completo de una petición. TraceRecord evita System.Diagnostics.Trace.</summary>
public sealed class TraceRecord
{
    public required TraceId TraceId { get; init; }
    public SpanId? RootSpanId { get; init; }
    public string ServiceName { get; init; } = "unknown";
    public string RootName { get; init; } = "";
    public DateTimeOffset StartTime { get; init; }
    public DateTimeOffset EndTime { get; init; }
    public TimeSpan Duration { get; init; }
    public SpanStatus Status { get; init; } = SpanStatus.Unset;
    public int SpanCount { get; init; }
    public int ErrorCount { get; init; }
    public IReadOnlyDictionary<string, object?> ResourceTags { get; init; } =
        new Dictionary<string, object?>();
}

public sealed class TraceContext
{
    public required TraceId TraceId { get; init; }
    public required SpanId SpanId { get; init; }
    public SpanId? ParentSpanId { get; init; }
    public ActivityTraceFlags Flags { get; init; }
    public ActivityContext ActivityContext { get; init; }
    public IReadOnlyDictionary<string, string> Baggage { get; init; } =
        new Dictionary<string, string>();
}

public sealed class ProfilerSession
{
    public string SessionId { get; init; } = Guid.NewGuid().ToString("N");
    public string ServiceName { get; init; } = "unknown";
    public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.UtcNow;
    public ProfilerSessionStatus Status { get; set; } = ProfilerSessionStatus.Running;
}

public readonly record struct SamplingDecision(
    bool Recorded,
    bool Sampled,
    string SamplerName,
    string Reason);

public readonly record struct SamplingParameters(
    TraceId TraceId,
    string Name,
    SpanKind Kind,
    ActivityContext ParentContext,
    string? HttpPath,
    string? HttpMethod);
