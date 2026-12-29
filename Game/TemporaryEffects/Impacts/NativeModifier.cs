using System;
using System.Linq;
using AtS.GGintegration.Game;
using Eremite;
using Eremite.Controller;
using Eremite.Model;
using Eremite.Model.Effects;
using Eremite.Services;
using UnityEngine;
using static AtS.GGintegration.NativeStat;

namespace AtS.GGintegration;

// These identifiers form part of the save name. Do not rename or retune an existing v1.
internal enum NativeStat
{
    Output, BuildingOutput, BuildingExtra, BuildingSpeed, TagOutput, TagSpeed, TagChance,
    JobCapacity, JobSpeed, Planting, Harvest, Roads, OffRoad, Construction, FuelUse,
    Capacity, DoubleChance, Movement
}

internal sealed class NativeModifier(NativeStat stat, int amount, string key, string titleKey, string descriptionKey, string? scope = null)
{
    public NativeStat Stat { get; } = stat;
    public string Key => Keys[0];
    public string[] Keys { get; private set; } = [key];
    internal NativeModifier Combine(string[] keys) => new(Stat, Amount, Key, titleKey, descriptionKey, Scope) { Keys = keys };
    public int Amount { get; } = amount;
    public string? Scope { get; } = scope;

    public sealed class CatalogEntry(NativeModifier spec, TemporaryEffectDefinition definition,
        EffectCategory category, EffectPresentation hud, int number, string[] conflicts)
        : TemporaryEffectEntry(definition, category, EffectRepeat.Extend, hud, random: definition.CanStart, conflicts: conflicts)
    {
        public NativeModifier Modifier { get; } = spec;
        public int Number { get; } = number;
    }

    public CatalogEntry Entry(bool canStart, int number, int seconds = TemporaryEffectCatalog.DurationSeconds)
    {
        var donor = Stat switch
        {
            Output => "Training Gear +3",
            BuildingOutput or BuildingExtra => "Woodcutters Camp +100",
            BuildingSpeed or TagSpeed => "Institution Global Production Rate",
            TagOutput => "SE Metal Prod Penalty",
            TagChance or DoubleChance => "[TW] Global Extra Prod",
            JobCapacity or Capacity => "Institution Global Capacity",
            JobSpeed => "Workers carry more for Tablets",
            Planting => "PlantingRate +30",
            Harvest => "HarvestingRate +30",
            Roads or OffRoad or Movement => "SE M0_60 Off Roads [Muddy Ground]",
            Construction => "Construction Speed 50",
            FuelUse => "SE FuelRateHostility",
            _ => throw new ArgumentOutOfRangeException(nameof(Stat))
        };
        var positive = Amount > 0;
        var buff = Stat == FuelUse ? !positive : positive;
        var hud = new EffectPresentation(titleKey, descriptionKey, donor, buff ? EffectFrame.Green : EffectFrame.Red, EffectIconSource.Native);
        string Id(string target) => $"{Stat}{string.Concat(target.Where(char.IsLetterOrDigit))}{(positive ? "Plus" : "Minus")}";
        var id = Keys.Length == 1 ? Id(Key) : Stat == Output ? Id("RainWater") : Id(Key + "Variants");
        var conflicts = Keys.Length == 1 ? Array.Empty<string>() : Keys.Select(Id).ToArray();
        return new(this, new(id, 1, seconds, EffectContextType.None,
            static (owner, _) => owner.Effects == null ? TargetAvailability.Waiting : TargetAvailability.Ready,
            (owner, _) => new NativeContribution(owner, this), canStart), buff ? EffectCategory.Buff : EffectCategory.Debuff, hud, number, conflicts);
    }

