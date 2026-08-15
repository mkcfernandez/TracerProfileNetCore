using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Redaction;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Mapping;

public sealed class ActivitySpanMapper : ISpanMapper
{
    private readonly TraceProfilerOptions _options;
    private readonly CaptureOptions _capture;

    public ActivitySpanMapper(IOptions<TraceProfilerOptions> options)
    {
        _options = options.Value;
        _capture = _options.Capture;
    }

    public SpanRecord Map(Activity activity)
    {
        var tags = new List<TraceTag>(_capture.MaxTagsPerSpan);
        foreach (var tag in activity.TagObjects)
        {
            if (tags.Count >= _capture.MaxTagsPerSpan)
            {
                break;
            }

            if (string.IsNullOrWhiteSpace(tag.Key))
            {
                continue;
            }

            tags.Add(new TraceTag { Key = tag.Key, Value = Truncate(tag.Value, tag.Key) });
        }

        var events = new List<SpanEvent>(Math.Min(activity.Events.Count(), _capture.MaxEventsPerSpan));
        TraceException? exception = null;
        foreach (var activityEvent in activity.Events.Take(_capture.MaxEventsPerSpan))
        {
            var eventTags = activityEvent.Tags
                .Select(tag => new TraceTag { Key = tag.Key, Value = Truncate(tag.Value, tag.Key) })
                .ToList();

            events.Add(new SpanEvent
            {
                Timestamp = activityEvent.Timestamp,
                Name = activityEvent.Name,
                Tags = eventTags
            });

            if (exception is null && IsExceptionEvent(activityEvent.Name))
            {
                exception = ReadException(eventTags);
            }
        }

        var status = activity.Status switch
        {
            ActivityStatusCode.Ok => SpanStatus.Ok,
            ActivityStatusCode.Error => SpanStatus.Error,
            _ => exception is null ? SpanStatus.Unset : SpanStatus.Error
        };

        var duration = activity.Duration;
        if (duration == TimeSpan.Zero && !activity.IsStopped)
        {
            duration = DateTime.UtcNow - activity.StartTimeUtc;
        }

        var endTime = activity.StartTimeUtc + duration;

        return new SpanRecord
        {
            TraceId = TraceId.FromActivity(activity.TraceId),
            SpanId = SpanId.FromActivity(activity.SpanId),
            ParentSpanId = activity.ParentSpanId == default ? null : SpanId.FromActivity(activity.ParentSpanId),
            Name = string.IsNullOrWhiteSpace(activity.DisplayName) ? activity.OperationName : activity.DisplayName,
            Kind = MapKind(activity.Kind),
            StartTime = new DateTimeOffset(activity.StartTimeUtc, TimeSpan.Zero),
            EndTime = new DateTimeOffset(DateTime.SpecifyKind(endTime, DateTimeKind.Utc)),
            Duration = duration,
            Status = status,
            StatusMessage = activity.StatusDescription,
            Tags = tags,
            Events = events,
            Exception = exception
        };
    }

    private object? Truncate(object? value, string? key = null)
    {
        if (value is not string text)
        {
            return value;
        }

        var limit = key is not null && (IsSqlKey(key) || IsUrlKey(key))
            ? (IsSqlKey(key) ? SqlSanitizer.EffectiveMaxLength(_options) : Math.Max(256, _capture.MaxTagValueLength * 4))
            : _capture.MaxTagValueLength;
        return text.Length <= limit ? text : text[..limit];
    }

    private static bool IsSqlKey(string key) =>
        key.Equals("db.statement", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("db.query.text", StringComparison.OrdinalIgnoreCase);

    private static bool IsUrlKey(string key) =>
        key.Equals("url.full", StringComparison.OrdinalIgnoreCase);

    private static bool IsExceptionEvent(string name) =>
        name.Equals("exception", StringComparison.OrdinalIgnoreCase);

    private static TraceException? ReadException(IReadOnlyList<TraceTag> tags)
    {
        string? type = null;
        string? message = null;
        string? stack = null;
        var escaped = true;

        foreach (var tag in tags)
        {
            switch (tag.Key)
            {
                case "exception.type":
                    type = tag.Value?.ToString();
                    break;
                case "exception.message":
                    message = tag.Value?.ToString();
                    break;
                case "exception.stacktrace":
                    stack = tag.Value?.ToString();
                    break;
                case "exception.escaped":
                    escaped = tag.Value is not bool flag || flag;
                    break;
            }
        }

        if (type is null && message is null)
        {
            return null;
        }

        return new TraceException
        {
            Type = type ?? "Exception",
            Message = message ?? "",
            StackTrace = stack,
            Escaped = escaped
        };
    }

    private static SpanKind MapKind(ActivityKind kind) => kind switch
    {
        ActivityKind.Server => SpanKind.Server,
        ActivityKind.Client => SpanKind.Client,
        ActivityKind.Producer => SpanKind.Producer,
        ActivityKind.Consumer => SpanKind.Consumer,
        _ => SpanKind.Internal
    };
}
