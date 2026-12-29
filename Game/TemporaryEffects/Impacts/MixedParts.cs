using System;
using System.Linq;
using AtS.GGintegration.Game;
using Eremite;
using Eremite.Controller;
using Eremite.Model;
using Eremite.Model.Effects;
using Eremite.Services;

namespace AtS.GGintegration;

// Borrow immutable native leaves. The wrapper, not the cornerstone, owns the HUD and saved hook pair.
internal sealed class MixedParts(EffectModel? source, EffectModel[] leaves, string mechanic)
{
    private const string Wood = "[Mat Raw] Wood";
    private const float FarmingPenalty = -0.25f;

    private static bool RootsMatch(EffectModel[] parts) => parts.Length == 3 &&
        parts[0] is HarvestingRateEffectModel { amount: FarmingPenalty } &&
        parts[1] is PlantingRateEffectModel { amount: FarmingPenalty } &&
        parts[2] is GoodsRawProductionEffectModel { good: { amount: 1, good.Name: Wood } };

    // The old snapshot contains the aggregate, not the current donor parameters.
    public static MixedParts RestoreRoots() => new(null, [], "Mixed01");
    public bool RestoreOnly => source == null;

    private static readonly string[] Farms = ["Homestead", "Clay Pit Workshop", "Greenhouse Workshop", "Grove",
        "Herb Garden", "Plantation", "SmallFarm", "Hallowed SmallFarm", "Hallowed Herb Garden", "Brineworks"];
    private static readonly string[] Meals = ["Jerky Effect", "Pie Effect", "Skewer Effect", "Biscuits Effect",
        "Porridge Effect", "Paste Effect", "Picked Goods Effect"];

    // Validate serialized values, not the numbers embedded in asset names.
    private static bool MatchesV1(string id, EffectModel[] parts) => id switch
    {
        "Mixed01" => RootsMatch(parts),
        "Mixed02" => parts.Length == Farms.Length + 1 && parts[0] is RecipesTagProductionEffectModel { tag.Name: "Gathering Tag", amount: 1f } &&
            parts.Skip(1).Select((part, i) => part is BuildingProductionEffectModel { amount: -0.5f, extraProductionOnly: false } farm &&
                farm.building?.Name == Farms[i]).All(match => match),
        "Mixed03" => parts[0] is GlobalResolveEffectEffectModel { effect: { Name: "Generous Rations", resolve: 5, stacks: true, removedByStack: true } } &&
            parts[1] is ChanceForExtraConsumptionEffectModel { category.Name: "Food Need Category", amount: 0.5f },
        "Mixed04" => parts[0] is TraderIntervalEffectModel { amount: -0.5f } && parts[1] is GlobalProductionRateEffectModel { amount: 0.33f },
        "Mixed05" => parts[0] is RelicsWorkingTimeRateEffectModel { amount: 0.3f, dangerousOnly: false, relicsLabel: null } &&
            parts[1] is HearthSacraficeTimeEffectModel { amount: -0.25f },
        "Mixed06" => parts[0] is ConsumptionControlBlockEffectModel && parts[1] is GlobalExtraProductionChanceEffectModel { amount: 0.1f },
        "Mixed07" => parts[0] is ProductionRateEffectModel { building.Name: "Woodcutters Camp", amount: 0.5f } &&
            parts[1] is WorkplacePerkEffectModel { building.Name: "Woodcutters Camp", perk.Name: "RottingWoodDestroyYield" },
        "Mixed08" => parts[0] is HostilityEffectModel { amount: 110 },
        "Mixed09" => parts[0] is HostilityEffectModel { amount: 120 },
        "Mixed11" => Engine(parts[0], 1) && Engine(parts[1], 3) && Engine(parts[2], 2) && parts[3] is EnginesBlightRateEffectModel { amount: 0.2f },
        "Mixed12" => parts[0] is ResolveEffectBonusResolveEffectModel { amount: 5, model.Name: "Bloodthirst Effect" } &&
            parts[1] is ResolveEffectBonusResolveEffectModel { amount: 5, model.Name: "Bloodthirst Fallback Effect" } &&
            parts[2] is TraderAssaultExtraConsequenceEffectModel { effect: ReputationPenaltyEffectModel { amount: 2 } },
        "Mixed13" => parts[0] is GoodsRawProductionEffectModel { good: { amount: -1, good.Name: "[Metal] Crystalized Dew" } },
        "Mixed16" => parts[0] is AdditionalDeathEffectModel { effect: ReputationPenaltyEffectModel { amount: 0.2f } },
        "Mixed18" => parts.Length == Meals.Length && parts.Select((part, i) => part is ResolveEffectBonusResolveEffectModel { amount: -1 } penalty &&
            penalty.model?.Name == Meals[i]).All(match => match),
        "CacheHostility" or "LossHostility" => parts.Length == 0,
        _ => false
    };

