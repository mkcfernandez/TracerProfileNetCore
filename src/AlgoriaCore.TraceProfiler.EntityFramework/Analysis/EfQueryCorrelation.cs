using System.Collections.Concurrent;
using AlgoriaCore.TraceProfiler.Abstractions;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.EntityFramework;

internal sealed class EfQueryCorrelation
{
    private readonly ConcurrentDictionary<string, QueryTraceState> _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<string> _order = new();
    private readonly int _maxTraces;

    public EfQueryCorrelation()
        : this(1000)
    {
    }

    public EfQueryCorrelation(IOptions<TraceProfilerOptions> options)
        : this(options.Value.Storage.MaxTraces)
    {
    }

    public EfQueryCorrelation(int maxTraces)
    {
        _maxTraces = Math.Max(32, maxTraces);
    }

    internal int TraceCount => _states.Count;

    public QuerySnapshot OnQuery(string traceId, string fingerprint, int nPlusOneThreshold)
    {
        var state = GetOrAdd(traceId);
        lock (state)
        {
            state.Count++;
            state.Fingerprints[fingerprint] = state.Fingerprints.TryGetValue(fingerprint, out var seen)
                ? seen + 1
                : 1;
            var fingerprintCount = state.Fingerprints[fingerprint];
            return new QuerySnapshot(
                state.Count,
                fingerprintCount,
                state.Count > 1,
                nPlusOneThreshold > 0 && fingerprintCount >= nPlusOneThreshold);
        }
    }

    public void Forget(string traceId) => _states.TryRemove(traceId, out _);

    private QueryTraceState GetOrAdd(string traceId)
    {
        if (_states.TryGetValue(traceId, out var existing))
        {
            return existing;
        }

        var created = new QueryTraceState();
        if (_states.TryAdd(traceId, created))
        {
            _order.Enqueue(traceId);
            EvictIfNeeded();
            return created;
        }

        return _states.TryGetValue(traceId, out var raced) ? raced : created;
    }

    private void EvictIfNeeded()
    {
        while (_states.Count > _maxTraces && _order.TryDequeue(out var oldest))
        {
            _states.TryRemove(oldest, out _);
        }
    }

    private sealed class QueryTraceState
    {
        public int Count { get; set; }
        public Dictionary<string, int> Fingerprints { get; } = new(StringComparer.Ordinal);
    }
}

internal readonly record struct QuerySnapshot(
    int Sequence,
    int FingerprintCount,
    bool MultipleQueries,
    bool PossibleNPlusOne);
