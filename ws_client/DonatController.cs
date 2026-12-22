using System;
using System.Collections.Generic;
using BepInEx.Configuration;

namespace AtS.GGintegration.ws_client;

internal sealed class DonatController
{
    private readonly GameBridge _bridge = new();
    private readonly PluginConfig _settings;
    private readonly (ConfigEntry<int> Price, Func<int, string?>? Apply)[] _actions;
    private readonly Dictionary<ConfigEntry<int>, (Type Type, string Message)> _failures = new();

    public DonatController(PluginConfig config)
    {
        _settings = config;
        _actions =
        [
            (config.BloodFlower, null), (config.BoostMood, null), (config.WeakMood, null),
            (config.UpQueen, null), (config.DownQueen, null),
            (config.GiftGold, _ => _bridge.GiftGold(1)),
            (config.GiftGoods, _ => _bridge.GiftGoods(10)),
            (config.GiftGoodGoods, _ => _bridge.GiftGoods(10, 2)),
            (config.StealFood, _ => _bridge.StealFood(false)),
            (config.StealAllFood, _ => _bridge.StealFood(true)),
            (config.GiftFood, _ => _bridge.GiftFood(10)),
            (config.DestroyRoads, _ => _bridge.DestroyRoads()),
            (config.DestroyBuilding, amount => _bridge.DestroyBuilding(amount / 100)),
            (config.TraderArrival, _ => _bridge.TraderArrival()),
            (config.NewVillager, _ => _bridge.SpawnVillager()),
            (config.ExpelVillager, _ => _bridge.LeaveVillager())
        ];
    }

    public void Execute(int amount, string user, bool chat)
    {
        if (!_settings.Enable.Value || amount <= 0 || (chat && !_settings.Debug.Value)) return;
        foreach (var (price, apply) in _actions)
        {
            if (price.Value != amount) continue;
            try
            {
                var result = apply?.Invoke(amount);
                if (result == null || result.Length == 0) return;
                _bridge.Notify($"{user}: {result}", result);
                _failures.Remove(price);
            }
            catch (Exception ex)
            {
                var failure = (ex.GetType(), ex.Message);
                if (!_failures.TryGetValue(price, out var previous) || previous != failure)
                    Plugin.LogError(ex);
                _failures[price] = failure;
            }
            return;
        }
    }
}
