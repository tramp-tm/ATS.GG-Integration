using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AtS.GGintegration.Game;
using AtS.GGintegration.Interaction;
using BepInEx.Configuration;
using UnityEngine;

namespace AtS.GGintegration;

internal sealed class PluginConfig : IDisposable
{
    private readonly Action<string> _warn;
    private readonly object _settingsLock = new();
    private readonly ConfigEntry<string> _channelId;
    private readonly ConfigEntry<bool> _enable;
    private readonly ConfigEntry<bool> _debug;
    private readonly ConfigEntry<string> _keywords;
    private readonly ConfigEntry<KeyCode> _panelKey;
    private readonly (GameAction Action, ConfigEntry<int> Price)[] _prices;
    private volatile InteractionSettings _snapshot;
    private volatile string? _channel;

    public InteractionSettings Snapshot => _snapshot;
    public string? Channel => _channel;
    public bool Enabled { get => _enable.Value; set => _enable.Value = value; }
    public KeyCode PanelKey => _panelKey.Value;
    public string[] PriceLines { get; private set; } = [];

    internal sealed class InteractionSettings(bool debug, InteractionEngine rules, string keywords)
    {
        public bool Debug { get; } = debug;
        public InteractionEngine Rules { get; } = rules;
        private readonly Regex? _filter = BuildFilter(keywords);

        public bool IsInteractive(string? message) => _filter == null || (message != null && _filter.IsMatch(message));

        private static Regex? BuildFilter(string keywords)
        {
            var words = keywords.Split(new[] { ",", ";" }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim()).Where(s => s.Length > 0).Select(Regex.Escape).ToArray();
            if (words.Length == 0) return null;
            return new Regex(@"(?<!\w)(?:" + string.Join("|", words) + @")(?!\w)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
    }

    public PluginConfig(ConfigFile config, Action<string> warn)
    {
        _warn = warn;
        _channelId = config.Bind("GoodGame", "ChannelId", "", "Numeric GoodGame channel ID only, not a name or URL");
        _enable = config.Bind("GoodGame", "Enable", true, "Connect inside settlements");
        _panelKey = config.Bind("GoodGame", "PanelKey", KeyCode.F8, "Toggle the GoodGame status and session log window");
        _debug = config.Bind("GoodGame", "DEBUG", false, "Allow EVERY viewer to simulate payments with !donate");
        _keywords = config.Bind("GoodGame", "InteractionKeywords", "",
            "Require any listed whole keyword in the donation comment (comma-separated, case-insensitive). Leave empty to match by amount only. Also applies to !donate.");

        _prices = DonationCatalog.All.Select(item =>
            (item.Key, config.Bind("Actions", item.Key.ToString(), 0, item.Description))).ToArray();
        _snapshot = new InteractionSettings(_debug.Value, BuildRules(_warn), _keywords.Value);
        ValidateChannel(this, EventArgs.Empty);
        foreach (var entry in _prices) entry.Price.SettingChanged += PricesChanged;
        _debug.SettingChanged += OptionsChanged;
        _keywords.SettingChanged += OptionsChanged;
        _enable.SettingChanged += ValidateChannel;
        _channelId.SettingChanged += ValidateChannel;
    }

    private InteractionEngine BuildRules(Action<string> warn)
    {
        var prices = _prices.Select(p => (p.Action, Price: p.Price.Value)).ToArray();
        var rules = new InteractionEngine(prices, warn);
        PriceLines = prices.Where(p => p.Price != 0).Select(p =>
            p.Price < 0 ? $"{p.Price}   {p.Action} · неверная цена" :
            rules.Winner(p.Price) == p.Action ? $"{p.Price}   {p.Action}" :
            $"{p.Price}   {p.Action} · конфликт: действует {rules.Winner(p.Price)}").ToArray();
        return rules;
    }

    private void PricesChanged(object? sender, EventArgs args)
    {
        // Publish before logging: a listener can change another setting synchronously.
        var warnings = new List<string>();
        lock (_settingsLock)
            _snapshot = new InteractionSettings(_debug.Value, BuildRules(warnings.Add), _keywords.Value);
        foreach (var warning in warnings) _warn(warning);
    }

    private void OptionsChanged(object? sender, EventArgs args)
    {
        lock (_settingsLock)
            _snapshot = new InteractionSettings(_debug.Value, _snapshot.Rules, _keywords.Value);
    }

    private void ValidateChannel(object? sender, EventArgs args)
    {
        lock (_settingsLock)
        {
            var id = _channelId.Value?.Trim();
            if (!_enable.Value) { _channel = null; return; }
            _channel = id != null && Regex.IsMatch(id, @"\A[0-9]+\z") ? id : null;
            if (_channel != null) return;
        }
        _warn("GoodGame: set ChannelId to a numeric channel ID. Connection disabled until corrected.");
    }

    public void Dispose()
    {
        foreach (var entry in _prices) entry.Price.SettingChanged -= PricesChanged;
        _debug.SettingChanged -= OptionsChanged;
        _keywords.SettingChanged -= OptionsChanged;
        _enable.SettingChanged -= ValidateChannel;
        _channelId.SettingChanged -= ValidateChannel;
    }
}
