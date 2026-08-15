using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Mapping;
using AlgoriaCore.TraceProfiler.Profiling;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler;

public sealed class TraceProfiler : ITraceProfiler, IAsyncDisposable, IDisposable
{
    public const string ActivitySourceName = "Algoria.TraceProfiler";
    public const string SuppressActivityProperty = "algoria.suppress";

    private readonly ActivitySource _source;
    private readonly ActivityListener _listener;
    private readonly TraceProfilerOptions _options;
    private readonly ITraceSampler _sampler;
    private readonly ISpanMapper _mapper;
    private readonly ITraceCollector _collector;
    private readonly ITraceEnricher[] _enrichers;
    private readonly string _sourceName;
    private bool _disposed;

    public TraceProfiler(
        IOptions<TraceProfilerOptions> options,
        ITraceSampler sampler,
        ISpanMapper mapper,
        ITraceCollector collector,
        IEnumerable<ITraceEnricher> enrichers,
        string? activitySourceName = null)
    {
        _options = options.Value;
        _sampler = sampler;
        _mapper = mapper;
        _collector = collector;
        _enrichers = enrichers as ITraceEnricher[] ?? enrichers.ToArray();
        _sourceName = FirstNonEmpty(activitySourceName, _options.ActivitySourceName, ActivitySourceName);
        _source = new ActivitySource(_sourceName, _options.ServiceVersion);
        _listener = CreateListener();
        ActivitySource.AddActivityListener(_listener);
    }

    public TraceContext? Current
    {
        get
        {
            var activity = Activity.Current;
            if (activity is null)
            {
                return null;
            }

            return new TraceContext
            {
                TraceId = TraceId.FromActivity(activity.TraceId),
                SpanId = SpanId.FromActivity(activity.SpanId),
                ParentSpanId = activity.ParentSpanId == default
                    ? null
                    : SpanId.FromActivity(activity.ParentSpanId),
                Flags = activity.ActivityTraceFlags,
                ActivityContext = activity.Context,
                Baggage = activity.Baggage.ToDictionary(pair => pair.Key, pair => pair.Value ?? "", StringComparer.Ordinal)
            };
        }
    }

    public ISpanScope StartServerSpan(string name, IEnumerable<TraceTag>? tags = null, ActivityContext parentContext = default) =>
        StartSpan(name, SpanKind.Server, tags, parentContext);

    public ISpanScope StartInternalSpan(string name, IEnumerable<TraceTag>? tags = null, ActivityContext parentContext = default) =>
        StartSpan(name, SpanKind.Internal, tags, parentContext);

    public ISpanScope StartClientSpan(string name, IEnumerable<TraceTag>? tags = null, ActivityContext parentContext = default) =>
        StartSpan(name, SpanKind.Client, tags, parentContext);

    public ISpanScope StartSpan(
        string name,
        SpanKind kind = SpanKind.Internal,
        IEnumerable<TraceTag>? tags = null,
        ActivityContext parentContext = default)
    {
        if (!_options.Enabled || ReentrancyGuard.IsActive)
        {
            return NoopSpanScope.Instance;
        }

        if (parentContext == default && Activity.Current is { Recorded: false })
        {
            return NoopSpanScope.Instance;
        }

        using (ReentrancyGuard.Enter())
        {
            var activityKind = MapKind(kind);
            var activity = parentContext == default
                ? _source.StartActivity(name, activityKind)
                : _source.StartActivity(name, activityKind, parentContext);

            if (activity is null)
            {
                return NoopSpanScope.Instance;
            }

            if (tags is not null)
            {
                foreach (var tag in tags)
                {
                    activity.SetTag(tag.Key, tag.Value);
                }
            }

            return new ActivitySpanScope(activity);
        }
    }

    public ValueTask<ISpanScope> StartSpanAsync(
        string name,
        SpanKind kind = SpanKind.Internal,
        IEnumerable<TraceTag>? tags = null,
        ActivityContext parentContext = default,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return new ValueTask<ISpanScope>(StartSpan(name, kind, tags, parentContext));
    }

    public ValueTask<ISpanScope> StartServerSpanAsync(
        string name,
        IEnumerable<TraceTag>? tags = null,
        ActivityContext parentContext = default,
        CancellationToken cancellationToken = default) =>
        StartSpanAsync(name, SpanKind.Server, tags, parentContext, cancellationToken);

    public ValueTask<ISpanScope> StartInternalSpanAsync(
        string name,
        IEnumerable<TraceTag>? tags = null,
        ActivityContext parentContext = default,
        CancellationToken cancellationToken = default) =>
        StartSpanAsync(name, SpanKind.Internal, tags, parentContext, cancellationToken);

    public ValueTask<ISpanScope> StartClientSpanAsync(
        string name,
        IEnumerable<TraceTag>? tags = null,
        ActivityContext parentContext = default,
        CancellationToken cancellationToken = default) =>
        StartSpanAsync(name, SpanKind.Client, tags, parentContext, cancellationToken);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _listener.Dispose();
        _source.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _collector.FlushAsync().ConfigureAwait(false);
        _listener.Dispose();
        _source.Dispose();
    }

    private ActivityListener CreateListener()
    {
        return new ActivityListener
        {
            ShouldListenTo = source => source.Name == _sourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> options) =>
            {
                var parent = options.Parent;
                var traceId = parent != default
                    ? TraceId.FromActivity(parent.TraceId)
                    : TraceId.FromActivity(options.TraceId);

                var decision = _sampler.ShouldSample(new SamplingParameters(
                    traceId,
                    options.Name,
                    MapSpanKind(options.Kind),
                    parent,
                    HttpPath: null,
                    HttpMethod: null));

                return decision.Sampled
                    ? ActivitySamplingResult.AllDataAndRecorded
                    : ActivitySamplingResult.None;
            },
            ActivityStopped = OnActivityStopped
        };
    }

    private void OnActivityStopped(Activity activity)
    {
        if (!activity.Recorded || ReentrancyGuard.IsActive ||
            activity.GetCustomProperty(SuppressActivityProperty) is true)
        {
            return;
        }

        using (ReentrancyGuard.Enter())
        {
            var span = _mapper.Map(activity);
            foreach (var enricher in _enrichers)
            {
                enricher.Enrich(span, activity);
            }

            var collect = _collector.CollectAsync(span);
            if (!collect.IsCompletedSuccessfully)
            {
                collect.AsTask().ContinueWith(
                    static task => _ = task.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }
    }

    private static ActivityKind MapKind(SpanKind kind) => kind switch
    {
        SpanKind.Server => ActivityKind.Server,
        SpanKind.Client => ActivityKind.Client,
        SpanKind.Producer => ActivityKind.Producer,
        SpanKind.Consumer => ActivityKind.Consumer,
        _ => ActivityKind.Internal
    };

    private static SpanKind MapSpanKind(ActivityKind kind) => kind switch
    {
        ActivityKind.Server => SpanKind.Server,
        ActivityKind.Client => SpanKind.Client,
        ActivityKind.Producer => SpanKind.Producer,
        ActivityKind.Consumer => SpanKind.Consumer,
        _ => SpanKind.Internal
    };

    private static string FirstNonEmpty(params string?[] values) =>
        values.First(value => !string.IsNullOrWhiteSpace(value))!;
}
