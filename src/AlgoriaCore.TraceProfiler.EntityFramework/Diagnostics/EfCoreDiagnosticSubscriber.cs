using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Hosting;

namespace AlgoriaCore.TraceProfiler.EntityFramework;

internal sealed class EfCoreDiagnosticSubscriber : IHostedService, IObserver<DiagnosticListener>, IDisposable
{
    private readonly EfCommandSpanProcessor _processor;
    private readonly List<IDisposable> _subscriptions = [];
    private IDisposable? _allListeners;

    public EfCoreDiagnosticSubscriber(EfCommandSpanProcessor processor)
    {
        _processor = processor;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _allListeners ??= DiagnosticListener.AllListeners.Subscribe(this);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Dispose();
        return Task.CompletedTask;
    }

    public void OnNext(DiagnosticListener listener)
    {
        if (listener.Name != "Microsoft.EntityFrameworkCore")
        {
            return;
        }

        _subscriptions.Add(listener.Subscribe(new CommandObserver(_processor)));
    }

    public void OnCompleted()
    {
    }

    public void OnError(Exception error)
    {
    }

    public void Dispose()
    {
        _allListeners?.Dispose();
        _allListeners = null;
        foreach (var subscription in _subscriptions)
        {
            subscription.Dispose();
        }

        _subscriptions.Clear();
    }

    private sealed class CommandObserver : IObserver<KeyValuePair<string, object?>>
    {
        private readonly EfCommandSpanProcessor _processor;

        public CommandObserver(EfCommandSpanProcessor processor)
        {
            _processor = processor;
        }

        public void OnNext(KeyValuePair<string, object?> value)
        {
            switch (value.Key)
            {
                case "Microsoft.EntityFrameworkCore.Database.Command.CommandExecuting"
                    when value.Value is CommandEventData executing:
                    _processor.OnExecuting(executing.Command, executing, requireMatchingActivity: true);
                    break;
                case "Microsoft.EntityFrameworkCore.Database.Command.CommandExecuted"
                    when value.Value is CommandExecutedEventData executed:
                    _processor.OnExecuted(executed);
                    break;
                case "Microsoft.EntityFrameworkCore.Database.Command.CommandError"
                    when value.Value is CommandErrorEventData error:
                    _processor.OnError(error);
                    break;
            }
        }

        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }
    }
}
