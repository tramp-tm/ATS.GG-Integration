using System;
using System.Collections.Generic;
using Eremite.Buildings;
using Eremite.Characters.Villagers;
using Eremite.Model;
using Eremite.Services;

namespace UnityEngine
{
    public class Sprite : Object { }
    public static class Random
    {
        public static float value;
        public const int Highest = int.MaxValue;
        public static readonly Queue<int> Rolls = new();
        public static readonly Queue<int> OrePercentages = new();
        public static int Range(int min, int max)
        {
            var draws = min == 25 && max == 51 ? OrePercentages : Rolls;
            int result = draws.Count == 0 ? min : draws.Dequeue();
            if (result == Highest) return max - 1;
            return result >= min && result < max ? result : throw new ArgumentOutOfRangeException();
        }
    }
    public readonly record struct Vector2Int(int x, int y);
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

static class ArrayShuffler
{
    public static T RandomElement<T>(this List<T> list) => list[0];
}

namespace AtS.GGintegration
{
    static class PluginInfo { public const string PLUGIN_GUID = "bridge"; }
}

namespace Eremite.Model
{
    public class Settings : UnityEngine.Object
    {
        public Effects.SpawnOreAroundEffectModel[] effects = [];
        public AltarEffectModel[] altarEffects = [];
        public readonly Dictionary<string, EffectModel> Stones = new();
        public RelicModel[] Relics = [];
        public readonly Dictionary<string, Effects.SpawnBuildingAroundHearth> RelicEffects = new();
        public bool ContainsEffect(string name) => RelicEffects.ContainsKey(name) || Stones.ContainsKey(name);
        public EffectModel GetEffect(string name) => Stones.TryGetValue(name, out var stone) ? stone : RelicEffects[name];
        public GoodModel[] Goods = [];
        public GoodModel tradeCurrency;
        public WorkshopModel[] workshops = [];
        public BlightPostModel[] blightPosts = [];
        public TraderModel[] traders = [];
    }
    public class TraderModel : UnityEngine.Object
    {
        public bool Alive = true, Unlocked = true;
        public GoodRef[] guaranteedOfferedGoods = [];
        public GoodRefWeight[] offeredGoods = [];
    }
    public class GoodRef { public GoodModel good; public int amount = 1; }
    public class GoodRefWeight { public GoodModel good; public int amount = 1, weight = 1; }
    public class GoodsSet { public GoodRef[] goods = []; }
    public class LocaText { public string key = "food"; public string Text; }
    public class TraderModelVisit : UnityEngine.Object { public LocaText displayName = new() { Text = "Zorg" }; }
    public class GoodModel : UnityEngine.Object
    {
        public string Name;
        public bool canBeBurned;
        public float tradingSellValue = 1;
        public bool eatable = true, isActive = true, isOnHUD = true, showStorageAmount = true;
        public int order;
        public LocaText displayName = new();
    }
    public record Good(string Name, int Amount)
    {
        public string ToIconNameString(Settings settings) => $"{Amount} <sprite> {Name}";
    }
    public class RaceModel : UnityEngine.Object
    {
        public LocaText displayName = new() { Text = "fox" };
        public UnityEngine.Sprite icon = new();
    }
}

namespace Eremite.Characters.Villagers
{
    public enum VillagerLossType { Exile }
    public class VillagerState { public string name = "Kit"; public bool isAlive = true; }
    public class Villager : UnityEngine.Object
    {
        public VillagerState state = new();
        public bool Assigned, IsBoundToWorkplace;
        public bool HasWorkplace() => Assigned;
        public RaceModel raceModel = new();
        public Action Kill;
        public void Die(VillagerLossType type, string reason, bool animate, float duration, object sound)
        {
            if (!state.isAlive || type != VillagerLossType.Exile) throw new Exception("invalid exile");
            Kill?.Invoke();
            state.isAlive = false;
        }
    }
}

namespace Eremite.Model.Effects
{
    public class SpawnBuildingAroundHearth : EffectModel
    {
        public BuildingModel[] toSpawn = [];
        public bool Eligible = true;
        public UnityEngine.Vector2Int Field = new(17, 0);
        public bool Fits(BuildingModel model) => Eligible;
        public UnityEngine.Vector2Int FindFieldToSpawn(BuildingModel model) => Field;
    }
}

namespace Eremite.Buildings
{
    public class RelicModel : BuildingModel { public string Name; }
    public class Relic : Building { public RelicState state = new(); }
    public class RelicState { public int currentDynamicEffect; public float nextDynamicEffectChange; }
    public class WorkshopModel : UnityEngine.Object { public WorkshopRecipeModel[] recipes = []; }
    public class BlightPostModel : UnityEngine.Object { public WorkshopRecipeModel[] recipes = []; }
    public class WorkshopRecipeModel : UnityEngine.Object
    {
        public GoodRef producedGood;
        public GoodsSet[] requiredGoods = [];
    }
    public class BuildingModel : UnityEngine.Object
    {
        public bool canBeRuined = true;
        public UnityEngine.Vector2Int size = new(2, 1);
        public string AggregationName = "hut";
        public LocaText displayName = new() { Text = "Хижина" };
        public UnityEngine.Sprite icon = new();
        public BuildingModel ruin;
    }
    public class BuildingState { public int rotation = 2; public bool isMirrored = true; }
    public class Building : UnityEngine.Object, IBroadcaster
    {
        public BuildingModel BuildingModel = new() { ruin = new() };
        public BuildingState BuildingState = new();
        public UnityEngine.Vector2Int Field = new(7, 0);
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
            Field = Constants.Vector2IntNone;
        }
    }
    public class Road : Building { }
    public class BuildingCreator
    {
        public static int Calls;
        public static (BuildingModel, UnityEngine.Vector2Int, int, bool) Last;
        public static Building Result = new();
        public static bool ThrowOnCreate;
        public Building CreateCompletedBuilding(BuildingModel model, UnityEngine.Vector2Int field, int rotation, bool mirror)
        {
            Calls++;
            Last = (model, field, rotation, mirror);
            if (ThrowOnCreate) throw new InvalidOperationException("creator failed");
            return Result;
        }
    }
}

