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
    
    // Параметры переподключения
    private int _reconnectAttempts = 0;
    private readonly int _maxReconnectAttempts = 5;
    private readonly int _baseReconnectDelayMs = 1000;
    private readonly int _maxReconnectDelayMs = 30000;

    public DonatClient()
    {
        _ws = new WebSocketService("wss://chat-1.goodgame.ru/chat2/");

        _dispatcher = new MessageDispatcher();

        _dispatcher.Register(new PaymentHandler());
        _dispatcher.Register(new PongHandler());
        Plugin.LogInfo("DonatClient init2...");
        
        _dispatcher.Register(new WelcomeHandler(() => 
        {
            _welcomeReceivedTcs?.TrySetResult(true);
            _connected = true;
            Plugin.LogInfo("WelcomeMessage получен, можно Join.");
            return true; // Добавлен возврат значения для устранения ошибки
        }));
        _dispatcher.Register(new TextMessageHandler());


        _ws.RawMessageReceived += _dispatcher.Dispatch;
        Plugin.LogInfo("DonatClient init5...");
        
    }

    private async Task StartInternalAsync()
    {
        int welcomeTimeoutMs = 10000;

        _cts = new CancellationTokenSource();
        _welcomeReceivedTcs = new TaskCompletionSource<bool>();

        try
        {
            Plugin.LogInfo("Запуск WebSocket...");
            await _ws.StartAsync(_cts.Token);

            while (!_connected && !_cts.IsCancellationRequested)
            {
                // Ждём WelcomeMessage или таймаут
                var timeoutTask = Task.Delay(welcomeTimeoutMs, _cts.Token);
                var completedTask = await Task.WhenAny(_welcomeReceivedTcs.Task, timeoutTask);

                if (completedTask == timeoutTask)
                {
                    Plugin.LogInfo($"Не удалось получить WelcomeMessage за {welcomeTimeoutMs} мс");
                    // Попытка переподключения
                    await ReconnectAsync();
                }
                else
                {
                    _connected = true;
                    Plugin.LogInfo("WelcomeMessage получен, можно Join.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            Plugin.LogInfo("DonatClient Start canceled");
        }
        catch (Exception ex)
        {
            Plugin.LogInfo($"Error in DonatClient Start: {ex}");
            // При ошибке - пытаемся переподключиться
            await ReconnectAsync();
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
                // При ошибке переподключения
                if (_running)
                {
                    await ReconnectAsync();
                }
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
        _connected = false;

        Plugin.LogInfo("Остановка WebSocket...");
        _cts?.Cancel();
        _ws?.StopAsync();
        _ws.RawMessageReceived -= _dispatcher.Dispatch;
        
        // Сброс состояния
        _welcomeReceivedTcs = null;
    }

    public async Task RestartAsync()
    {
        Plugin.LogInfo("Перезапуск WebSocket...");
        Stop();
        await Task.Delay(500);
        await StartInternalAsync();
    }
    
    private async Task ReconnectAsync()
    {
        if (!_running || _reconnectAttempts >= _maxReconnectAttempts)
            return;

        _reconnectAttempts++;
        Plugin.LogInfo($"Попытка переподключения {(_reconnectAttempts)}/{_maxReconnectAttempts}");

        try
        {
            // Ожидание перед повторной попыткой подключения
            int delay = Math.Min(_baseReconnectDelayMs * (int)Math.Pow(2, _reconnectAttempts - 1), _maxReconnectDelayMs);
            await Task.Delay(delay);

            if (!_running) return;

            Plugin.LogInfo("Попытка переподключения к WebSocket...");
            
            // Останавливаем текущее соединение
            await _ws.StopAsync();
            
            // Сбрасываем состояние
            _connected = false;
            _welcomeReceivedTcs = new TaskCompletionSource<bool>();
            
            // Пытаемся подключиться заново
            await _ws.StartAsync(_cts.Token);
            
            Plugin.LogInfo("Переподключение успешно");
            _reconnectAttempts = 0; // Сброс количества попыток при успешном переподключении
            
        }
        catch (Exception ex)
        {
            Plugin.LogInfo($"Ошибка переподключения: {ex}");
            await ReconnectAsync(); // Повторная попытка
        }
    }

    public async Task ForceReconnectAsync()
    {
        if (!_running) return;
        
        Plugin.LogInfo("Принудительное переподключение...");
        _reconnectAttempts = 0; // Сброс счетчика попыток
        
        try
        {
            await _ws.StopAsync();
            await Task.Delay(500);
            await _ws.StartAsync(_cts.Token);
            
            Plugin.LogInfo("Принудительное переподключение выполнено");
        }
        catch (Exception ex)
        {
            Plugin.LogInfo($"Ошибка принудительного переподключения: {ex}");
        }
    }
}