    private static bool Engine(EffectModel part, int level) => part is ReplaceRainpunkEngineEffectModel
        { engineIndex: 0, workshops: not { Length: > 0 } } engine && engine.level == level &&
        engine.perk?.Name == (level == 2 ? "[R] Extra Production Chance - Cathode" : "[R] Production Rate Core - Cathode");

    private sealed class Detail(EffectModel original) : LocaText
    {
        public override string Text => original.Description;
    }

    public static MixedParts? Create(MixedEntry entry, TemporaryEffectModel timer)
    {
        var assets = Serviceable.Settings.effects;
        var source = assets == null ? null : Array.Find(assets, e => e != null && e.Name == entry.Presentation!.Icon);
        if (source == null || source.displayName == null || source.description == null) return null;
        var rewards = source switch
        {
            CompositeEffectModel composite => composite.rewards,
            HookedEffectModel triggered => triggered.instantEffects,
            _ => null
        };
        return Build(entry, timer, source, rewards);
    }

    // A missing composite can be unwrapped only when every v1 child still exists.
    // A parent-owned trigger cannot be inferred from its instant effects.
    public static MixedParts? Restore(MixedEntry entry, TemporaryEffectModel timer)
    {
        if (entry.Definition.Id == "Mixed01") return RestoreRoots();
        var assets = Serviceable.Settings.effects ?? [];
        var children = new EffectModel[entry.Children.Count];
        for (var i = 0; i < children.Length; i++)
        {
            var matches = assets.Where(e => e != null && e.Name == entry.Children[i]).Take(2).ToArray();
            if (matches.Length != 1) return null;
            children[i] = matches[0];
        }
        return Build(entry, timer, null, children);
    }

    private static MixedParts? Build(MixedEntry entry, TemporaryEffectModel timer, EffectModel? source, EffectModel[]? rewards)
    {
        if (rewards == null ||
            rewards.Length != entry.Children.Count || rewards.Any(e => e == null || e is CompositeEffectModel) ||
            !rewards.Select(e => e.Name).SequenceEqual(entry.Children)) return null;

        var leaves = (EffectModel[])rewards.Clone();
        var id = entry.Definition.Id;
        if (id == "Mixed13")
        {
            if (leaves[0] is not HookedEffectModel { instantEffects.Length: 0 } wood ||
                leaves[1] is not GoodsRawProductionEffectModel { good: { amount: -1, good.Name: "[Metal] Crystalized Dew" } } ||
                !AttachTrigger(id, wood, timer)) return null;
            leaves = [leaves[1]];
        }
        else if (id is "Mixed16" or "Mixed18" or "CacheHostility" or "LossHostility")
        {
            if (source is not HookedEffectModel trigger || !MatchesV1(id, leaves) || !AttachTrigger(id, trigger, timer)) return null;
        }
        else if (source != null && source is not CompositeEffectModel) return null;
        if (id is "Mixed08" or "Mixed09")
        {
            // Use the ordinary half of our timer for the variable hostility bonus. A second
            // hooked parent would own a separate save record and could outlive our timer.
            if (leaves[0] is not HostilityEffectModel flat || leaves[1] is not HookedEffectModel
                { hooks.Length: 1, hookedEffects.Length: 1, instantEffects.Length: 0, hasRemovalHooks: false } nested ||
                nested.hookedEffects[0] is not HostilityEffectModel bonus || nested.hooks[0] is not { } hook ||
                (id == "Mixed08" ? hook is not ActiveTradeRoutesHook { amount: 1 } || flat.amount != 110 || bonus.amount != -40
                                 : hook is not NeedFulfilledHook { amount: 1, need.Name: "Religion" } || flat.amount != 120 || bonus.amount != -15)) return null;
            timer.hooks = [hook];
            timer.hookedEffects = [bonus];
            timer.showHookedRewardsAsPerks = false;
            timer.clearEffectsOnRemove = true;
            leaves = [flat];
        }
        if (leaves.Any(e => e is HookedEffectModel) || !MatchesV1(id, leaves)) return null;
        if (source == null) return new MixedParts(null, leaves, id);
        timer.displayName = source.displayName;
        timer.description = new Detail(source) { key = source.description.key };
        timer.overrideIcon = source.overrideIcon ?? timer.overrideIcon;
        return new MixedParts(source, leaves, id);
    }

