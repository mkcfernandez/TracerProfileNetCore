using System.Threading.Channels;
using AlgoriaCore.TraceProfiler.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Processing;

public sealed class DefaultTraceCollector : ITraceCollector, IAsyncDisposable
{
    private readonly Channel<SpanRecord> _channel;
    private readonly ITraceStorage _storage;
    private readonly IDataRedactor _redactor;
    private readonly ILogger<DefaultTraceCollector> _logger;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _pump;
    private long _dropped;
    private int _queued;
    private int _disposed;

    public DefaultTraceCollector(
        ITraceStorage storage,
        IDataRedactor redactor,
        IOptions<TraceProfilerOptions> options,
        ILogger<DefaultTraceCollector>? logger = null)
    {
        _storage = storage;
        _redactor = redactor;
        _logger = logger ?? NullLogger<DefaultTraceCollector>.Instance;
        _channel = Channel.CreateBounded<SpanRecord>(new BoundedChannelOptions(Math.Max(64, options.Value.Storage.ChannelCapacity))
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
            SingleWriter = false
        });
        _pump = Task.Run(() => PumpAsync(_cts.Token));
    }

    public long DroppedSpans => Interlocked.Read(ref _dropped);

    public ValueTask CollectAsync(SpanRecord span, CancellationToken cancellationToken = default)
    {
        if (_disposed != 0 || cancellationToken.IsCancellationRequested)
        {
            Interlocked.Increment(ref _dropped);
            return ValueTask.CompletedTask;
        }

        if (_channel.Writer.TryWrite(span))
        {
            Interlocked.Increment(ref _queued);
            return ValueTask.CompletedTask;
        }

        Interlocked.Increment(ref _dropped);
        return ValueTask.CompletedTask;
    }

    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        var spins = 0;
        while (Volatile.Read(ref _queued) > 0 || _channel.Reader.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (spins++ < 32)
            {
                await Task.Yield();
                continue;
            }

            await Task.Delay(1, cancellationToken).ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _channel.Writer.TryComplete();
        try
        {
            await _pump.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            try
            {
                await _cts.CancelAsync().ConfigureAwait(false);
                await _pump.ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
            }
            catch (OperationCanceledException)
            {
            }
        }
        catch (ObjectDisposedException)
        {
        }
        catch (OperationCanceledException)
        {
        }

        _cts.Dispose();
    }

    private async Task PumpAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var span in _channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await PersistAsync(span).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogDebug(ex, "No se pudo persistir el span {SpanId}", span.SpanId);
                }
                finally
                {
                    Interlocked.Decrement(ref _queued);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private Task PersistAsync(SpanRecord span)
    {
        span = _redactor.Redact(span);
        return _storage.AppendSpanAsync(span, CancellationToken.None);
    }
}
