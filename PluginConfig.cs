using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AtS.GGintegration.Interaction;
using BepInEx.Configuration;

namespace AtS.GGintegration;

internal sealed class PluginConfig : IDisposable
{
    private readonly Action<string> _warn;
    private readonly object _settingsLock = new();
    private readonly ConfigEntry<string> _channelId;
    private readonly ConfigEntry<bool> _enable;
    private readonly ConfigEntry<bool> _debug;
    private readonly (GameAction Action, ConfigEntry<int> Price)[] _prices;
    private volatile InteractionSettings _snapshot;
    private volatile string? _channel;

    public InteractionSettings Snapshot => _snapshot;
    public string? Channel => _channel;

    internal sealed class InteractionSettings(bool debug, InteractionEngine rules)
    {
        public bool Debug { get; } = debug;
        public InteractionEngine Rules { get; } = rules;
    }

    public PluginConfig(ConfigFile config, Action<string> warn)
    {
        _warn = warn;
        _channelId = config.Bind("GoodGame", "ChannelId", "", "Numeric GoodGame channel ID only, not a name or URL");
        _enable = config.Bind("GoodGame", "Enable", true, "Connect inside settlements");
        _debug = config.Bind("GoodGame", "DEBUG", false, "Allow EVERY viewer to simulate payments with !donate");

        (GameAction, ConfigEntry<int>) Bind(GameAction action, string description) =>
            (action, config.Bind("Actions", action.ToString(), 0,
                $"{description}. Triggering donation amount. 0 = disabled."));

        _prices =
        [
            Bind(GameAction.GiftGold, "Get 1 amber"),
            Bind(GameAction.GiftGoods, "Get 10 units of a random basic resource, such as wood or clay"),
            Bind(GameAction.GiftGoodGoods, "Get 10 units of a random advanced good, such as planks or fabric"),
            Bind(GameAction.StealFood, "Remove the entire stock of one randomly chosen food type"),
            Bind(GameAction.StealAllFood, "Remove all raw and prepared food from storage"),
            Bind(GameAction.GiftFood, "Get 10 units of one random raw or prepared food"),
            Bind(GameAction.DestroyRoads, "Destroy all roads"),
            Bind(GameAction.DestroyBuilding, "Turn one random eligible completed building into a ruin"),
            Bind(GameAction.TraderArrival, "Call a random trader unless the main trader is already visiting"),
            Bind(GameAction.NewVillager, "Add one newcomer"),
            Bind(GameAction.ExpelVillager, "Expel one random settler, never the last")
        ];
        _snapshot = new InteractionSettings(_debug.Value, BuildRules(_warn));
        ValidateChannel(this, EventArgs.Empty);
        foreach (var entry in _prices) entry.Price.SettingChanged += PricesChanged;
        _debug.SettingChanged += DebugChanged;
        _enable.SettingChanged += ValidateChannel;
        _channelId.SettingChanged += ValidateChannel;
    }

    private InteractionEngine BuildRules(Action<string> warn) =>
        new(_prices.Select(p => (p.Action, p.Price.Value)), warn);

    private void PricesChanged(object? sender, EventArgs args)
    {
        // Publish before logging: a listener can change another setting synchronously.
        var warnings = new List<string>();
        lock (_settingsLock)
            _snapshot = new InteractionSettings(_debug.Value, BuildRules(warnings.Add));
        foreach (var warning in warnings) _warn(warning);
    }

    private void DebugChanged(object? sender, EventArgs args)
    {
        lock (_settingsLock)
            _snapshot = new InteractionSettings(_debug.Value, _snapshot.Rules);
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
        _debug.SettingChanged -= DebugChanged;
        _enable.SettingChanged -= ValidateChannel;
        _channelId.SettingChanged -= ValidateChannel;
    }
}
