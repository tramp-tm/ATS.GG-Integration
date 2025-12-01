using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;


namespace AtS.GGintegration;

internal static class PluginConfig
{
    public static ConfigEntry<string> _channelId =BindConfigParam("ChannelId", "37982","Channel ID");
    public  static readonly ConfigEntry<bool> Enable = BindConfigParam("Enable", true, "Enable donation interactive");
    public  static readonly ConfigEntry<bool> Debug = BindConfigParam("DEBUG", false, "DEBUG MODE");
    
    public  static ConfigEntry<int> _bloodFlowerAction = BindConfigParam("BloodFlower", 0, "Spawn blood flower");
    public  static ConfigEntry<int> _giftGold = BindConfigParam("GiftGold", 0, "Get Amber 1/100 of donation amount");
    public  static ConfigEntry<int> _giftGoods1 = BindConfigParam("GiftGoods", 0, "Get random goods 1/10 of donation amount");
    public  static ConfigEntry<int> _giftGoods2 = BindConfigParam("GiftGoodGoods", 0, "Get random goods(increased chance)");
    public  static ConfigEntry<int> _stealFood = BindConfigParam("StealFood", 0, "Steal some food");
    public  static ConfigEntry<int> _stealAllFood = BindConfigParam("StealAllFood", 0, "Steal All food");
    public  static ConfigEntry<int> _giftFood = BindConfigParam("GiftFood", 0, "Gift some food, 1/10 of donation amount");
    public  static ConfigEntry<int> _upResolveImpact = BindConfigParam("BoostMood",0,"Increase the mood of Villager +1");
    public  static ConfigEntry<int> _downResolveImpact = BindConfigParam("WeakMood",0,"Decrease the mood of Villager -1");
    public  static ConfigEntry<int> _destroyRoads = BindConfigParam("DestroyRoads", 0, "Destroy all roads");
    public  static ConfigEntry<int> _destroyBuilding = BindConfigParam("DestroyBuilding", 0, "Destroy random building");
    public  static ConfigEntry<int> _traderArrival = BindConfigParam("TraderArrival", 0, "Force trader arrival");
    public  static ConfigEntry<int> _upQueenImpatience = BindConfigParam("UpQueen", 0, "+1 The Queen's Impatience");
    public static ConfigEntry<int> _downQueenImpatience = BindConfigParam("DownQueen", 0, "-1 The Queen's Impatience");
    public static ConfigEntry<int> _newVillager = BindConfigParam("NewVillager", 0, "1 Newcomers");
    public static ConfigEntry<int> _expelVillager = BindConfigParam("ExpelVillager", 0, "Expel a random settler");

    public static void PrintConfig()
    {
        Plugin.LogInfo($""" """);
    }

    private static ConfigEntry<T> BindConfigParam<T>(string configKey, T defaultValue, string description, string section = PluginInfo.PLUGIN_NAME)
    {
        Plugin.LogInfo($"BindConfigParam {configKey}");
        var bind = Plugin.Instance.Config.Bind<T>(
            section,
            configKey,
            defaultValue,
            description
        );
        return bind;
    }

    public static void Reload()
    {
        Plugin.Instance.Config.Reload();
    }
}