    // Admission only. Expiry and reload must work even when the asset or feature is unavailable.
    public bool Available()
    {
        var services = GameController.Instance.GameServices;
        if (services.EffectsService == null || (Key is "Blight Post" or "Blight Fuel" &&
            services.ConditionsService?.IsBlightActive() != true)) return false;
        var settings = Serviceable.Settings;
        switch (Stat)
        {
            case Output:
                return settings.Goods != null && Keys.All(target => Array.Exists(settings.Goods, g => g != null && g.Name == target && ((IModel)g).IsActive));
            case BuildingOutput or BuildingExtra or BuildingSpeed:
                return settings.Buildings != null && Array.Exists(settings.Buildings, b => b != null && Keys.Contains(b.Name) && ((IModel)b).IsActive &&
                    (b.dlc == DLCType.None || Serviceable.DLCsService?.HasDLC(b.dlc) == true));
            case JobSpeed or JobCapacity:
                return settings.Professions != null && Array.Exists(settings.Professions, p => p != null && p.Name == Key);
            case TagChance or TagOutput or TagSpeed:
                return settings.tags != null && Array.Exists(settings.tags, t => t != null && t.Name == Key);
            default: return true;
        }
    }

    public Sprite? Icon(Settings settings) => Stat switch
    {
        Output when settings.Goods != null => Array.Find(settings.Goods, g => g != null && g.Name == Key)?.icon,
        BuildingOutput or BuildingExtra or BuildingSpeed when settings.Buildings != null =>
            Array.Find(settings.Buildings, b => b != null && b.Name == Key)?.icon,
        _ => null
    };
}

// The game serializes the aggregate, not a private baseline. Rebind without adding again;
// subtract only our own delta, even when a permanent perk changed during the timer.
internal sealed class NativeContribution(IStateService owner, NativeModifier spec) : ITemporaryImpact, IGroupedRemoval
{
    private int _applied;
    public bool Applied => _applied == spec.Keys.Length;
    public void Apply()
    {
        if (_applied != 0) throw new InvalidOperationException("Duplicate contribution");
        try
        {
            while (!Applied)
            {
                Change(spec.Keys[_applied], spec.Amount);
                _applied++;
            }
        }
        catch
        {
            Rollback();
            throw;
        }
    }
    public void Restore() => _applied = spec.Keys.Length;
    public void Dispose() { }
    public void Remove() => RemoveTracked(new RemovalProgress());

    public void Rollback()
    {
        try { Remove(); }
        catch (Exception ex) { Plugin.LogError($"Native rollback failed {spec.Key}: {ex}"); }
    }

    public void RemoveTracked(RemovalProgress progress)
    {
        var count = _applied;
        _applied = 0;
        progress.Undo(count, i => Change(spec.Keys[i], -spec.Amount));
    }

    private void Change(string target, int units)
    {
        var services = GameController.Instance.GameServices;
        if (!ReferenceEquals(services.StateService, owner)) throw new InvalidOperationException("Stale settlement");
        var native = services.EffectsService;
        var state = owner.Effects;
        var rate = units / 100f;
        // Same Grant calls and signed fields as the corresponding native OnApply/OnRemove.
        switch (spec.Stat)
        {
            case Output: native.GrantRawGoodProduction(target, units); break;
            case BuildingOutput: native.GrantBuildingPercentageProduction(target, rate); break;
            case BuildingExtra: native.GrantBuildingExtraPercentageProduction(target, rate); break;
            case BuildingSpeed: native.GrantBuildingProductionRate(target, rate); break;
            case TagOutput: native.GrantRecipesTagPercentageProduction(spec.Key, rate); break;
            case TagSpeed: native.GrantRecipesTagProductionRate(spec.Key, rate); break;
            case TagChance: native.GrantRecipesTagExtraProductionChance(spec.Key, rate); break;
            case JobCapacity: native.GrantProfessionCapacity(spec.Key, units); break;
            case JobSpeed: native.GrantProfessionSpeed(spec.Key, rate); break;
            case Planting: state.plantingSpeed += rate; break;
            case Harvest: state.harvestingSpeed += rate; break;
            case Roads: state.roadsSpeedFactor += rate; break;
            case OffRoad: state.offroadSpeedFacotr += rate; break;
            case Construction: state.constructionSpeed += rate; break;
            case FuelUse: state.fuelConsumptionSpeed += rate; break;
            case Capacity: state.globalBonusCapacity += units; break;
            case DoubleChance: state.globalExtraProductionChanceBonus += rate; break;
            case Movement: state.globalSpeedFactor += rate; break;
            default: throw new ArgumentOutOfRangeException(nameof(spec.Stat));
        }
    }
}
