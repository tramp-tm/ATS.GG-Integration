using System;
using System.IO;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using AtS.GGintegration.GoodGame.Protocol;

namespace AtS.GGintegration.GoodGame;

internal enum ConnectionState { Stopped, Connecting, AwaitingWelcome, Joining, Connected, Backoff }

internal sealed class GoodGameClient(string channel, Action<Incoming> receive, Action<string> warn,
    Func<IChatSocket>? createSocket = null, int timeoutMs = 10000, int heartbeatMs = 20000,
    Func<int, CancellationToken, Task>? delay = null, Action<ConnectionState, int>? changed = null)
{
    private volatile ConnectionState _state;
    private int _running;
    private int _pongs;
    public ConnectionState State => _state;
    public int Pongs => Volatile.Read(ref _pongs);

    private void Transition(ConnectionState state, int retryMs = 0)
    {
        _state = state;
        changed?.Invoke(state, retryMs);
    }

    public async Task RunAsync(CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(channel)) throw new ArgumentException(nameof(channel));
        if (Interlocked.Exchange(ref _running, 1) != 0) throw new InvalidOperationException("GoodGame client already running");
        Interlocked.Exchange(ref _pongs, 0);
        var retryMs = 1000;
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await ConnectOnceAsync(token).ConfigureAwait(false);
                    return; // Explicit protocol or join rejection, not a network failure.
                }
                catch (Exception) when (token.IsCancellationRequested) { return; }
                catch (Exception ex) when (ex is IOException or SocketException or WebSocketException or OperationCanceledException)
                {
                    if (_state == ConnectionState.Connected) retryMs = 1000;
                    warn($"GoodGame {_state}: {ex.GetType().Name}; retry in {retryMs / 1000}s");
                }
                Transition(ConnectionState.Backoff, retryMs);
                await (delay ?? Task.Delay)(retryMs, token).ConfigureAwait(false);
                retryMs = Math.Min(60000, retryMs * 2);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            Transition(ConnectionState.Stopped);
            Volatile.Write(ref _running, 0);
        }
    }

    private async Task ConnectOnceAsync(CancellationToken token)
    {
        Transition(ConnectionState.Connecting);
        using var socket = createSocket?.Invoke() ?? new ChatSocket();
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(token);
        var ct = attempt.Token;
        attempt.CancelAfter(timeoutMs);
        await socket.ConnectAsync(ct).ConfigureAwait(false);
        Transition(ConnectionState.AwaitingWelcome);
        attempt.CancelAfter(timeoutMs);
        var invalid = false;
        Task? nextPing = null;
        Task<string?>? pending = null;
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                pending = socket.ReceiveAsync(ct);
                // Keep one outstanding read across the idle interval; other traffic is not a pong.
                if (nextPing != null && (nextPing.IsCompleted ||
                    await Task.WhenAny(nextPing, pending).ConfigureAwait(false) == nextPing))
                {
                    ct.ThrowIfCancellationRequested();
                    nextPing = null;
                    attempt.CancelAfter(timeoutMs);
                    await socket.SendAsync(Encoder.Encode(new Ping()), ct).ConfigureAwait(false);
                }
                var read = pending;
                pending = null;
                var json = await read.ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (json == null) throw new EndOfStreamException();
                var message = Decoder.Decode(json, out var malformed);
                if (malformed && !invalid) warn("Invalid GoodGame frame");
                if (malformed || message != null) invalid = malformed;
                switch (message)
                {
                    case Welcome greeting when _state == ConnectionState.AwaitingWelcome:
                        if (greeting.ProtocolVersion != 2)
                        {
                            warn($"Unsupported GoodGame protocol {greeting.ProtocolVersion}");
                            return;
                        }
                        Transition(ConnectionState.Joining);
                        attempt.CancelAfter(timeoutMs);
                        await socket.SendAsync(Encoder.Encode(new Join(channel)), ct).ConfigureAwait(false);
                        break;
                    case JoinSuccess joined when _state == ConnectionState.Joining && joined.ChannelId == channel:
                        Transition(ConnectionState.Connected);
                        attempt.CancelAfter(timeoutMs);
                        await socket.SendAsync(Encoder.Encode(new Ping()), ct).ConfigureAwait(false);
                        break;
                    case Pong when _state == ConnectionState.Connected && nextPing == null:
                        attempt.CancelAfter(Timeout.Infinite);
                        Interlocked.Increment(ref _pongs);
                        nextPing = Task.Delay(heartbeatMs, ct);
                        break;
                    case ServerError error when error.ChannelId == null || error.ChannelId == channel:
                        warn($"GoodGame server error during {_state} (code {error.Code})");
                        if (_state != ConnectionState.Connected) return;
                        break;
                    case UnjoinResult { Success: true } when _state == ConnectionState.Connected:
                        throw new EndOfStreamException();
                    case Payment payment when payment.ChannelId == channel:
                    case ChatMessage chat when chat.ChannelId == channel:
                        if (_state == ConnectionState.Connected) receive(message);
                        break;
                }
            }
        }
        finally
        {
            attempt.Cancel();
            if (pending != null)
            {
                try { await pending.ConfigureAwait(false); }
                catch (Exception) when (ct.IsCancellationRequested) { /* Preserve the send failure. */ }
            }
        }
    }
}
