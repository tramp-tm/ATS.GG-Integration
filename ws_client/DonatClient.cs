using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AtS.GGintegration.ws_client.Handlers;
using AtS.GGintegration.ws_client.Services;

namespace AtS.GGintegration.ws_client;

public class DonatClient
{
    private readonly WebSocketService _ws;
    private readonly MessageDispatcher _dispatcher;

    private bool _running;
    private bool _connected;
    private CancellationTokenSource _cts;
    private Task _runTask;
    private TaskCompletionSource<bool> _welcomeReceivedTcs;

    public DonatClient()
    {
        _ws = new WebSocketService("wss://chat-1.goodgame.ru/chat2/");

        _dispatcher = new MessageDispatcher();

        _dispatcher.Register(new PaymentHandler());
        _dispatcher.Register(new PongHandler());
        Plugin.LogInfo("DonatClient init2...");
        
        _dispatcher.Register(new WelcomeHandler(() => _welcomeReceivedTcs?.TrySetResult(true)));
        _dispatcher.Register(new TextMessageHandler());


        _ws.RawMessageReceived += _dispatcher.Dispatch;
        Plugin.LogInfo("DonatClient init5...");
        
    }

    private async Task StartInternalAsync()
    {
        int welcomeTimeoutMs = 10000;

        _cts = new CancellationTokenSource();
        _welcomeReceivedTcs = new TaskCompletionSource<bool>();

        Plugin.LogInfo("Запуск WebSocket...");
        await _ws.StartAsync(_cts.Token);

        while (!_connected && !_cts.IsCancellationRequested)
        {
            // Ждём WelcomeMessage или таймаут
            var timeoutTask = Task.Delay(welcomeTimeoutMs, _cts.Token);
            var completedTask = await Task.WhenAny(_welcomeReceivedTcs.Task, timeoutTask);

            if (completedTask == timeoutTask)
                Plugin.LogInfo($"Не удалось получить WelcomeMessage за {welcomeTimeoutMs} мс, продолжаем.");
            else
            {
                _connected = true;
                Plugin.LogInfo("WelcomeMessage получен, можно Join.");
            }
        }
    }

    public void Start()
    {
        if (_running) return;
        _running = true;

        // Фоновая асинхронная задача, не блокирующая Unity main thread
        _runTask = Task.Run(async () =>
        {
            try
            {
                await StartInternalAsync();
            }
            catch (OperationCanceledException)
            {
                Plugin.LogInfo("DonatClient canceled");
            }
            catch (Exception ex)
            {
                Plugin.LogInfo($"Error in DonatClient: {ex}");
            }
        });
    }

    public async Task JoinAsync(string channelId)
    {
        // Ждём, пока соединение завершит StartAsync
        if (_runTask != null)
            await _runTask;

        Plugin.LogInfo($"Join to channel {channelId}");
        _ws.SendJoin(channelId);
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;

        Plugin.LogInfo("Остановка WebSocket...");
        _cts?.Cancel();
        _ws?.StopAsync();
        _ws.RawMessageReceived -= _dispatcher.Dispatch;
    }

    public async Task RestartAsync()
    {
        Plugin.LogInfo("Перезапуск WebSocket...");
        Stop();
        await Task.Delay(500);
        await StartInternalAsync();
    }
}