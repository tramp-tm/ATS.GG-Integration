using System.Collections.Generic;
using Eremite.Model;

namespace AtS.GGintegration
{
    internal sealed class StrikeWorker
    {
        public static StrikeWorker Current;
        public string DecorationName;
        public static int PopulationSize(Eremite.Services.IStateService owner) => owner.Actors.villagers.Count;
        public static List<StrikeWorker> Population;
        public int Id = 1;
        public bool Eligible = true, ThrowStop;
        public bool Pending { get; set; }
        public static List<StrikeWorker> Candidates(Eremite.Services.IStateService owner, StrikeDuty duty)
        {
            if (Population != null) return Population.FindAll(w => w.Eligible);
            if (Current != null) Current.Duty = duty;
            return Current == null ? [] : [Current];
        }
        public static bool Place(List<StrikeWorker> workers) => workers.Count > 0;
        public void ShareRally(List<StrikeWorker> additions) { }
        public static int Traces;
        public static void Trace(Eremite.Services.IStateService owner, StrikeDuty duty, bool active) => Traces++;
        public string Name => "Тестовый ремесленник";
        public int Starts, Stops;
        public bool Available = true;
        public StrikeDuty Duty;
        public static List<StrikeWorker> Restore(Eremite.Services.IStateService owner, int context) =>
            Population ?? (Current == null ? [] : [Current]);
        public bool Start(int context) { Starts++; return Available; }
        public bool RefreshSite() => Available;
        public bool Disarmed;
        public System.Action BeforeStop;
        public void Disarm() => Disarmed = true;
        public void Stop() { BeforeStop?.Invoke(); Stops++; if (ThrowStop) throw new System.InvalidOperationException(); }
    }
}

namespace Eremite.View.HUD { public class EffectSlot { } }
namespace UnityEngine.UI
{
    public class Image : Object
    {
        public enum Type { Simple, Sliced, Filled }
        public static bool operator ==(Image left, Image right) => ReferenceEquals(left, right) ||
            ReferenceEquals(left, null) && right.DestroyCount > 0 || ReferenceEquals(right, null) && left.DestroyCount > 0;
        public static bool operator !=(Image left, Image right) => !(left == right);
        public override bool Equals(object obj) => ReferenceEquals(this, obj);
        public override int GetHashCode() => base.GetHashCode();
        public Type type;
        public Sprite sprite;
        private Sprite _override;
        public Sprite overrideSprite { get => _override ?? sprite; set => _override = value; }
        public Color color;
    }
}

namespace UnityEngine
{
    using System;
    public readonly record struct Vector3(float x, float y, float z)
    {
        public static Vector3 operator *(Vector3 v, float scale) => new(v.x * scale, v.y * scale, v.z * scale);
    }
    public class Transform
    {
        public Transform parent;
        public Vector3 localScale = new(1, 1, 1);
        public bool IsChildOf(Transform root) => root == this || parent?.IsChildOf(root) == true;
    }
    public class Animator { public Transform transform = new(); }
    public record struct Color(float r, float g, float b, float a = 1);
    public enum TextureFormat { RGBA32 }
    public enum TextureWrapMode { Clamp }
    public class Texture2D : Object
    {
        public static readonly Texture2D whiteTexture = new(1, 1, TextureFormat.RGBA32, false);
        public TextureWrapMode wrapMode;
        public int width, height;
        public Texture2D(int w, int h, TextureFormat format, bool mipChain) { }
    }
    public static class ImageConversion
    {
        public static bool LoadImage(Texture2D tex, byte[] png, bool markNonReadable)
        {
            tex.width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
            tex.height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20));
            return png[0] == 137 && png[1] == 80 && png[2] == 78 && png[3] == 71;
        }
    }
    public class Object
    {
        public string name;
        public int DestroyCount;
        public bool FailDestroy;
        public static void Destroy(Object obj)
        {
            obj.DestroyCount++;
            if (obj.FailDestroy) throw new System.InvalidOperationException("destroy fault");
        }
    }
    public class ScriptableObject : Object
    {
        public static Action<Type> BeforeCreate;
        public static Action<ScriptableObject> Created;
        public static T CreateInstance<T>() where T : ScriptableObject, new()
        {
            BeforeCreate?.Invoke(typeof(T));
            var value = new T();
            Created?.Invoke(value);
            return value;
        }
    }
}