namespace Eremite.Services
{
    public enum ReputationChangeSource { Other }
    public class ReputationDouble
    {
        public int Limit = 14, Calls;
        public float Penalty, LastChange;
        public bool Finished, IgnoreChange;
        public bool IsGameFinished() => Finished;
        public int GetReputationPenaltyToLoose() => Limit;
        public float GetPenaltyLeftToLoose() => Limit - Penalty;
        public void AddReputationPenalty(float amount, ReputationChangeSource source, bool force, string reason)
        {
            if (force || source != ReputationChangeSource.Other || string.IsNullOrEmpty(reason))
                throw new Exception("unexpected reputation change arguments");
            Calls++;
            LastChange = amount;
            if (!IgnoreChange) Penalty = Math.Clamp(Penalty + amount, 0, Limit);
        }
    }

    public enum StorageOperationType { Other }
    public interface IStorageService
    {
        int GetAmount(string name);
        void Store(Good good, StorageOperationType type);
        void Remove(Good good, StorageOperationType type);
    }
    public class StorageService : IStorageService
    {
        public Dictionary<string, int> Stock = new();
        public int GetAmount(string name) => Stock.GetValueOrDefault(name);
        public void Store(Good good, StorageOperationType type) => Stock[good.Name] = GetAmount(good.Name) + good.Amount;
        public Action<Good> BeforeRemove, AfterRemove;
        public void Remove(Good good, StorageOperationType type)
        {
            BeforeRemove?.Invoke(good);
            Stock[good.Name] -= good.Amount;
            AfterRemove?.Invoke(good);
        }
    }
    public static class GameService { public static StorageService StorageService = new(); }
    public static class Serviceable
    {
        public static Settings Settings = new();
        public static ServicesDouble NewsService = new();
    }
    public class TradeService : ServicesDouble
    {
        public bool IsAlive(TraderModel model) => model.Alive;
        public bool IsUnlocked(TraderModel model) => model.Unlocked;
    }
    public class ServicesDouble
    {
        public int Picks;
        public int GetWildcardPicksLeft() => Picks;
        public void GrantWildcardPick(int count) => Picks += count;
        public readonly HashSet<BuildingModel> Known = new();
        public bool IsUnlocked(BuildingModel model) => Known.Contains(model);
        public Dictionary<int, Hearth> Hearths = new();
        public bool Fits(RelicModel model) => true;
        public Dictionary<int, Road> Roads = new();
        public Dictionary<int, Building> Buildings = new();
        public Dictionary<int, Villager> Villagers = new();
        public int Releases;
        public Action BeforeRelease, AfterRelease;
        public void ReleaseFromProfession(Villager villager, bool manual)
        {
            if (!manual || villager == null || !villager.state.isAlive || !villager.Assigned || villager.IsBoundToWorkplace)
                throw new InvalidOperationException("invalid release");
            BeforeRelease?.Invoke();
            villager.Assigned = false;
            Releases++;
            AfterRelease?.Invoke();
        }
        public RaceModel[] Races = [new()];
        public Villager Spawned = new();
        public int Spawns;
        public RaceModel GetRandom() => Races[0];
        public Villager SpawnNewVillager(RaceModel race) { Spawns++; return Spawned; }
        public string Block;
        public void BlockVillagerDeathEffect(string id) => Block = id;
        public void RemoveVillagerDeathEffectBlock(string id) { if (id == Block) Block = null; }
        public int GetGoodAmount(string name) => 0;
        public bool Visiting;
        public TraderModelVisit AssignedTrader;
        public int Arrivals;
        public TraderModelVisit GetNextMainTrader() => AssignedTrader ?? (Arrivals > 0 ? new() : null);
        public bool IsMainTraderInTheVillage() => Visiting;
        public void ForceRandomTraderArrival() => Arrivals++;
        public string News, Tooltip;
        public UnityEngine.Sprite Icon;
        public IBroadcaster Broadcaster;
        public void PublishNews(string message, string description, UnityEngine.Sprite icon = null, IBroadcaster broadcaster = null)
        { News = message; Tooltip = description; Icon = icon; Broadcaster = broadcaster; }
    }
}

