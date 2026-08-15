using AlgoriaCore.TraceProfiler.Abstractions;

namespace AlgoriaCore.TraceProfiler.Profiling;

internal sealed class ActivitySpanScope : ISpanScope
{
    private readonly Activity _activity;
    private bool _disposed;

    public ActivitySpanScope(Activity activity)
    {
        _activity = activity;
        TraceId = TraceId.FromActivity(activity.TraceId);
        SpanId = SpanId.FromActivity(activity.SpanId);
        IsSampled = activity.Recorded;
    }

    public TraceId TraceId { get; }
    public SpanId SpanId { get; }
    public bool IsSampled { get; }

    public void SetTag(string key, object? value)
    {
        if (ReentrancyGuard.IsActive)
        {
            return;
        }

        _activity.SetTag(key, value);
    }

    public void AddEvent(string name, IEnumerable<TraceTag>? tags = null)
    {
        if (ReentrancyGuard.IsActive)
        {
            return;
        }

        var tagsCollection = tags is null
            ? null
            : new ActivityTagsCollection(tags.Select(tag => new KeyValuePair<string, object?>(tag.Key, tag.Value)));
        _activity.AddEvent(new ActivityEvent(name, tags: tagsCollection));
    }

    public void RecordException(Exception exception, bool escaped = true)
    {
        if (ReentrancyGuard.IsActive)
        {
            return;
        }

        _activity.SetStatus(ActivityStatusCode.Error, exception.Message);
        _activity.AddEvent(new ActivityEvent("exception", tags: new ActivityTagsCollection
        {
            { "exception.type", exception.GetType().FullName },
            { "exception.message", exception.Message },
            { "exception.stacktrace", exception.StackTrace },
            { "exception.escaped", escaped }
        }));
        _activity.SetTag("exception.escaped", escaped);
    }

    public void SetStatus(SpanStatus status, string? message = null)
    {
        if (ReentrancyGuard.IsActive)
        {
            return;
        }

        _activity.SetStatus(status switch
        {
            SpanStatus.Ok => ActivityStatusCode.Ok,
            SpanStatus.Error => ActivityStatusCode.Error,
            _ => ActivityStatusCode.Unset
        }, message);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _activity.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}

internal sealed class NoopSpanScope : ISpanScope
{
    public static readonly NoopSpanScope Instance = new();

    public TraceId TraceId { get; } = new("00000000000000000000000000000000");
    public SpanId SpanId { get; } = new("0000000000000000");
    public bool IsSampled => false;

    public void SetTag(string key, object? value)
    {
    }

    public void AddEvent(string name, IEnumerable<TraceTag>? tags = null)
    {
    }

    public void RecordException(Exception exception, bool escaped = true)
    {
    }

    public void SetStatus(SpanStatus status, string? message = null)
    {
    }

    public void Dispose()
    {
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
