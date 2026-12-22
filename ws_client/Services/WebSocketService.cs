using System;
using System.Net.WebSockets;
using System.Reactive.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AtS.GGintegration.ws_client.Models.outcome;
using Newtonsoft.Json;
using Websocket.Client;

namespace AtS.GGintegration.ws_client.Services;

public class WebSocketService
{
    private readonly Uri _uri;
    private WebsocketClient _client;
    private CancellationTokenSource _cts;

    public bool DebugLogging { get; set; } = true;

    public event Action<string> RawMessageReceived;
    private Task _heartbeatTask;
    public WebSocketService(string url)
    {
        _uri = new Uri(url);
    }

    public async Task StartAsync(CancellationToken token = default)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(token);

        _client = new WebsocketClient(_uri)
        {
            // ReconnectTimeoutMs = 10*1000,
            ErrorReconnectTimeoutMs = 3*1000
        };

        _client.DisconnectionHappened.Subscribe(info => { Plugin.LogInfo($"[WS DISCONNECT] {info.ToString()}"); });

        _client.MessageReceived.Subscribe(msg =>
        {
            if (!string.IsNullOrEmpty(msg.Text) && DebugLogging)
                Plugin.LogInfo($"[DEBUG IN] {msg.Text}");

            RawMessageReceived?.Invoke(msg.Text); // <- передаём строку
        });

        try
        {
            Plugin.LogInfo("[WebsocketClient Start]");
            await _client.Start();
        }
        catch (Exception ex)
        {
            Plugin.LogInfo($"Error starting WebSocket: {ex}");
            throw;
        }

        // Запуск heartbeat
        _heartbeatTask = HeartbeatLoop(_cts.Token);
        
    }

    public async Task StopAsync(WebSocketCloseStatus status = WebSocketCloseStatus.NormalClosure,string description =  "shutdown")
    {
        try
        {
            _cts?.Cancel();
            _client?.Stop(status, description);
            _client?.Dispose();
            if (_heartbeatTask != null)
            {
                await _heartbeatTask.ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            Plugin.LogInfo($"Error stopping WebSocket: {ex}");
        }
    }

    public void Send(object message)
    {
        if (_client == null || !_client.IsRunning) 
        {
            return;
        }

        try
        {
            var json = JsonConvert.SerializeObject(message);
            _client.Send(json);
            if (DebugLogging)
            {
                Plugin.LogInfo($"[DEBUG OUT] {json}");
            }
        }
        catch (Exception ex)
        {
            Plugin.LogInfo($"Error sending message: {ex}");
        }
    }

    private void SendPing()
    {
        var pingMsg = new PingMessage();

        Send(pingMsg);
    }

    public void SendJoin(string channelId, bool hidden = false, bool reload = false)
    {
        var msg = new JoinMessage(
            channelId,
            hidden,
            reload
        );
        Send(msg);
    }

    public void SendAuth(int userId, string token)
    {
        var joinMsg = new AuthMessage(
            userId
        );

        Send(joinMsg);
    }

    private async Task HeartbeatLoop(CancellationToken token)
    {
        try
        {
            while (!_client.IsRunning || !token.IsCancellationRequested)
            {
                if (_client.IsRunning && !token.IsCancellationRequested)
                {
                    SendPing();
                    await Task.Delay(20000, token);
                }
                else
                {
                    await Task.Delay(1000, token); // Кратковременная задержка для предотвращения перегрузки CPU
                }
            }
        }
        catch (OperationCanceledException ex)
        {
            Plugin.LogInfo($"Heartbeat operation canceled: {ex}");
        }
        catch (Exception ex)
        {
            Plugin.LogInfo($"Heartbeat error: {ex}");
        }
    }
}