    // Let the game persist the ordinary tracker beside the existing removal tracker.
    // Only the live resolve modifier follows a gauge; completed rewards survive expiry.
    private static bool AttachTrigger(string id, HookedEffectModel donor, TemporaryEffectModel timer)
    {
        if (donor.hasRemovalHooks || donor.fireAndRemove || donor.hooks?.Length != 1 || donor.hookedEffects?.Length != 1 ||
            donor.hooks[0] is not { limit: 0, noRevert: false } hook || donor.hookedEffects[0] is not { } reward ||
            hook.startWithCurrentValue != (id == "Mixed16")) return false;
        var valid = id switch
        {
            "Mixed13" => hook is GoodProducedHook { cycles: false, good: { amount: 5, good.Name: Wood } } &&
                   reward is GoodsEffectModel { good: { amount: 1, good.Name: "[Metal] Copper Ore" } },
            "Mixed16" => hook is ReputationPenaltyGainedHook { amount: 2 } &&
                   reward is GlobalResolveEffectEffectModel { effect: { resolve: 1, stacks: true, removedByStack: true } },
            "Mixed18" => hook is TraderValueSoldHook { amount: 30 } && reward is HostilityEffectModel { amount: -15 },
            "CacheHostility" => hook is RelicResolvedHook { amount: 1, label.Name: "Label_Relic_Chests", decisionTag: null } &&
                   reward is HostilityEffectModel { amount: -15 },
            "LossHostility" => hook is VillagerDeathHook { amount: 2 } && reward is HostilityEffectModel { amount: -15 },
            _ => false
        };
        if (!valid) return false;
        if (reward is GlobalResolveEffectEffectModel resolve)
        {
            // OnHookReverted calls Remove even after ConsumeAsNonPerk. Never remove a stock perk stack.
            var owned = UnityEngine.ScriptableObject.CreateInstance<TemporaryResolveReward>();
            owned.name = timer.Name + ".Resolve";
            owned.effect = resolve.effect;
            reward = owned;
        }
        timer.hooks = [hook];
        timer.hookedEffects = [reward];
        timer.showHookedRewardsAsPerks = false;
        timer.clearEffectsOnRemove = id == "Mixed16";
        return true;
    }

