using System;
using System.Collections.Generic;
using AtS.GGintegration.Game;
using Eremite.Model.Effects;

namespace AtS.GGintegration;

// Numbering follows the published shortlist. M10 is deliberately absent.
internal sealed class MixedEntry(int number, string id, EffectCategory category, bool admitted, string source, params string[] children) : TemporaryEffectEntry(
    new(id, 1, TemporaryEffectCatalog.DurationSeconds, EffectContextType.None,
        static (state, _) => state.Effects == null ? TargetAvailability.Waiting : TargetAvailability.Ready,
        static (_, _) => new TemporaryDefinitions.Probe(), admitted), category, EffectRepeat.Extend,
    new(source, source, source, category == EffectCategory.Buff ? EffectFrame.Green : EffectFrame.Gold, EffectIconSource.Native), random: admitted)
{
    // Keep retired models registered so existing saves can finish their timers.
    private MixedEntry(int code, string source, params string[] children)
        : this(219 + code, $"Mixed{code:00}", EffectCategory.Mixed,
            code is 1 or 2 or 3 or 4 or 5 or 7 or 12 or 13 or 16 or 18, source, children) { }

    public int Number { get; } = number;
    public IReadOnlyList<string> Children { get; } = Array.AsReadOnly(children);

    internal static IEnumerable<Func<TemporaryEffectEntry>> Factories()
    {
        yield return () => new MixedEntry(1, "Farming -25 for Wood +1", "HarvestingRate -25", "PlantingRate -25", "Wood +1");
        yield return () => new MixedEntry(2, "HunterGatherers", "Gatherers Prod +50", "Farm -50", "Clay Pit -50",
            "Greenhouse -50", "Grove -50", "Herb Garden -50", "Plantation -50", "SmallFarm -50",
            "SmallFarm -50 Haunted", "Herb Garden -50 Haunted", "Brineworks -50");
        yield return () => new MixedEntry(3, "Resolve for consumption", "Generous Rations", "Extra Consumption +50");
        yield return () => new MixedEntry(4, "Trade Block for Production Speed", "Trader Interval -50", "Global Production Faster 33");
        yield return () => new MixedEntry(5, "Relic time reduction", "Relic Working TIme -25", "Sacrifice Cost 25 Shorter");
        yield return () => new MixedEntry(6, "Consumption Control for Extra Production", "Consumption Control Block - Without Restrictions", "Global Extra Prod +10");
        yield return () => new MixedEntry(7, "SE Rotting Wood", "SEC Lumber Speed +50", "Rotting Wood Workplace");
        yield return () => new MixedEntry(8, "Queens Sailors", "Hostility +110", "Hostility for Active Routes");
        yield return () => new MixedEntry(9, "Gargoyle Hostility Composite", "Gargoyle Hostility - flat hostility", "Gargoyle Hostility - bonus per religion");
        yield return () => new MixedEntry(11, "Replace Rainpunk Engine - Composite", "Replace Rainpunk Engine - Prod Rate 1 - Cathode",
            "Replace Rainpunk Engine - Prod Rate 2 - Cathode", "Replace Rainpunk Engine - Extra Prod Chance - Cathode", "Engines Blight Rate +20");
        yield return () => new MixedEntry(12, "Royal Guard Training", "More Resolve from Brawling - Institution",
            "More Resolve from Brawling - Hearth", "Trader Assault - 2 more Impatience");
        yield return () => new MixedEntry(13, "Copper For Trees [Parent]", "Copper for each tree", "Crystalized Dew -1");
        yield return () => new MixedEntry(16, "Resolve for Impatience", "Additional Impatience for Death");
        yield return () => new MixedEntry(18, "Hostility for Sales", "Less Resolve from Jerky", "Less Resolve from Pie",
            "Less Resolve from Skewers", "Less Resolve from Biscuits", "Less Resolve from Porridge",
            "Less Resolve from Paste", "Less Resolve from Pickled Goods");
        yield return () => new MixedEntry(239, "CacheHostility", EffectCategory.Buff, true, "Hostility for Caches");
        yield return () => new MixedEntry(240, "LossHostility", EffectCategory.Buff, true, "Hostility for Death");
    }
}
