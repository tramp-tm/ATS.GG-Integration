using System.Collections.Generic;
using System.Linq;
using Eremite;
using Eremite.Buildings;
using Eremite.Characters.Villagers;
using Eremite.Model;
using Eremite.Services;
using HarmonyLib;

namespace AtS.GGintegration.ws_client;

public class GameBridge
{
    private readonly StorageService? _storage;

    public GameBridge()
    {
        _storage = GameService.StorageService as StorageService;
    }

    public string? SpawnVillager()
    {
        var races = GameMB.RacesService;
        var villagers = GameMB.VillagersService;
        if (villagers == null || races == null || races.Races == null || races.Races.Length == 0) return null;
        var randomRace = races.GetRandom();
        if (randomRace == null) return null;
        var villager = villagers.SpawnNewVillager(randomRace);
        if (villager == null || villager.raceModel == null || villager.state == null) return null;
        return $"привел нового жителя:{villager.raceModel.displayName} {villager.state.name}";
    }

    public string? LeaveVillager()
    {
        var effects = GameMB.EffectsService;
        var villagers = GameMB.VillagersService;
        if (effects == null || villagers == null || villagers.VillagerCount <= 0) return null;

        effects.BlockVillagerDeathEffect(PluginInfo.PLUGIN_GUID);
        try
        {
            villagers.KillVillagers(1, VillagerLossType.Exile, "DonatController");
        }
        finally
        {
            effects.RemoveVillagerDeathEffectBlock(PluginInfo.PLUGIN_GUID);
        }

        return "выгнал жителя из поселения";
    }

    private List<GoodModel> AvailableGoods(bool food)
    {
        var settings = Serviceable.Settings;
        if (_storage == null || settings == null || settings.Goods == null) return new List<GoodModel>();

        return settings.Goods.Where(model => model != null && model.isActive && model.eatable == food &&
            (food || model.order <= 99999) && !string.IsNullOrEmpty(model.displayName?.key) &&
            !string.IsNullOrEmpty(model.Name) && _storage.GetAmount(model.Name) > 0).ToList();
    }

    public string? StealFood(bool all)
    {
        if (_storage == null) return null;
        var food = AvailableGoods(true);
        if (food.Count == 0) return null;
        if (!all) food = new List<GoodModel> { food.RandomElement() };

        var stolen = new List<string>();
        foreach (var model in food)
        {
            if (model == null || MB.Settings == null) continue;
            var amount = _storage.GetAmount(model.Name);
            if (amount <= 0) continue;
            var good = new Good(model.Name, amount);
            var label = good.ToIconNameString(MB.Settings);
            _storage.Remove(good, StorageOperationType.Other);
            stolen.Add(label);
        }
        if (stolen.Count == 0) return null;
        return all ? "Украл всю еду: ; " + string.Join("; ", stolen) : "украл " + stolen[0];
    }

    private string? Gift(GoodModel model, int amount, string prefix)
    {
        if (_storage == null || model == null || string.IsNullOrEmpty(model.Name) || MB.Settings == null) return null;
        var good = new Good(model.Name, amount);
        var message = prefix + good.ToIconNameString(MB.Settings);
        _storage.Store(good, StorageOperationType.Other);
        return message;
    }

    public string? GiftFood(int amountToAdd)
    {
        var food = AvailableGoods(true);
        return food.Count == 0 ? null : Gift(food.RandomElement(), amountToAdd, "принёс немного еды: ");
    }

    public string? GiftGoods(int amountToAdd, int rare = 1)
    {
        var goods = AvailableGoods(false);
        return goods.Count == 0 ? null : Gift(goods.RandomElement(), amountToAdd, "Прислал товары: ");
    }

    public string? GiftGold(int amountToAdd)
    {
        var settings = Serviceable.Settings;
        return settings == null ? null : Gift(settings.tradeCurrency, amountToAdd, "передал ");
    }

    public string? DestroyRoads()
    {
        var roads = GameMB.BuildingsService?.Roads;
        if (roads == null || roads.Count == 0) return null;

        // Removal callbacks can mutate the registry or defer deletion.
        foreach (var entry in roads.ToList())
        {
            if (entry.Value != null && roads.TryGetValue(entry.Key, out var road) && road == entry.Value)
                road.Remove(false);
        }

        return roads.Count == 0 ? "уничтожил все дороги" : null;
    }

    public string? DestroyBuilding(int amount)
    {
        var registry = GameMB.BuildingsService?.Buildings;
        if (registry == null || amount <= 0) return null;
        var buildings = registry.Values.Where(building => building != null && building.BuildingModel != null &&
                building.BuildingState != null && building.BuildingModel.canBeRuined &&
                building.CanBeDestroyedByRandomEffects() && building.IsFinished())
            .ToList().Shuffle().Take(amount).ToList();

        var destroyed = new List<string>();
        foreach (var building in buildings)
        {
            if (building == null || building.BuildingModel == null || building.BuildingState == null) continue;
            var ruin = building.BuildingModel.ruin;
            if (ruin == null) continue;

            var name = building.BuildingModel.AggregationName;
            var field = building.Field;
            var rotation = building.BuildingState.rotation;
            var mirror = building.BuildingState.isMirrored;
            var creator = new BuildingCreator();
            building.Remove(false);
            if (ruin != null && creator.CreateCompletedBuilding(ruin, field, rotation, mirror) != null)
                destroyed.Add(name);
        }
        return destroyed.Count == 0 ? null : "разрушил " + destroyed.Join();
    }

    public string? TraderArrival()
    {
        var trade = GameMB.TradeService;
        if (trade == null) return null;
        trade.ForceRandomTraderArrival();
        return "призвал торговца";
    }

    public void Notify(string message, string description)
    {
        if (message != null)
            Serviceable.NewsService?.PublishNews(message, description);
    }
}