namespace Eremite
{
    public interface IBroadcaster { void Focus() { } }
    public class RemoteBroadcaster(System.Action onFocus) : IBroadcaster
    {
        public void Focus() => onFocus();
    }
    public static class Constants { public static readonly UnityEngine.Vector2Int Vector2IntNone = new(-1, -1); }
    public class StateDouble { public WorldDouble World = new(); public StoneState Cornerstones = new(); }
    public class BlueprintDouble { public BuildingModel building = new(); }
    public class BiomeDouble
    {
        public BiomeDouble Blueprints => this;
        public BlueprintDouble[] wildcards = [];
    }
    public static class MB
    {
        public static Settings Settings => Serviceable.Settings;
        public static StoneServices TwitchService = new();
        public static ServicesDouble MetaConditionsService = new();
    }
    public static class GameMB
    {
        public static BiomeDouble BiomeService = new();
        public static StoneServices Biome = new(), CalendarService = new(), PerksService = new(), CornerstonesService = new();
        public static ServicesDouble GameContentService = new();
        public static ReputationDouble ReputationService;
        public static StateDouble StateService = new();
        public static float GameTime;
        public static ServicesDouble FitnessService = new();
        public static object GameBlackboardService = new();
        public static MapDouble MapService = new();
        public static MapDouble GladesService => MapService;
        public static MapDouble SpringsService => MapService;
        public static MapDouble OreService => MapService;
        public static MapDouble GameInputService => MapService;
        public static ServicesDouble BuildingsService = new(), EffectsService = new(), VillagersService = new(),
            RacesService = new(), TrendsService = new(), TradeService = new TradeService();
    }
}
