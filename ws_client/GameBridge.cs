using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using Eremite;
using Eremite.Buildings;
using Eremite.Characters.Villagers;
using Eremite.Model;
using Eremite.Services;
using HarmonyLib;
using UnityEngine.UIElements.Collections;

namespace AtS.GGintegration.ws_client;

public class GameBridge
{
    private static readonly StorageService Storage = GameService.StorageService as StorageService;
    private static List<GoodModel> _allGoods = null;

    public GameBridge()
    {
        if (_allGoods == null)
        {
            List<GoodModel> list = new List<GoodModel>();
            foreach (var good in Serviceable.Settings.Goods) list.Add(good);
            // Plugin.LogInfo("GameMB.RacesService.GetRandom...");
            _allGoods = list;

            _allGoods = _allGoods.Where(good => good.isActive && !string.IsNullOrEmpty(good.displayName.key)).ToList();
        }
    }

    public string SpawnVillager()
    {
        var randomRace = GameMB.RacesService.GetRandom();
        var villager = GameMB.VillagersService.SpawnNewVillager(randomRace);
        return $"привел нового жителя:{villager.raceModel.displayName} {villager.state.name}";
    }

    public string LeaveVillager()
    {
        try
        {
            GameMB.EffectsService.BlockVillagerDeathEffect(PluginInfo.PLUGIN_GUID);
            GameMB.VillagersService.KillVillagers(1, VillagerLossType.Exile, "DonatController");
            GameMB.EffectsService.RemoveVillagerDeathEffectBlock(PluginInfo.PLUGIN_GUID);
        }
        catch (Exception e)
        {
            // Plugin.LogWarning($"Exception LeaveVillager... {e}");
            throw;
        }

        return "выгнал жителя из поселения";
    }

    private Good changeGoods(GoodModel goodModel, int amount, bool increase)
    {
        var good = new Good(goodModel.Name, amount);
        if (increase)
        {
            Storage.Store(good, StorageOperationType.Other);
        }
        else
        {
            Storage.Remove(good, StorageOperationType.Other);
        }
        return good;
    }
    
    public string StealFood(bool all)
    {
        var  eatModels = _allGoods.FindAll(model => model.eatable)
            .Where(model => Storage.GetAmount(model.Name) > 0)
            .ToList();
        
        if (all)
        {
            var ret = "Украл всю еду: ";

            foreach (var model in eatModels)
            {
                var retGood = changeGoods(model, Storage.GetAmount(model.Name),false);
                ret = ret +"; "+ retGood.ToIconNameString(MB.Settings);
            }
            return ret;
        }else
        {
            GoodModel randomGood = eatModels.RandomElement();

            var currentAmount = GameMB.TrendsService.GetGoodAmount(randomGood.Name);
            var amountToSteal = currentAmount;
            // var amountToSteal = RNG.Int(0, currentAmount);
            // var amountToSteal = Math.Min(currentAmount, currentAmount);
            return "украл "+ changeGoods(randomGood,Storage.GetAmount(randomGood.Name),false)
                .ToIconNameString(MB.Settings);
            
            var goods = new Good(randomGood.Name, amountToSteal);
            Storage.Remove(goods, StorageOperationType.Other);
            
        }
    }

    
    public string GiftFood(int amountToAdd)
    {
        var  eatModels = _allGoods.FindAll(model => model.eatable)
            .Where(model => Storage.GetAmount(model.Name) > 0)
            .ToList();
        GoodModel good = eatModels
            .RandomElement();

        var food = new Good(good.Name, amountToAdd);

        Storage.Store(food, StorageOperationType.Other);
        return "принёс немного еды: "+food.ToIconNameString(MB.Settings);
    }

    
    public string GiftGoods(int amountToAdd, int rare = 1)
    {
        var  goodsModels = _allGoods.FindAll(model => !model.eatable)
            .Where(model => Storage.GetAmount(model.Name) > 0)
            .ToList();

        GoodModel goodModel = goodsModels.FindAll(model => model.order <= 99999).RandomElement();

        var retGood = changeGoods(goodModel, amountToAdd,true);
        return "Прислал товары: "+retGood.ToIconNameString(MB.Settings);
    }


    public string GiftGold(int amountToAdd)
    {
        var amber = Serviceable.Settings.tradeCurrency;
        return "передал "+changeGoods(amber, amountToAdd,true)
            .ToIconNameString(MB.Settings);
    }

    public string DestroyRoads()
    {
        while (GameMB.BuildingsService.Roads.Count > 0)
        {
            for (int index = 0; index < 30 && GameMB.BuildingsService.Roads.Count > 0; ++index)
                GameMB.BuildingsService.Roads.First<KeyValuePair<int, Road>>().Value.Remove(false);
            // await Eremite.Tasks.Yield(floodController.GetDestroyToken());
        }

        return "уничтожил все дороги";
    }

    public string DestroyBuilding(int amount)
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
        return "разрушил "+buildings.Select(x => x.BuildingModel.AggregationName).ToList().Join();
        
        // GameMB.BuildingsService.Spawners.Values.First()
    }

    public string TraderArrival()
    {
        GameMB.TradeService.ForceRandomTraderArrival();
        return "призвал торговца";
    }

    public void Notify(string message, string description)
    {
        if (message != null)
            Serviceable.NewsService.PublishNews(message, description);
    }
}