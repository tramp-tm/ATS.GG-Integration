using System;
using AtS.GGintegration.ws_client;
using UnityEngine;

namespace AtS.GGintegration.UI;

internal sealed class StatusPanel(PluginConfig settings)
{
    private Rect _window = new(32, 64, 640, 450);
    private Vector2 _scroll;
    private bool _visible;
    private bool _prices;
    private KeyCode _held;

    public void Reset()
    {
        _visible = false;
        _prices = false;
        _scroll = Vector2.zero;
        _measured = null;
        ReleaseKey();
    }

    public void ReleaseKey() => _held = KeyCode.None;

    public bool HandleKey()
    {
        var input = Event.current;
        if (input.type == EventType.KeyUp && input.keyCode == _held) ReleaseKey();
        if (input.type == EventType.KeyDown && input.keyCode != KeyCode.None && input.keyCode == settings.PanelKey)
        {
            if (_held != input.keyCode) _visible = !_visible;
            _held = input.keyCode;
            input.Use();
        }
        return _visible;
    }

    public void Draw(DonatClient? client, SessionLog? log, string execution)
    {
        _window.width = Math.Min(640, Screen.width);
        _window.height = Math.Min(450, Screen.height);
        _window.x = Math.Max(0, Math.Min(_window.x, Screen.width - _window.width));
        _window.y = Math.Max(0, Math.Min(_window.y, Screen.height - _window.height));
        _window = GUI.Window(PluginInfo.PLUGIN_GUID.GetHashCode(), _window,
            _ => Contents(client, log, execution), $"GoodGame   ·   {settings.PanelKey}");
    }

    private void Contents(DonatClient? client, SessionLog? log, string execution)
    {
        var width = _window.width - 24;
        var view = log?.Read();
        var status = !settings.Enabled ? "Выключено" : settings.Channel == null ? "Укажите числовой ChannelId" :
            view?.Status ?? "Нет соединения";
        var debug = settings.Snapshot.Debug ? "DEBUG включён" : "DEBUG выкл.";
        GUI.Label(new Rect(12, 24, width, 22), $"Канал {settings.Channel ?? "—"}   |   {status}");
        GUI.Label(new Rect(12, 46, width, 22), $"{debug}   |   Очередь: {client?.Pending ?? 0}   |   {execution}");
        GUI.Label(new Rect(12, 68, width, 38), $"Последняя ошибка: {(string.IsNullOrEmpty(view?.Error) ? "—" : view?.Error)}");

        var unit = width / 6;
        if (GUI.Button(new Rect(12, 108, unit - 4, 26), "Журнал")) Select(false);
        if (GUI.Button(new Rect(12 + unit, 108, unit - 4, 26), "Действия")) Select(true);
        var enabled = GUI.enabled;
        GUI.enabled = enabled && !_prices;
        if (GUI.Button(new Rect(12 + 2 * unit, 108, unit - 4, 26), "Очистить")) log?.Clear();
        GUI.enabled = enabled && client != null;
        if (GUI.Button(new Rect(12 + 3 * unit, 108, 2 * unit - 4, 26), "Переподключить")) client?.Reconnect();
        GUI.enabled = enabled;
        if (GUI.Button(new Rect(12 + 5 * unit, 108, unit, 26), settings.Enabled ? "Выключить" : "Включить"))
            settings.Enabled = !settings.Enabled;

        var lines = _prices ? settings.PriceLines : view?.Lines ?? Array.Empty<string>();
        GUI.Label(new Rect(12, 140, width, 22), _prices ? "Цены и действия" : "Журнал · новые записи сверху");
        if (lines.Length == 0)
            GUI.Label(new Rect(12, 166, width, 24), _prices ? "Нет активных цен" : "Нет событий");
        else DrawLines(lines, width);
        GUI.DragWindow(new Rect(0, 0, _window.width, 22));
    }

    private void Select(bool prices)
    {
        _prices = prices;
        _scroll = Vector2.zero;
    }

    private float[] _heights = [];
    private WeakReference<string[]>? _measured;
    private float _measuredWidth;
    private float _totalHeight;
    private readonly GUIContent _content = new();

    private void DrawLines(string[] lines, float width)
    {
        var textWidth = width - 22;
        if (_measured == null || !_measured.TryGetTarget(out var previous) || previous != lines || _measuredWidth != textWidth)
        {
            if (_heights.Length < lines.Length) Array.Resize(ref _heights, lines.Length);
            _totalHeight = 0;
            for (var i = 0; i < lines.Length; i++)
            {
                _content.text = lines[i];
                _heights[i] = GUI.skin.label.CalcHeight(_content, textWidth) + 4;
                _totalHeight += _heights[i];
            }
            _content.text = "";
            _measured = new WeakReference<string[]>(lines);
            _measuredWidth = textWidth;
        }
        _scroll = GUI.BeginScrollView(new Rect(12, 166, width, _window.height - 178), _scroll,
            new Rect(0, 0, textWidth, _totalHeight));
        var y = 0f;
        for (var i = 0; i < lines.Length; i++)
        {
            GUI.Label(new Rect(0, y, textWidth, _heights[i]), lines[i]);
            y += _heights[i];
        }
        GUI.EndScrollView();
    }
}
