using System;
using System.Collections.Generic;
using Eremite.Buildings;
using Eremite.Characters.Villagers;
using Eremite.Model;
using Eremite.Services;

namespace UnityEngine
{
    public class Object
    {
        public bool Destroyed;
        public static bool operator ==(Object a, Object b) => ReferenceEquals(a, b) ||
            (a is null && b.Destroyed) || (b is null && a.Destroyed);
        public static bool operator !=(Object a, Object b) => !(a == b);
        public override bool Equals(object obj) => ReferenceEquals(this, obj);
        public override int GetHashCode() => base.GetHashCode();
    }
}

namespace BepInEx.Configuration { }
namespace UnityEngine.UIElements.Collections { }
namespace HarmonyLib
{
    static class Extensions
    {
        public static string Join(this List<string> list) => string.Join(", ", list);
        public static List<T> Shuffle<T>(this List<T> list) => list;
        public static T RandomElement<T>(this List<T> list) => list[0];
    }
}

namespace AtS.GGintegration
{
    static class PluginInfo { public const string PLUGIN_GUID = "bridge"; }
}

namespace Eremite.Model
{
    public class Settings : UnityEngine.Object
    {
        public GoodModel[] Goods = [];
        public GoodModel tradeCurrency;
    }
    public class LocaText { public string key = "food"; }
    public class GoodModel : UnityEngine.Object
    {
        public string Name;
        public bool eatable = true, isActive = true;
        public int order;
        public LocaText displayName = new();
    }
    public record Good(string Name, int Amount)
    {
        public string ToIconNameString(Settings settings) => Name + Amount;
    }
    public class RaceModel : UnityEngine.Object { public string displayName = "fox"; }
}

namespace Eremite.Characters.Villagers
{
    public enum VillagerLossType { Exile }
    public class VillagerState { public string name = "Kit"; }
    public class Villager : UnityEngine.Object
    {
        public VillagerState state = new();
        public RaceModel raceModel = new();
    }
}

namespace Eremite.Buildings
{
    public class BuildingModel : UnityEngine.Object
    {
        public bool canBeRuined = true;
        public string AggregationName = "hut";
        public BuildingModel ruin;
    }
    public class BuildingState { public int rotation = 2; public bool isMirrored = true; }
    public class Building : UnityEngine.Object
    {
        public BuildingModel BuildingModel = new() { ruin = new() };
        public BuildingState BuildingState = new();
        public int Field = 7;
        public bool CanBeDestroyedByRandomEffects() => true;
        public bool IsFinished() => true;
        public Action OnRemove;
        public void Remove(bool refund)
        {
            if (Destroyed) throw new Exception("Repeated removal");
            OnRemove?.Invoke();
            Destroyed = true;
            BuildingModel = null;
            BuildingState = null;
            Field = -1;
        }
    }
    public class Road : Building { }
    public class BuildingCreator
    {
        public static (BuildingModel, int, int, bool) Last;
        public static Building Result = new();
        public Building CreateCompletedBuilding(BuildingModel model, int field, int rotation, bool mirror)
        {
            Last = (model, field, rotation, mirror);
            return Result;
        }
    }
}

namespace Eremite.Services
{
    public enum StorageOperationType { Other }
    public class StorageService
    {
        public Dictionary<string, int> Stock = new();
        public int GetAmount(string name) => Stock.GetValueOrDefault(name);
        public void Store(Good good, StorageOperationType type) => Stock[good.Name] = GetAmount(good.Name) + good.Amount;
        public void Remove(Good good, StorageOperationType type) => Stock[good.Name] -= good.Amount;
    }
    public static class GameService { public static StorageService StorageService = new(); }
    public static class Serviceable
    {
        public static Settings Settings = new();
        public static ServicesDouble NewsService = new();
    }
    public class ServicesDouble
    {
        public Dictionary<int, Road> Roads = new();
        public Dictionary<int, Building> Buildings = new();
        public int VillagerCount = 1;
        public RaceModel[] Races = [new()];
        public Villager Spawned = new();
        public int Spawns;
        public RaceModel GetRandom() => Races[0];
        public Villager SpawnNewVillager(RaceModel race) { Spawns++; return Spawned; }
        public string Block;
        public Action Kill;
        public void BlockVillagerDeathEffect(string id) => Block = id;
        public void RemoveVillagerDeathEffectBlock(string id) { if (id == Block) Block = null; }
        public void KillVillagers(int count, VillagerLossType type, string reason) => Kill?.Invoke();
        public int GetGoodAmount(string name) => 0;
        public void ForceRandomTraderArrival() { }
        public void PublishNews(string message, string description) { }
    }
}

namespace Eremite
{
    public static class MB { public static Settings Settings => Serviceable.Settings; }
    public static class GameMB
    {
        public static ServicesDouble BuildingsService = new(), EffectsService = new(), VillagersService = new(),
            RacesService = new(), TrendsService = new(), TradeService = new();
    }
}
