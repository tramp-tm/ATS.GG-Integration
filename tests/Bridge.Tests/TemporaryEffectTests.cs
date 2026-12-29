using System;
using AtS.GGintegration.Game;
using Eremite.Model.Effects;
using Eremite.Services;

namespace Eremite.Model.Effects
{
    public enum EffectContextType { None, Villager }
}

namespace Eremite.Services
{
    public interface IStateService { int GetUniqueId(); }
}

internal static class TemporaryEffectTests
{
    private sealed class State : IStateService
    {
        public int LastId = 100;
        public int GetUniqueId() => ++LastId;
    }

    private sealed class Probe : ITemporaryImpact
    {
        public int Strength;
        public int Applies, Restores, Removes, Releases;
        public void Apply() => Applies++;
        public void Restore() => Restores++;
        public void Remove() => Removes++;
        public void Dispose() => Releases++;
    }

    private static TemporaryEffectDefinition Definition(float seconds = 30) =>
        new("Probe", 1, seconds, EffectContextType.None, static (_, _) => TargetAvailability.Ready, static (_, _) => new Probe());

    private static TemporaryEffectInstance? Start(this TemporaryEffects effects, string name, EffectContextType context, int? id = null)
    {
        var instance = effects.Reserve(name, context, id, static _ => false);
        instance?.Impact.Apply();
        return instance;
    }