namespace Eremite { public interface IModel { bool IsActive { get; } } }
namespace Eremite.Model
{
    using Eremite.Model.Effects;
    public enum DLCType { None, Frogs }
    public class CatalogTarget : IModel
    {
        public string Name;
        public LocaText displayName = new();
        public string GetNameWithIcon() => $"<sprite name=\"{Name.ToLowerInvariant()}\"> {displayName.Text}";
        public bool IsActive { get; set; } = true;
        public UnityEngine.Sprite icon = new();
        public DLCType dlc;
    }
    public class LocaText
    {
        public string key;
        public static readonly Dictionary<string, string> Locale = new()
        {
            ["Reward_RawProdBonus_TrainingGear_Name"] = "Деревообрабатывающие инструменты",
            ["Reward_Generic_GoodsRawProduction_Description"] = "Производство: {1} — {0} (собирательство, посевы, рыбалка, производство).",
            ["Effect_InstitutionGlobalProductionRate_Name"] = "Доброе здравие",
            ["Effect_InstitutionGlobalProductionRate_Description"] = "Регулярные ванны улучшают самочувствие. Скорость производства увеличена: {0}.",
            ["SeasonalEffect_ProdSpeedForSparkdew_Name"] = "Перегрев",
            ["Effect_GlobalProductionSlower_Generic"] = "Производство замедляется: {0}."
        };
        public virtual string Text => Locale.TryGetValue(key ?? "", out var text) ? text : key;
    }
    public class OverriddenLocaText : LocaText { public override string Text => key; }
    public class LabelModel { }
    public enum EffectRarity { None, Common }
    public class Settings
    {
        public CatalogTarget[] Goods = [], Buildings = [], Professions = [], tags = [];
        public WaterModel[] Waters = [];
        public EffectModel[] effects = [new() { name = "Workers carry more for Tablets", label = new(), overrideIcon = new() }];
        public readonly HashSet<string> Native = new();
        public bool ContainsEffect(string name) => Native.Contains(name);
    }
    public class EffectModel : UnityEngine.ScriptableObject
    {
        public DLCType dlc;
        public string Name => name;
        public LocaText displayName, description;
        public string DisplayName => displayName.Text;
        public string Description => description.Text;
        public string TryFormat(string template, params object[] args) => string.Format(template, args);
        public string GetPercentage(int amount, bool plus, bool minus) =>
            (amount > 0 && plus ? "+" : amount < 0 && minus ? "-" : "") + System.Math.Abs(amount) + "%";
        public bool formatDescription, isPositive, frameColorByPositive;
        public EffectRarity rarity;
        public LabelModel label;
        public UnityEngine.Sprite overrideIcon;
        public UnityEngine.Sprite GetIcon() => overrideIcon ?? GetDefaultIcon();
        public virtual bool IsPerk => true;
        public virtual string GetAmountText() => "";
        public virtual UnityEngine.Sprite GetDefaultIcon() => null;
        public virtual UnityEngine.Color GetTypeColor() => default;
        public virtual bool HasImpactOn(Eremite.Buildings.BuildingModel building) => false;
        public void Apply(EffectContextType type, string model, int id) => OnApply(type, model, id);
        public void Remove(EffectContextType type, string model, int id) => OnRemove(type, model, id);
        public virtual void OnApply(EffectContextType type, string model, int id) { }
        public virtual void OnRemove(EffectContextType type, string model, int id) { }
    }
}

namespace Eremite.Buildings { public class BuildingModel { } }

