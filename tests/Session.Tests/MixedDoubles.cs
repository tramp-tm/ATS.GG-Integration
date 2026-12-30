using System;
using Eremite.Model;
using Eremite.Model.Effects;

namespace Eremite.Model.Effects
{
    public class RelicResolvedHook : HookLogic { public int amount; public EffectModel label, decisionTag; }
    public class TraderValueSoldHook : HookLogic { public int amount; }
    public class VillagerDeathHook : HookLogic { public int amount; }
    public class ReputationPenaltyGainedHook : HookLogic { public float amount; }
    public class GoodProducedHook : HookLogic { public bool cycles; public GoodRef good; }
    public class GoodsEffectModel : EffectModel { public GoodRef good; }
    public class GoodsRawProductionEffectModel : Doubles.MixedLeaf { public GoodRef good; }
    public class HarvestingRateEffectModel : Doubles.MixedLeaf { public float amount; }
    public class PlantingRateEffectModel : Doubles.MixedLeaf { public float amount; }
    public class AdditionalDeathEffectModel : EffectModel { public EffectModel effect; }
    public class ReputationPenaltyEffectModel : EffectModel { public float amount; }
    public class GlobalResolveEffectEffectModel : EffectModel { public ResolveBonus effect; }
    public class ResolveBonus { public int resolve; public bool stacks, removedByStack; public string Name; }
    public class RecipesTagProductionEffectModel : EffectModel { public CatalogTarget tag; public float amount; }
    public class BuildingProductionEffectModel : EffectModel { public CatalogTarget building; public float amount; public bool extraProductionOnly; }
    public class ChanceForExtraConsumptionEffectModel : EffectModel { public CatalogTarget category; public float amount; }
    public class TraderIntervalEffectModel : EffectModel { public float amount; }
    public class RelicsWorkingTimeRateEffectModel : EffectModel { public float amount; public bool dangerousOnly; public LabelModel relicsLabel; }
    public class HearthSacraficeTimeEffectModel : EffectModel { public float amount; }
    public class ConsumptionControlBlockEffectModel : EffectModel { }
    public class GlobalExtraProductionChanceEffectModel : EffectModel { public float amount; }
    public class ProductionRateEffectModel : EffectModel { public CatalogTarget building; public float amount; }
    public class WorkplacePerkEffectModel : EffectModel { public CatalogTarget building, perk; }
    public class EnginesBlightRateEffectModel : EffectModel { public float amount; }
    public class TraderAssaultExtraConsequenceEffectModel : EffectModel { public EffectModel effect; }
    public class ReplaceRainpunkEngineEffectModel : EffectModel
    {
        public int engineIndex, level;
        public object[] workshops = [];
        public EffectModel perk;
    }
}

namespace Eremite.Services
{
    public class TradeCheck { public bool Blocked; public bool IsTradingBlocked() => Blocked; }
    public class RaceCheck { public RaceCheck[] Races = []; public Need[] needs = []; }
    public class Need { public object effect, fallbackEffect; }
}

namespace Doubles
{
    public class MixedLeaf : EffectModel
    {
        public static MixedLeaf[] Roots(int current) =>
        [
            new HarvestingRateEffectModel { name = "HarvestingRate -25", amount = -0.25f, Current = current },
            new PlantingRateEffectModel { name = "PlantingRate -25", amount = -0.25f, Current = current },
            new GoodsRawProductionEffectModel { name = "Wood +1", Current = current,
                good = new() { amount = 1, good = new() { Name = "[Mat Raw] Wood" } } }
        ];
        public int Current;
        public bool Fail;
        public override void OnApply(EffectContextType type, string model, int id)
        {
            if (Fail) throw new InvalidOperationException(name);
            Current++;
        }
        public int RemoveCalls;
        public bool ThrowBefore, ThrowAfter;
        public override void OnRemove(EffectContextType type, string model, int id)
        {
            RemoveCalls++;
            if (ThrowBefore) throw new InvalidOperationException(name);
            Current--;
            if (ThrowAfter) throw new InvalidOperationException(name);
        }
    }
}