    public bool Available(TemporaryEffectModel timer)
    {
        var services = GameController.Instance.GameServices;
        if (services.EffectsService == null || source == null || leaves.Any(e => e == null) || !MatchesV1(mechanic, leaves) ||
            (source.dlc != DLCType.None && Serviceable.DLCsService?.HasDLC(source.dlc) != true) ||
            string.IsNullOrWhiteSpace(timer.DisplayName) || string.IsNullOrWhiteSpace(timer.Description)) return false;
        return mechanic switch
        {
            "Mixed03" => services.ResolveService != null,
            "Mixed13" => services.StorageService != null,
            "Mixed16" => services.ResolveService != null && services.VillagersService != null,
            "Mixed18" => services.HostilityService != null && services.ResolveService != null && services.TradeService?.IsTradingBlocked() == false,
            "CacheHostility" => services.HostilityService != null,
            "LossHostility" => services.HostilityService != null && services.VillagersService != null,
            "Mixed04" => services.TradeService?.IsTradingBlocked() == false,
            "Mixed07" => services.WorkplacesService != null,
            "Mixed08" => services.HostilityService != null && timer.hooks[0] is ActiveTradeRoutesHook routes && routes.CanBeDrawn(),
            "Mixed09" => services.HostilityService != null && timer.hooks[0] is NeedFulfilledHook faith && faith.CanBeDrawn(),
            "Mixed11" => services.RainpunkService != null && services.ConditionsService?.IsBlightActive() == true &&
                (timer.ImpactModel?.Session?.Active(timer.Name) != null || CanReplaceEngine(services.StateService)),
            "Mixed12" => services.TradeService?.IsTradingBlocked() == false && services.RacesService?.Races?.Any(race =>
                race?.needs?.Any(need => need != null && leaves.OfType<ResolveEffectBonusResolveEffectModel>().Any(bonus =>
                    bonus.model != null && (need.effect == bonus.model || need.fallbackEffect == bonus.model))) == true) == true,
            _ => true
        };
    }

    // The game removes the first matching perk name, not the last one added.
    // A prior copy below another replacement would change their order on expiry.
    private bool CanReplaceEngine(IStateService state)
    {
        var slots = state.Effects?.rainpunkEnginePerkReplacementsGlobal;
        if (slots == null) return false;
        for (var i = 0; i < 3; i++)
        {
            if (leaves[i] is not ReplaceRainpunkEngineEffectModel part || part.perk == null ||
                part.workshops is { Length: > 0 } || slots.Any(slot => slot.engineIndex == part.engineIndex &&
                    slot.level == part.level && slot.perks.Contains(part.perk.Name))) return false;
        }
        return true;
    }

    // OnApply/OnRemove bypass perk bookkeeping. Never call Remove on a borrowed perk.
    public void Apply(string parent, int id)
    {
        var count = 0;
        try
        {
            for (; count < leaves.Length; count++) leaves[count].OnApply(EffectContextType.ParentEffect, parent, id);
        }
        catch
        {
            Undo(parent, id, count);
            throw;
        }
    }

    public void Remove(string parent, int id)
    {
        try { RemoveTracked(parent, id, new RemovalProgress()); }
        catch (Exception ex) { Plugin.LogError($"Mixed rollback failed {parent} #{id}: {ex}"); }
    }

    public void RemoveTracked(string parent, int id, RemovalProgress progress)
    {
        if (mechanic == "Mixed01" && !RootsMatch(leaves))
        {
            var services = GameController.Instance.GameServices;
            progress.Undo(3, i =>
            {
                if (i == 2) services.EffectsService.GrantRawGoodProduction(Wood, -1);
                else if (i == 1) services.StateService.Effects.plantingSpeed -= FarmingPenalty;
                else services.StateService.Effects.harvestingSpeed -= FarmingPenalty;
            });
            return;
        }
        if (!MatchesV1(mechanic, leaves)) throw new InvalidOperationException($"Changed v1 donor: {mechanic}");
        progress.Undo(leaves.Length, i => leaves[i].OnRemove(EffectContextType.ParentEffect, parent, id));
    }

    private void Undo(string parent, int id, int count)
    {
        while (count > 0)
        {
            var leaf = leaves[--count];
            try { leaf.OnRemove(EffectContextType.ParentEffect, parent, id); }
            catch (Exception ex) { Plugin.LogError($"Mixed removal failed {parent} #{id} child {count}: {ex}"); }
        }
    }
}

internal sealed class TemporaryResolveReward : GlobalResolveEffectEffectModel
{
    public override bool IsPerk => false;
}
