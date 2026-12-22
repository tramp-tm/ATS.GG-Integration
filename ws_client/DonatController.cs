using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using BepInEx.Configuration;
using Eremite;
using Eremite.Buildings;
using Eremite.Characters.Villagers;
using Eremite.Model;
using Eremite.Services;
using HarmonyLib;
using UnityEngine.UIElements.Collections;


namespace AtS.GGintegration.ws_client;

public static class DonatController
{
    private static GameBridge _gameBridge = new GameBridge();

    private static readonly Dictionary<ConfigEntry<int>, Func<int, string>> DonatActions =
        new Dictionary<ConfigEntry<int>, Func<int, string>>();

    static DonatController()
    {
        DonatActions.Add(PluginConfig._bloodFlowerAction, null);
        DonatActions.Add(PluginConfig._upResolveImpact1, null);
        DonatActions.Add(PluginConfig._downResolveImpact1, null);
        DonatActions.Add(PluginConfig._upQueenImpatience, null);
        DonatActions.Add(PluginConfig._downQueenImpatience, null);
        DonatActions.Add(PluginConfig._giftGold, amount => _gameBridge.GiftGold(1));
        DonatActions.Add(PluginConfig._giftGoods1, amount => _gameBridge.GiftGoods(10));
        DonatActions.Add(PluginConfig._giftGoods2, amount => _gameBridge.GiftGoods( 10, 2));
        DonatActions.Add(PluginConfig._stealFood, amount => _gameBridge.StealFood(false));
        DonatActions.Add(PluginConfig._stealAllFood, amount => _gameBridge.StealFood(true));
        DonatActions.Add(PluginConfig._giftFood, amount => _gameBridge.GiftFood(10));
        DonatActions.Add(PluginConfig._destroyRoads, amount => _gameBridge.DestroyRoads());
        DonatActions.Add(PluginConfig._destroyBuilding, amount => _gameBridge.DestroyBuilding(amount/100));
        DonatActions.Add(PluginConfig._traderArrival, amount => _gameBridge.TraderArrival());
        DonatActions.Add(PluginConfig._newVillager, amount => _gameBridge.SpawnVillager());
        DonatActions.Add(PluginConfig._expelVillager, amount => _gameBridge.LeaveVillager());
    }

    public static void PrintSett()
    {
        PluginConfig.PrintConfig();
    }

    private static void GetCommandActions(string text, string username)
    {
        Plugin.LogInfo("GetCommandActions 1...");
        if (!text.StartsWith("!")) return;
        try
        {
            var tarr = text.Split(' ');
            var cmd = tarr[0];
            var amount = int.Parse(tarr[1]);
            Donat(amount, cmd, username);
        }
        catch (Exception e)
        {
            Plugin.LogWarning(e);
        }
    }
    

    public static void Donat(int amount, string message, string user)
    {
        try
        {
            Plugin.LogInfo("GetDonatActions 1...");

            if (PluginConfig._enable.Value)
            {
                Plugin.LogInfo($"Donat {amount} from {user} / текст: {message}");
                var func = DonatActions
                    .Where(e => e.Key.Value > 0)
                    .Where(e => amount == e.Key.Value)
                    .Select(e => e.Value)
                    .FirstOrDefault();

                if (func == null) return;
                Plugin.LogInfo($"Вызов функции: {func.Method.Name}");

                 // ВАЖНО: выполняем команду в Unity main thread
                Plugin.RunOnMainThread(() =>
                {
                    string funcResul = func(amount);
                     Plugin.LogInfo($"результат команды: {funcResul}");
                     _gameBridge.Notify($"{user}: {funcResul}",func.Method.Name);
                });
        }
        }
        catch (Exception e)
        {
            Plugin.LogWarning(e);
        }
    }

    public static void Message(string text, string username)
    {
        Action cmd = null;
        if (PluginConfig.Debug.Value)
        {
            GetCommandActions(text, username);
        }
    }
}