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

    private static readonly StorageService Storage = GameService.StorageService as StorageService;

    private static List<GoodModel> _allGoods = null;

    private static readonly Dictionary<ConfigEntry<int>, Func<int, string>> DonatActions =
        new Dictionary<ConfigEntry<int>, Func<int, string>>();

    static DonatController()
    {
        if (_allGoods == null)
        {
            List<GoodModel> list = new List<GoodModel>();
            foreach (var good in Serviceable.Settings.Goods) list.Add(good);
            _allGoods = list;
            ProceedGoods();
        }

        DonatActions.Add(PluginConfig._bloodFlowerAction, null);
        DonatActions.Add(PluginConfig._giftGold, amount => GiftGold(amount / 20));
        DonatActions.Add(PluginConfig._giftGoods1, amount => GiftGoods(amount / 10));
        DonatActions.Add(PluginConfig._giftGoods2, amount => GiftGoods(amount / 10, 2));
        DonatActions.Add(PluginConfig._stealFood, amount => StealFood(false));
        DonatActions.Add(PluginConfig._stealAllFood, amount => StealFood(true));
        DonatActions.Add(PluginConfig._giftFood, amount => GiftFood(amount / 10));
        DonatActions.Add(PluginConfig._upResolveImpact, null);
        DonatActions.Add(PluginConfig._downResolveImpact, null);
        DonatActions.Add(PluginConfig._destroyRoads, amount => DestroyRoads());
        DonatActions.Add(PluginConfig._destroyBuilding, amount => DestroyBuilding(amount/100));
        DonatActions.Add(PluginConfig._traderArrival, amount => TraderArrival());
        DonatActions.Add(PluginConfig._upQueenImpatience, null);
        DonatActions.Add(PluginConfig._downQueenImpatience, null);
        DonatActions.Add(PluginConfig._newVillager, amount => SpawnVillager());
        DonatActions.Add(PluginConfig._expelVillager, amount => LeaveVillager());
    }

    private static void ProceedGoods()
    {
        if (_allGoods == null)
        {
            Plugin.LogInfo("GameMB.RacesService.GetRandom...");
            _allGoods = new List<GoodModel>();
        }

        _allGoods = _allGoods.Where(good => good.isActive && !string.IsNullOrEmpty(good.displayName.key)).ToList();
    }

    private static string SpawnVillager()
    {
        var randomRace = GameMB.RacesService.GetRandom();
        var villager = GameMB.VillagersService.SpawnNewVillager(randomRace);
        return $"{villager.raceModel.displayName} {villager.state.name}";
    }

    private static string LeaveVillager()
    {
        try
        {
            GameMB.EffectsService.BlockVillagerDeathEffect(PluginInfo.PLUGIN_GUID);
            GameMB.VillagersService.KillVillagers(1, VillagerLossType.Exile, "DonatController");
            GameMB.EffectsService.RemoveVillagerDeathEffectBlock(PluginInfo.PLUGIN_GUID);
        }
        catch (Exception e)
        {
            Plugin.LogWarning($"Exception LeaveVillager... {e}");
            throw;
        }

        return "";
    }

    private static string GiftGoods(int amountToAdd, int rare = 1)
    {
        //roll chance
        var chance = RNG.Float(0, 1);
        var maxOrder = Calc(chance, rare);

        GoodModel goodModel = _allGoods.FindAll(model => model.order <= maxOrder).RandomElement();

        var good = new Good(goodModel.Name, amountToAdd);

        Storage.Store(good, StorageOperationType.Other);
        return good.ToIconNameString(MB.Settings) + $"  {chance} / {maxOrder}";
    }

    private static string GiftFood(int amountToAdd)
    {
        
        //roll chance
        var chance = RNG.Float(0f,0.59f); // еда начинается со 120, это примерно дапазон [0-0,59]
        var maxOrder = Calc(chance, 2);
            
        GoodModel good = _allGoods.FindAll(model => model.order <= maxOrder && model.eatable)
            .RandomElement();

        var food = new Good(good.Name, amountToAdd);

        Storage.Store(food, StorageOperationType.Other);
        return food.ToIconNameString(MB.Settings) + $"  {chance} / {maxOrder}";

    }

    private static string StealFood(bool all)
    {
        if (all)
        {
            var  goodmodels = _allGoods.FindAll(model => model.eatable)
                .Where(model => Storage.GetAmount(model.Name) > 0)
                .ToList();
            foreach (var model in goodmodels)
            {
                var goods = new Good(model.Name, Storage.GetAmount(model.Name));
                Storage.Remove(goods, StorageOperationType.Other);
            }
                return "";
        }else
        {
            GoodModel goodmodel = _allGoods
                .Where(model => model.eatable)
                .Where(model => Storage.GetAmount(model.Name) > 0)
                .RandomElement();

            var currentAmount = GameMB.TrendsService.GetGoodAmount(goodmodel.Name);
            var amountToSteal = currentAmount;
            // var amountToSteal = RNG.Int(0, currentAmount);
            // var amountToSteal = Math.Min(currentAmount, currentAmount);
            
            var goods = new Good(goodmodel.Name, amountToSteal);
            Storage.Remove(goods, StorageOperationType.Other);
            return goods.ToString();
        }
    }

    private static int Calc(float chance, int i)
    {
        var order = 0;
        if (i == 0)
        {
            return 0;
        }
        else if (i == 1)
        {
            const float a = 0.6f, b = 0.7f, c = 0.03f, d = -0.08f;
            var x = chance;
            var y = (Math.Pow(x - d, -1f / b) - a) / c; // Range 0--1000
            order = (int)y;
        }
        else if (i == 2)
        {
            const float a = 0.999997f, b = 6700f, c = 0.00000066f, d = -0.01f;
            var x = chance;
            var y = (Math.Pow(x - d, -1f / b) - a) / c; // Range 0--1000
            order = (int)y;
        }

        return order < 0 ? 0 : order;
    }

    private static string GiftGold(int amountToAdd)
    {
        var amber = new Good(Serviceable.Settings.tradeCurrency.Name, amountToAdd);
        Storage.Store(amber, StorageOperationType.Other);
        return amber.ToString();
    }

    private static string DestroyRoads()
    {
        while (GameMB.BuildingsService.Roads.Count > 0)
        {
            for (int index = 0; index < 30 && GameMB.BuildingsService.Roads.Count > 0; ++index)
                GameMB.BuildingsService.Roads.First<KeyValuePair<int, Road>>().Value.Remove(false);
            // await Eremite.Tasks.Yield(floodController.GetDestroyToken());
        }

        return "";
    }

    private static string DestroyBuilding(int amount)
    {
        var buildings = GameMB.BuildingsService.Buildings.Values
            .Where<Building>(building =>
                building.BuildingModel.canBeRuined && building.CanBeDestroyedByRandomEffects() && building.IsFinished())
            .ToList<Building>().Shuffle().Take(amount).ToList();

        foreach (var building in buildings)
        {

            if ( (UnityEngine.Object) null ==  (UnityEngine.Object) building.BuildingModel.ruin)
            {
               continue;
            }

            building.Remove(false);
            new BuildingCreator().CreateCompletedBuilding((BuildingModel)building.BuildingModel.ruin, building.Field,
                building.BuildingState.rotation, building.BuildingState.isMirrored);
        }
        return buildings.ToString();
    }

    private static string TraderArrival()
    {
        GameMB.TradeService.ForceRandomTraderArrival();
        return "";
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

    private static Func<int, string>? GetDonatActions(string interactiveKey)
    {
        Plugin.LogInfo("GetDonatActions 1...");

        if (PluginConfig.Enable.Value)
        {
            var action = DonatActions
                .FirstOrDefault(e => e.Key.Definition.Key == interactiveKey && e.Value != null);
            return action.Value;
        }

        return null;
    }

    public static void Donat(int amount, string message, string user)
    {
        try
        {
                Plugin.LogInfo($"Donat текст: {message}");
            
            //начало
            // if (!message.StartsWith("!")) return;
            //где угодно 
            var match = Regex.Match(message, @"!(\w+)");
            if (!match.Success) return;
            
            try
            {
                // var textCmd = message.Split(' ')[0];
                // textCmd = textCmd.Substring(1, textCmd.Length - 1);
                
                
                var textCmd =  match.Groups[1].Value;
                
                
                
                Plugin.LogInfo($"Команда в сообщении: {textCmd}, сумма {amount}");

                var interactive = DonatActions
                    .Where(e => e.Key.Value > 0)
                    .Where(e => e.Key.Definition.Key == textCmd && amount >= e.Key.Value)
                    .Select(e => e.Key.Definition.Key)
                    .FirstOrDefault();

                
                if (interactive == null) return;
                Plugin.LogInfo($"interactive найден: {interactive}");
                
                var func = GetDonatActions(interactive);

                if (func == null) return;
                Plugin.LogInfo($"Вызов функции: {func.Method.Name}");

                // ВАЖНО: выполняем команду в Unity main thread
                Plugin.RunOnMainThread(() =>
                {
                    string description = func(amount);
                     Plugin.LogInfo($"результат команды: {description}");
                    
                    Notify($"By {user}: {interactive}", description);
                });
            }
            catch (Exception e)
            {
                Plugin.LogWarning(e);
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

    private static void Notify(string message, string description)
    {
        if (message != null)
            Serviceable.NewsService.PublishNews(message, description);
    }
}