namespace Eremite.Model.Effects
{
    public enum EffectContextType { None, Villager, ParentEffect }
    public class CompositeEffectModel : EffectModel { public EffectModel[] rewards; }
    public class NeedFulfilledHook : HookLogic { public int amount; public CatalogTarget need; public bool CanBeDrawn() => true; }
    public class ActiveTradeRoutesHook : HookLogic { public int amount; public bool CanBeDrawn() => true; }
    public class ResolveEffectBonusResolveEffectModel : EffectModel { public CatalogTarget model; public int amount; }
    public class HostilityEffectModel : EffectModel { public int amount; }
    public class GlobalProductionRateEffectModel : EffectModel
    {
        public float amount;
        private Services.EffectsState State => Controller.GameController.Instance.GameServices.StateService.Effects;
        public override void OnApply(EffectContextType type, string model, int id) => State.globalProductionRateBonus += amount;
        public override void OnRemove(EffectContextType type, string model, int id) => State.globalProductionRateBonus -= amount;
    }
    public class HookLogic { public bool startWithCurrentValue, isStaticLimit, noRevert; public int limit; public int Type => 6; }
    public class HookState { public int type = 6; public float currentFloatAmount; }
    public class GameTimePassedHook : HookLogic { public float seconds; }
    public class HookedStateTextArg
    {
        public enum HookedStateTextSource { None, RemovalProgressLeftFloat }
        public HookedStateTextSource source;
        public bool asTime;
        public int sourceIndex;
    }
    public class HookedEffectState
    {
        public EffectContextType contextType = EffectContextType.ParentEffect;
        public string contextModel;
        public HookState[] hooks;
        public string model;
        public int contextId;
        public bool isRemovalHook;
    }
    public class GameHookedEffectsState
    {
        public List<HookedEffectState> activeEffects = new(), toAdd = new();
        public List<KeyValuePair<string, int>> toRemove = new();
    }
    public class HookedEffectModel : EffectModel
    {
        public bool clearEffectsOnRemove, showHookedRewardsAsPerks;
        public bool hasRemovalDynamicStatePreview;
        public LocaText removalDynamicPreviewText;
        public HookedStateTextArg[] removalStatePreviewArgs;
        public HookLogic[] hooks, removalHooks;
        public EffectModel[] instantEffects, hookedEffects;
        public bool showInstantRewardsAsPerks, hasRemovalHooks, fireAndRemove;
        public System.Action BeforeImpact, BetweenImpacts, AfterImpact;
        public int Applies, Removes;
        public System.Action BeforeQueueRemoval, AfterQueueRemoval;
        public bool SkipTimer;
        private GameHookedEffectsState Queue => Controller.GameController.Instance.GameServices.StateService.HookedEffects;

        public override void OnApply(EffectContextType type, string model, int id)
        {
            Applies++;
            BeforeImpact?.Invoke();
            if (type == EffectContextType.None) { type = EffectContextType.ParentEffect; model = Name; }
            foreach (var effect in instantEffects)
            {
                if (effect != instantEffects[0]) BetweenImpacts?.Invoke();
                effect.Apply(type, model, id);
            }
            AfterImpact?.Invoke();
            Queue.toAdd.Add(new() { model = Name, contextType = type, contextModel = model, contextId = id });
            if (!SkipTimer) Queue.toAdd.Add(new() { model = Name, contextType = type, contextModel = model, contextId = id, isRemovalHook = true });
        }

        public override void OnRemove(EffectContextType type, string model, int id)
        {
            Removes++;
            foreach (var effect in instantEffects) effect.Remove(type, model, id);
            BeforeQueueRemoval?.Invoke();
            Queue.toRemove.Add(new(Name, id));
            AfterQueueRemoval?.Invoke();
        }
    }
}

namespace Eremite.Controller.Effects { public class HookedEffectsController { } }
namespace Eremite.Characters { public class Actor { } }
namespace Eremite.Characters.Villagers
{
    public class VillagerState
    {
        public int id;
        public bool isAlive = true;
        public string name, profession, carriedGood;
        public Dictionary<string, string> tasksStringStates = new();
    }
    public class VillagerView { public UnityEngine.Animator animator = new(); }
    public class Villager : Actor
    {
        public VillagerState state;
        public VillagerView view = new();
        public UnityEngine.Transform transform = new();
    }
}

