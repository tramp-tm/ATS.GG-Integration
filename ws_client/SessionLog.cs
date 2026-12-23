using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using AtS.GGintegration.Events;
using AtS.GGintegration.GoodGame;

namespace AtS.GGintegration.ws_client;

// Only bounded display strings cross the network/UI boundary. Never forward them to BepInEx.
internal sealed class SessionLog(string channel)
{
    private const int _capacity = 100;
    private readonly Queue<string> _lines = new();
    private string[]? _snapshot;
    private string _status = "Подключение";
    private string _error = "";
    private long _retryAt;
    private bool _closed;

    public (string Status, string Error, string[] Lines) Read()
    {
        lock (_lines)
        {
            var status = _status;
            if (_retryAt != 0)
            {
                var seconds = (double)(_retryAt - Stopwatch.GetTimestamp()) / Stopwatch.Frequency;
                status = $"Повтор через {Math.Max(0, Math.Ceiling(seconds))} с";
            }
            return (status, _error, _snapshot ??= _lines.Reverse().ToArray());
        }
    }

    public void Connection(ConnectionState state, int retryMs)
    {
        lock (_lines)
        {
            if (_closed) return;
            _retryAt = retryMs > 0 ? Stopwatch.GetTimestamp() + Stopwatch.Frequency * retryMs / 1000 : 0;
            _status = state switch
            {
                ConnectionState.Connecting => "Подключение",
                ConnectionState.AwaitingWelcome => "Соединение установлено · ожидаем welcome",
                ConnectionState.Joining => $"Вход на канал {channel}",
                ConnectionState.Connected => $"Онлайн · гостевой вход на канал {channel} подтверждён",
                ConnectionState.Backoff => $"Отключено · повтор через {retryMs / 1000} с",
                _ => "Отключено"
            };
            Append(_status);
        }
    }

    public void Close()
    {
        lock (_lines)
        {
            if (_closed) return;
            _closed = true;
            _retryAt = 0;
            _status = "Отключено";
            Append($"Канал {channel} отключён");
        }
    }

    public void Clear()
    {
        lock (_lines) { _lines.Clear(); _snapshot = null; _error = ""; }
    }

    public void Write(string text, bool error = false)
    {
        lock (_lines)
        {
            if (_closed) return;
            if (error) _error = text;
            Append(text);
        }
    }

    public void Donation(DonationReceived donation, string outcome)
    {
        var sender = string.IsNullOrWhiteSpace(donation.UserName) ? "Неизвестный" : Plain(donation.UserName!, 36);
        var comment = string.IsNullOrWhiteSpace(donation.Message) ? "" : " · " + Plain(donation.Message!, 120);
        Write($"Донат {donation.Amount} · {sender} → {outcome}{comment}");
    }

    private static string Plain(string text, int limit)
    {
        if (text.Length > limit) text = text.Substring(0, char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit) + "…";
        return text.Trim().Replace("<", "‹").Replace(">", "›").Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
    }

    private void Append(string text)
    {
        if (_lines.Count == _capacity) _lines.Dequeue();
        _lines.Enqueue($"{DateTime.Now:HH:mm:ss}  {text}");
        _snapshot = null;
    }
}
