using System;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using AtS.GGintegration.ws_client.Handlers;
using AtS.GGintegration.ws_client.Models.outcome;
using Newtonsoft.Json;
using Websocket.Client;

namespace AtS.GGintegration.ws_client.Services;

internal static class WebSocketService
{
    private static readonly Uri Endpoint = new("wss://chat-1.goodgame.ru/chat2/");

    // A connection attempt owns its own handshake, subscriptions and heartbeat.
    public static async Task RunAsync(string channel, Action<int, string, bool> enqueue,
        Action connected, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var client = new WebsocketClient(Endpoint);
        client.IsReconnectionEnabled = false;
        using var connection = CancellationTokenSource.CreateLinkedTokenSource(token);
        var closed = connection.Token;
        var welcome = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dispatcher = new MessageDispatcher();
        dispatcher.Register(new WelcomeHandler(() => welcome.TrySetResult(true)));
        dispatcher.Register(new PongHandler());
        var joined = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool requested = false;
        dispatcher.Register(new JoinHandler(channel, () =>
        {
            if (Volatile.Read(ref requested)) joined.TrySetResult(true);
        }));
        void Accept(int amount, string user, bool chat)
        {
            if (joined.Task.IsCompleted && !closed.IsCancellationRequested) enqueue(amount, user, chat);
        }
        dispatcher.Register(new PaymentHandler(channel, Accept));
        dispatcher.Register(new TextMessageHandler(channel, Accept));
        try
        {
            using var disconnect = client.DisconnectionHappened.Subscribe(_ => connection.Cancel(),
                _ => connection.Cancel());
            using var messages = client.MessageReceived.Subscribe(msg => dispatcher.Dispatch(msg?.Text),
                _ => connection.Cancel());
            await WithTimeout(client.Start(), closed).ConfigureAwait(false);
            if (!client.IsRunning) throw new InvalidOperationException("GoodGame socket did not start");
            await WithTimeout(welcome.Task, closed).ConfigureAwait(false);
            closed.ThrowIfCancellationRequested();
            Volatile.Write(ref requested, true);
            await WithTimeout(client.Send(JsonConvert.SerializeObject(new JoinMessage(channel))), closed)
                .ConfigureAwait(false);
            await WithTimeout(joined.Task, closed).ConfigureAwait(false);
            connected();
            var ping = JsonConvert.SerializeObject(new PingMessage());
            while (client.IsRunning)
            {
                closed.ThrowIfCancellationRequested();
                await WithTimeout(client.Send(ping), closed).ConfigureAwait(false);
                await Task.Delay(20000, closed).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (closed.IsCancellationRequested && !token.IsCancellationRequested)
        {
            Plugin.LogWarning("GoodGame disconnected");
        }
        finally
        {
            connection.Cancel();
            if (client.IsRunning)
            {
                try
                {
                    var stop = client.Stop(WebSocketCloseStatus.NormalClosure, "shutdown");
                    await WithTimeout(stop, CancellationToken.None).ConfigureAwait(false);
                    if (!await stop.ConfigureAwait(false)) Plugin.LogWarning("GoodGame close was not acknowledged");
                }
                catch (Exception ex) { Plugin.LogWarning(ex); }
            }
        }
    }

    // Websocket.Client 3.x has no cancellation token for Start, Send or Stop.
    private static async Task WithTimeout(Task operation, CancellationToken token)
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(token);
        var delay = Task.Delay(10000, timer.Token);
        if (await Task.WhenAny(operation, delay).ConfigureAwait(false) != operation)
        {
            _ = operation.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            token.ThrowIfCancellationRequested();
            throw new TimeoutException("GoodGame operation timed out");
        }
        timer.Cancel();
        await operation.ConfigureAwait(false);
    }
}
