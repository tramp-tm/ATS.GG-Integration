using AtS.GGintegration.Game;
using Eremite.Model.Effects;

namespace AtS.GGintegration;

internal static class TemporaryDefinitions
{
    // Both builds must resolve the same saved models. Only new probe launches differ.
#if TEMPORARY_EFFECTS_TEST
    private const bool EnableProbe = true;
#else
    private const bool EnableProbe = false;
#endif

    internal static readonly TemporaryEffectCatalog Catalog = new([
        static () => new(new("Giants", 1, GiantsV1.Seconds, EffectContextType.None,
                static (_, _) => TargetAvailability.Ready, static (owner, _) => new GiantsImpact(owner)),
            EffectCategory.Mixed, EffectRepeat.Extend,
            new(GiantsV1.Title, GiantsV1.Detail, "GIANT.png"), conflicts: ["Giant"]),
        static () => new(new("Giant", 1, 30, EffectContextType.Villager,
                GiantImpact.Availability, static (owner, id) => new GiantImpact(owner, id!.Value), canStart: EnableProbe),
            EffectCategory.Diagnostic, EffectRepeat.Exclude, null, conflicts: ["Giants"]),
        static () => new ProductionEntry("Production", null),
        // HUD acceptance fixture: launch only from the test panel, restore in both builds.
        static () => new ProductionEntry("WorkshopTempo", new("Effect_InstitutionGlobalProductionRate_Name", "Effect_HearthProductionSpeed_Desc",
            "Workers carry more for Tablets", source: EffectIconSource.Native)),
        static () => new ProductionEntry("ProductionBoost", new("Effect_InstitutionGlobalProductionRate_Name",
            "Effect_InstitutionGlobalProductionRate_Description", "Institution Global Production Rate",
            EffectFrame.Green, EffectIconSource.Native), TemporaryEffectCatalog.DurationSeconds, 0.25f, canStart: true, random: true),
        static () => new ProductionEntry("ProductionSlowdown", new("SeasonalEffect_ProdSpeedForSparkdew_Name",
            "Effect_GlobalProductionSlower_Generic", "TEST Plague of Mosquito",
            EffectFrame.Red, EffectIconSource.Native), TemporaryEffectCatalog.DurationSeconds, -0.25f, canStart: true, random: true),
        .. NativeBatch.Factories(),
        .. PeriodicEntry.Factories(),
        .. MixedEntry.Factories(),
        static () => new(new("Strike", 1, TemporaryEffectCatalog.DurationSeconds, EffectContextType.None,
                static (_, _) => TargetAvailability.Ready, static (owner, _) => new StrikeImpact(owner)),
            EffectCategory.Debuff, EffectRepeat.Refresh,
            new("Забастовка", "Часть поселенцев прекращают работу и устраивают забастовку. " +
                "При повторе к ним присоединяются остальные, а время забастовки обновляется до 3 минут.", "STRIKE.png", EffectFrame.Red)),
        static () => new(new("Probe", 1, 30, EffectContextType.None,
                static (_, _) => TargetAvailability.Ready, static (_, _) => new Probe(), canStart: EnableProbe),
            EffectCategory.Diagnostic, EffectRepeat.Independent, null)]);

    // The existing v1 adapters must keep their identity even when a newer version is offered.
    internal static readonly TemporaryEffectDefinition? ProbeDefinition = Catalog.Saved("ATS.GG-Integration.Probe.v1")?.Definition;
    internal static readonly TemporaryEffectDefinition? ProductionDefinition = Catalog.Saved("ATS.GG-Integration.Production.v1")?.Definition;
    internal static readonly TemporaryEffectDefinition? WorkshopTempoDefinition = Catalog.Saved("ATS.GG-Integration.WorkshopTempo.v1")?.Definition;
    internal static readonly TemporaryEffectDefinition? GiantDefinition = Catalog.Saved("ATS.GG-Integration.Giant.v1")?.Definition;
    internal static readonly TemporaryEffectDefinition? GiantsDefinition = Catalog.Saved("ATS.GG-Integration.Giants.v1")?.Definition;

    // Closed recipe: a binding with no world mutations, then exactly one additive child.
    internal sealed class ProductionEntry(string id, EffectPresentation? hud, float seconds = 30,
        float amount = 0.25f, bool canStart = EnableProbe, bool random = false, params string[] conflicts) : TemporaryEffectEntry(
        new(id, 1, seconds, EffectContextType.None,
            static (state, _) => state.Effects != null ? TargetAvailability.Ready : TargetAvailability.Waiting,
            static (_, _) => new Probe(), canStart: canStart),
        hud == null ? EffectCategory.Diagnostic : amount < 0 ? EffectCategory.Debuff : EffectCategory.Buff,
        hud == null ? EffectRepeat.Independent : EffectRepeat.Extend, hud, random: random, conflicts: conflicts)
    {
        public float Amount { get; } = amount is 0.25f or -0.25f ? amount : throw new System.ArgumentOutOfRangeException(nameof(amount));
    }

    internal sealed class Probe : ITemporaryImpact
    {
        public int Applies { get; private set; }
        public int Restores { get; private set; }
        public int Removes { get; private set; }
        public int Releases { get; private set; }

        public void Apply() => Applies++;
        public void Restore() => Restores++;
        public void Remove() => Removes++;
        public void Dispose() => Releases++;
    }
}