namespace Eremite.Services
{
    public class PerksService
    {
        public Dictionary<string, int> Visible = new();
        public int Adds, Removes;
        public sealed class Changes { public int Count; public void OnNext(int _) => Count++; }
        public Changes OnPerksChanged = new();
        public bool IgnoreAdd, Hidden;
        public sealed record Slot(string name, bool hidden, int stacks);
        public List<Slot> SortedPerks => System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(Visible, pair => new Slot(pair.Key, Hidden, pair.Value)));
        public System.Action BeforeChange, AfterChange;
        public bool HasPerk(string name) => Visible.ContainsKey(name);
        public void AddPerk(string name, bool hidden)
        {
            Adds++;
            BeforeChange?.Invoke();
            if (!hidden && !IgnoreAdd) Visible[name] = Visible.GetValueOrDefault(name) + 1;
            AfterChange?.Invoke();
            if (!IgnoreAdd) OnPerksChanged.OnNext(default);
        }
        public void RemovePerk(string name)
        {
            Removes++;
            BeforeChange?.Invoke();
            Visible.Remove(name);
            AfterChange?.Invoke();
            OnPerksChanged.OnNext(default);
        }
    }
    public class VillagersService { public Dictionary<int, Characters.Villagers.Villager> Villagers = new(); }
    public class Conditions { public bool Blight; public bool IsBlightActive() => Blight; }
    public class DlcCheck { public bool HasDLC(DLCType type) => type == DLCType.None; }
    public class EffectsService
    {
        public readonly Dictionary<string, int> Output = new();
        public string FailGood;
        public void GrantRawGoodProduction(string key, int delta)
        {
            if (key == FailGood) throw new System.InvalidOperationException(key);
            Output[key] = Output.GetValueOrDefault(key) + delta;
        }
        public void GrantBuildingPercentageProduction(string key, float delta) { }
        public void GrantBuildingExtraPercentageProduction(string key, float delta) { }
        public void GrantBuildingProductionRate(string key, float delta) { }
        public void GrantRecipesTagPercentageProduction(string key, float delta) { }
        public void GrantRecipesTagProductionRate(string key, float delta) { }
        public void GrantRecipesTagExtraProductionChance(string key, float delta) { }
        public void GrantProfessionCapacity(string key, int delta) { }
        public void GrantProfessionSpeed(string key, float delta) { }
        public float GetActorSpeed(Characters.Actor actor, bool onRoad, float roadFactor) => 0;
        public int GetActorCapacity(Characters.Actor actor) => 0;
        public float GetProductionRate(object building, Characters.Actor actor, object recipe) => 0;
    }
    public class ActorsState { public List<Characters.Villagers.VillagerState> villagers = new(); }
    public class EffectsState
    {
        public List<Replacement> rainpunkEnginePerkReplacementsGlobal = new();
        public class Replacement { public int engineIndex, level; public List<string> perks = []; }
        public List<Eremite.Model.State.TimedGoodsEffectState> goodsPerMin = new(), waterPerMinute = new(), goodsToRemove = new();
        public float globalProductionRateBonus, plantingSpeed, harvestingSpeed, roadsSpeedFactor, offroadSpeedFacotr,
            constructionSpeed, fuelConsumptionSpeed, globalExtraProductionChanceBonus, globalSpeedFactor;
        public int globalBonusCapacity;
    }
    public interface IStateService { int GetUniqueId(); Eremite.Model.Effects.GameHookedEffectsState HookedEffects { get; } EffectsState Effects { get; } ActorsState Actors { get; } }
    public class State : IStateService
    {
        public Eremite.Model.Effects.GameHookedEffectsState HookedEffects { get; } = new();
        public EffectsState Effects { get; } = new();
        public ActorsState Actors { get; } = new();
        public int LastId;
        public int GetUniqueId() => ++LastId;
    }
    public interface IGameModelService
    {
        void Register(EffectModel model);
        EffectModel GetEffect(string name);
    }
    public class GameModelService : IGameModelService
    {
        public readonly Dictionary<string, EffectModel> dynamicEffects = new();
        public int Registrations, Lookups;
        public EffectModel Substitute, LastRegistered;
        public void Register(EffectModel model)
        {
            Registrations++;
            LastRegistered = model;
            dynamicEffects.Add(model.Name, model);
        }
        public EffectModel GetEffect(string name)
        {
            Lookups++;
            return Substitute ?? dynamicEffects[name];
        }
    }
}