    public static void Run(Action<string, Func<bool>> check)
    {
        static TemporaryEffectEntry Entry(string id, int version = 1, bool current = true, bool random = false,
            double weight = 1, string icon = "test.png", params string[] conflicts) =>
            new(new TemporaryEffectDefinition(id, version, 30, EffectContextType.None,
                    static (_, _) => TargetAvailability.Ready, (_, _) => new Probe { Strength = version }, current),
                EffectCategory.Buff, EffectRepeat.Exclude, new EffectPresentation("Title", "Detail", icon),
                random: random, weight: weight, conflicts: conflicts);

        check("draw: mixed requires explicit opt-in and never borrows a buff", () =>
        {
            TemporaryEffectEntry Mixed(string id, bool random) => new(Entry(id).Definition,
                EffectCategory.Mixed, EffectRepeat.Extend, new("Title", "Detail", "test.png"), random);
            var admitted = Mixed("Pair", true);
            var catalog = new TemporaryEffectCatalog(() => Mixed("Giants", false),
                () => Entry("Buff", random: true), () => admitted);
            return TemporaryEffectSelection.Pick(catalog, EffectCategory.Mixed, _ => true, () => 0) == admitted &&
                TemporaryEffectSelection.Pick(catalog, EffectCategory.Mixed, e => e != admitted, () => 0) == null;
        });
        check("draw: current opted-in IDs only, half-open intervals and renormalization", () =>
        {
            var old = Entry("Rate", current: false);
            var first = Entry("Rate", 2, random: true, weight: 1);
            var second = Entry("Custom", random: true, weight: 3);
            var third = Entry("Other", random: true, weight: 4);
            var catalog = new TemporaryEffectCatalog(() => old, () => Entry("Direct"), () => first, () => second, () => third);
            TemporaryEffectEntry Pick(double roll, TemporaryEffectEntry skip = null) =>
                TemporaryEffectSelection.Pick(catalog, EffectCategory.Buff, e => e != skip, () => roll);
            return Pick(0) == first && Pick(0.124999) == first && Pick(0.125) == second &&
                Pick(0.5) == third && Pick(0.999999) == third && Pick(0.24999, third) == first &&
                Pick(0.25, third) == second && Pick(1) == null && Pick(double.NaN) == null;
        });
        check("draw: empty pool consumes no RNG, large weights do not overflow", () =>
        {
            var one = Entry("One", random: true, weight: double.MaxValue);
            var two = Entry("Two", random: true, weight: double.MaxValue);
            var catalog = new TemporaryEffectCatalog(() => one, () => two);
            var calls = 0;
            double Draw() { calls++; return 0.5; }
            return TemporaryEffectSelection.Pick(catalog, EffectCategory.Debuff, _ => true, Draw) == null &&
                TemporaryEffectSelection.Pick(catalog, EffectCategory.Buff, _ => false, Draw) == null && calls == 0 &&
                TemporaryEffectSelection.Pick(catalog, EffectCategory.Buff, _ => true, Draw) == two && calls == 1 &&
                TemporaryEffectSelection.Pick(catalog, EffectCategory.Buff, e => e == one, Draw) == one;
        });
        check("catalog: restore exact v1 strength while starting v2 only", () =>
        {
            var old = Entry("Rate", current: false);
            var next = Entry("Rate", 2, random: true);
            var catalog = new TemporaryEffectCatalog(() => old, () => next);
            if (catalog.Saved(old.Definition.Name) != old || catalog.Current("Rate") != next ||
                catalog.Saved("ATS.GG-Integration.Rate.v3") != null || catalog.Current("rate") != null ||
                catalog.Errors.Count != 0 || !next.Random || next.Definition.Version != 2) return false;
            using var effects = new TemporaryEffects(new State(), catalog.Saved(old.Definition.Name).Definition,
                catalog.Current("Rate").Definition);
            return effects.Restore(old.Definition.Name, EffectContextType.None, 7)?.Impact is Probe { Strength: 1, Restores: 1, Applies: 0 } &&
                effects.Start(old.Definition.Name, EffectContextType.None) == null &&
                effects.Start(next.Definition.Name, EffectContextType.None)?.Impact is Probe { Strength: 2, Applies: 1 };
        });
        check("catalog: invalid factories isolated; unknown, self and duplicate conflicts blocked", () =>
        {
            var safe = Entry("Safe");
            var catalog = new TemporaryEffectCatalog(() => Entry("NaN", weight: double.NaN),
                () => Entry("Zero", weight: 0), () => Entry("Negative", weight: -1),
                () => Entry("Infinity", weight: double.PositiveInfinity), () => Entry("Missing", icon: " "),
                () => Entry("Link", conflicts: ["Unknown"]), () => Entry("Self", conflicts: ["Self"]),
                () => Entry("Twice", conflicts: ["Safe", "Safe"]), () => Entry("Old", current: false, random: true),
                () => new TemporaryEffectEntry(Definition(float.NaN), EffectCategory.Buff, EffectRepeat.Exclude, null),
                () => new TemporaryEffectEntry(new TemporaryEffectDefinition("Bad", 1, 1, (EffectContextType)999,
                    static (_, _) => TargetAvailability.Ready, static (_, _) => new Probe()), EffectCategory.Buff, EffectRepeat.Exclude, null),
                () => safe);
            return catalog.Errors.Count == 11 && catalog.Current("Safe") == safe && !safe.Random &&
                catalog.Current("Link") == null && catalog.Current("Self") == null && catalog.Current("Twice") == null;
        });
        check("catalog: invalid second current version cannot silently select the first", () =>
        {
            var catalog = new TemporaryEffectCatalog(() => Entry("Rate"), () => Entry("Rate", 2, weight: 0));
            return catalog.Current("Rate") == null && catalog.Errors.Count == 2 &&
                catalog.Saved("ATS.GG-Integration.Rate.v1") != null;
        });
        check("catalog: invalid category, repeat, missing HUD and random probes are rejected", () =>
        {
            bool Rejected(EffectCategory category, EffectRepeat repeat, bool random = false)
            {
                var catalog = new TemporaryEffectCatalog(() => new(Definition(), category, repeat, null, random));
                return catalog.Current("Probe") == null && catalog.Errors.Count == 1;
            }
            return Rejected((EffectCategory)999, EffectRepeat.Exclude) &&
                Rejected(EffectCategory.Diagnostic, (EffectRepeat)999) &&
                Rejected(EffectCategory.Diagnostic, EffectRepeat.Independent, true) &&
                Rejected(EffectCategory.Debuff, EffectRepeat.Exclude);
        });
        check("catalog: ambiguity blocks starts without losing saved names", () =>
        {
            var old = Entry("One", current: false);
            var catalog = new TemporaryEffectCatalog(() => old, () => Entry("One"), () => Entry("Two"), () => Entry("Two", 2));
            return catalog.Errors.Count == 2 && catalog.Current("One") == null && catalog.Current("Two") == null &&
                catalog.Saved(old.Definition.Name) == old && catalog.Saved("ATS.GG-Integration.Two.v2") != null;
        });
        check("temporary: finite positive game seconds only", () =>
        {
            foreach (var seconds in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                try { Definition(seconds); return false; }
                catch (ArgumentOutOfRangeException) { }
            }
            return Definition().Seconds == 30;
        });
        check("temporary: missing target and same-frame repeat create nothing", () =>
        {
            var state = new State();
            var created = 0;
            var model = new TemporaryEffectDefinition("Target", 1, 10, EffectContextType.Villager,
                static (_, id) => id == 7 ? TargetAvailability.Ready : TargetAvailability.Gone, (_, _) => { created++; return new Probe(); });
            using var effects = new TemporaryEffects(state, model);
            return effects.Start(model.Name, model.Context) == null &&
                effects.Start(model.Name, model.Context, 9) == null &&
                effects.Start(model.Name, model.Context, 7) is { TargetId: 7, Key.ContextId: 7 } &&
                effects.Start(model.Name, model.Context, 7) == null && created == 1 && state.LastId == 100;
        });
        check("temporary: restore once without applying, allocating or removing on exit", () =>
        {
            var state = new State();
            var model = Definition();
            using var effects = new TemporaryEffects(state, model);
            var saved = effects.Restore(model.Name, model.Context, 51);
            if (saved != effects.Restore(model.Name, model.Context, 51)) return false;
            var active = effects.Start(model.Name, model.Context);
            effects.Dispose();
            effects.Dispose();
            return saved.Key.ContextId == 51 && saved.TargetId == null && state.LastId == 101 &&
                saved.Impact is Probe { Applies: 0, Restores: 1, Removes: 0, Releases: 1 } &&
                active.Impact is Probe { Applies: 1, Removes: 0, Releases: 1 } &&
                effects.Start(model.Name, model.Context) == null && effects.Restore(model.Name, model.Context, 51) == null;
        });
        check("temporary: only owner removes once, pair stays busy until queue completion", () =>
        {
            var model = new TemporaryEffectDefinition("Target", 1, 10, EffectContextType.Villager,
                static (_, id) => id == 7 ? TargetAvailability.Ready : TargetAvailability.Gone, static (_, _) => new Probe());
            using var a = new TemporaryEffects(new State(), model);
            using var b = new TemporaryEffects(new State(), model);
            var first = a.Start(model.Name, model.Context, 7);
            var other = b.Restore(model.Name, model.Context, 7);
            if (b.Remove(first) || a.CompleteRemoval(first) || !a.Remove(first) || a.Remove(first) ||
                a.Start(model.Name, model.Context, 7) != null || a.Restore(model.Name, model.Context, 7) != null ||
                !a.CompleteRemoval(first) || a.CompleteRemoval(first)) return false;
            var next = a.Start(model.Name, model.Context, 7);
            return next != null && !a.Remove(first) && first.Impact is Probe { Removes: 1, Releases: 1 } &&
                other.TargetId == 7 && other.Impact is Probe { Restores: 1, Removes: 0, Releases: 0 };
        });
        check("temporary: retired model is restorable without new starts", () =>
        {
            var state = new State();
            var model = new TemporaryEffectDefinition("Retired", 1, 10, EffectContextType.None,
                static (_, _) => TargetAvailability.Ready, static (_, _) => new Probe(), canStart: false);
            using var effects = new TemporaryEffects(state, model);
            return effects.Start(model.Name, model.Context) == null && state.LastId == 100 &&
                effects.Restore(model.Name, model.Context, 12).Impact is Probe { Restores: 1, Applies: 0 };
        });
        check("temporary: exact version and unique model names", () =>
        {
            var state = new State();
            var model = Definition();
            try { new TemporaryEffects(state, model, Definition()); return false; }
            catch (ArgumentException) { }
            using var effects = new TemporaryEffects(state, model);
            return model.Name == "ATS.GG-Integration.Probe.v1" &&
                effects.Start("ATS.GG-Integration.Probe.v2", EffectContextType.None) == null && state.LastId == 100;
        });
        check("temporary: independent instances use settlement IDs only after validation", () =>
        {
            var state = new State();
            var model = Definition();
            using var effects = new TemporaryEffects(state, model);
            if (effects.Start(model.Name, EffectContextType.Villager, 8) != null ||
                effects.Start(model.Name, EffectContextType.None, 8) != null) return false;
            var a = effects.Start(model.Name, EffectContextType.None);
            var b = effects.Start(model.Name, EffectContextType.None);
            return a.Owner == state && a.Key == (model.Name, 101) && b.Key == (model.Name, 102) &&
                a.TargetId == null && a.Impact != b.Impact && a.Impact is Probe { Applies: 1 } && b.Impact is Probe { Applies: 1 };
        });
    }
}
