using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using AtS.GGintegration.ws_client.Services;

namespace AtS.GGintegration.ws_client;

internal sealed class DonatClient(string channel, DonatController controller)
{
    private readonly ConcurrentQueue<(int Amount, string User, bool Chat)> _pending = new();
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _worker;
    private bool _stopped;

    public void Start()
    {
        if (_worker != null || _stopped) return;
        _worker = Task.Run(() => RunAsync(_lifetime.Token));
    }

    // Only Update consumes the queue. An old callback cannot reach another settlement.
    public void Drain()
    {
        // Defer excess work in FIFO order rather than dropping paid commands.
        const int frameBudget = 16;
        for (var i = 0; i < frameBudget && !_stopped && _pending.TryDequeue(out var command); i++)
        {
            try { controller.Execute(command.Amount, command.User, command.Chat); }
            catch (Exception ex) { Plugin.LogError(ex); }
        }
    }

    public void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        _lifetime.Cancel();
        _ = ReleaseAsync();
    }

    private async Task ReleaseAsync()
    {
        try { if (_worker != null) await _worker.ConfigureAwait(false); }
        catch (Exception ex) { Plugin.LogError(ex); }
        finally { _lifetime.Dispose(); }
    }

    private async Task RunAsync(CancellationToken token)
    {
        var retries = 0;
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await WebSocketService.RunAsync(channel, (amount, user, chat) =>
                        _pending.Enqueue((amount, user, chat)), () => retries = 0, token).ConfigureAwait(false);
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    Plugin.LogWarning(ex);
                }
                if (retries == 5)
                {
                    Plugin.LogError("GoodGame connection retries exhausted");
                    return;
                }
                await Task.Delay(1000 << retries++, token).ConfigureAwait(false);
            }
        }
        catch (Exception) when (token.IsCancellationRequested) { /* Session ended during I/O or backoff. */ }
    }
}
