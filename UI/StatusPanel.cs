using System;
using System.Linq;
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
#if TEMPORARY_EFFECTS_TEST
    public Action<TemporaryProbe>? RequestProbe { get; set; }
    public Action<string>? RequestNative { get; set; }
    public Func<string, string>? NativeLabel { get; set; }
    private string[]? _labels;
    private bool _native;
    private Vector2 _nativeScroll;
    private GUIStyle? _effectButton;
    private static readonly (int Number, Game.TemporaryEffectDefinition Definition)[] Batch = TemporaryDefinitions.Catalog.Entries
        .Where(e => e.Definition.CanStart && e is NativeModifier.CatalogEntry or PeriodicEntry or MixedEntry)
        .Select(e => (e switch { PeriodicEntry p => p.Number, MixedEntry m => m.Number, _ => ((NativeModifier.CatalogEntry)e).Number }, e.Definition)).ToArray();
#endif

    public void Reset()
    {
        _visible = false;
        _prices = false;
        _scroll = Vector2.zero;
        _measured = null;
#if TEMPORARY_EFFECTS_TEST
        RequestProbe = null;
        RequestNative = null;
        NativeLabel = null;
        _labels = null;
        _native = false;
        _nativeScroll = Vector2.zero;
#endif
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
        if (Event.current.type == EventType.Repaint)
        {
            var tint = GUI.color;
            try
            {
                GUI.color = new Color(0.07f, 0.08f, 0.10f, 0.97f);
                GUI.DrawTexture(new Rect(2, 22, _window.width - 4, _window.height - 24), Texture2D.whiteTexture);
            }
            finally { GUI.color = tint; }
        }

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
#if TEMPORARY_EFFECTS_TEST
        if (GUI.Button(new Rect(12, 138, width, 24), _native ? "Закрыть каталог" : "Каталог A/B/P/M"))
        {
            _native = !_native;
            _labels = null;
        }
        if (_native && NativeLabel != null)
        {
            _labels ??= Batch.Select(e => $"{e.Number}. {NativeLabel(e.Definition.Id)}").ToArray();
            _effectButton ??= new GUIStyle(GUI.skin.button) { wordWrap = true };
            var row = width < 450 ? 92 : 72;
            var cell = (width - 22) / 3;
            var header = width < 450 ? 64 : 44;
            _nativeScroll = GUI.BeginScrollView(new Rect(12, LinesTop, width, _window.height - LinesTop - 12),
                _nativeScroll, new Rect(0, 0, width - 22, 2 * header + Batch.Length * row));
            GUI.enabled = enabled && RequestProbe != null;
            if (GUI.Button(new Rect(0, 0, cell - 2, header - 2), $"Великаны ({Game.GiantsV1.Seconds} с)", _effectButton)) RequestProbe?.Invoke(TemporaryProbe.Giants);
            if (GUI.Button(new Rect(cell, 0, cell - 2, header - 2), NativeLabel("ProductionBoost"), _effectButton)) RequestProbe?.Invoke(TemporaryProbe.ProductionBoost);
            if (GUI.Button(new Rect(2 * cell, 0, cell, header - 2), NativeLabel("ProductionSlowdown"), _effectButton)) RequestProbe?.Invoke(TemporaryProbe.ProductionSlowdown);
            if (GUI.Button(new Rect(0, header, cell - 2, header - 2), NativeLabel("StrikeDuty"), _effectButton)) RequestProbe?.Invoke(TemporaryProbe.NextStrikeDuty);
            if (GUI.Button(new Rect(cell, header, cell - 2, header - 2), NativeLabel("Strike"), _effectButton)) RequestProbe?.Invoke(TemporaryProbe.Strike);
            if (GUI.Button(new Rect(2 * cell, header, cell, header - 2), "Снять забастовку", _effectButton)) RequestProbe?.Invoke(TemporaryProbe.StopStrike);
            GUI.enabled = enabled && RequestNative != null;
            for (var i = 0; i < Batch.Length; i++)
                if (GUI.Button(new Rect(0, 2 * header + i * row, width - 22, row - 2), _labels[i], _effectButton))
                    RequestNative?.Invoke(Batch[i].Definition.Id);
            GUI.EndScrollView();
            GUI.enabled = enabled;
            GUI.DragWindow(new Rect(0, 0, _window.width, 22));
            return;
        }
#else
        GUI.Label(new Rect(12, 140, width, 22), _prices ? "Цены и действия" : "Журнал · новые записи сверху");
#endif
        if (lines.Length == 0)
            GUI.Label(new Rect(12, LinesTop, width, 24), _prices ? "Нет активных цен" : "Нет событий");
        else DrawLines(lines, width);
        GUI.DragWindow(new Rect(0, 0, _window.width, 22));
    }

    private void Select(bool prices)
    {
#if TEMPORARY_EFFECTS_TEST
        _native = false;
#endif
        _prices = prices;
        _scroll = Vector2.zero;
    }

    private const int LinesTop = 166;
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
        _scroll = GUI.BeginScrollView(new Rect(12, LinesTop, width, _window.height - LinesTop - 12), _scroll,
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
