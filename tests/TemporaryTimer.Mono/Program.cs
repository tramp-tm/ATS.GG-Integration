using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Eremite;
using Eremite.Buildings;
using Eremite.Characters;
using Eremite.Controller;
using Eremite.Controller.Effects;
using Eremite.Model.Effects;
using Eremite.Model.State;
using Eremite.Services;
using UniRx;

// Only replace the Unity frame subscription. Creation, firing and disposal use game code.
internal sealed class ManualMonitor : GameTimePassedHooksMonitor
{
    public readonly List<GameTimePassedTracker> Timers = new List<GameTimePassedTracker>();
    protected override void AddHandle(GameTimePassedTracker tracker) => Timers.Add(tracker);
}

internal static partial class Program
{
    private sealed class NativeTimer : HookedEffectModel { public override bool IsPerk => false; }
    private sealed class NativeRate : GlobalProductionRateEffectModel { public override bool IsPerk => false; }
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly MethodInfo Step = typeof(GameTimePassedTracker).GetMethod("Update", Private,
        null, new[] { typeof(float) }, null);
    private static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
    private static void Set(object obj, string field, object value) => obj.GetType().GetField(field, Private).SetValue(obj, value);
    private static void Name(SO obj, string name) => typeof(SO).GetField("cachedName", Private).SetValue(obj, name);
    private static void Check(bool success, string message)
    {
        if (!success) throw new Exception(message);
        Console.WriteLine("PASS " + message);
    }

    private static MethodInfo apiSetup;
    private static bool SkipUnityLog() => false;
    private static bool FixtureAlive(UnityEngine.Object __0, ref bool __result)
    {
        // The Mono fixtures are managed-only; Unity has no native counterpart to query.
        if (!(__0 is Eremite.Model.EffectModel || __0 is Eremite.Model.LabelModel || __0 is UnityEngine.Sprite ||
            __0 is Hearth || __0 is Decoration || __0 is Eremite.Characters.Villagers.Villager ||
            __0 is Storage || __0 is Workshop || __0 is BuildingStorage || __0 is Eremite.Model.GoodModel || __0 is Eremite.Model.WaterModel)) return true;
        __result = true;
        return false;
    }

    // No Unity localization service in this harness. Keep the actual game formatter and Description getter.
    private static bool FixtureText(Eremite.Model.LocaText __instance, ref string __result)
    {
        switch (__instance.key)
        {
            case "Effect_InstitutionGlobalProductionRate_Name": __result = "Доброе здравие"; break;
            case "SeasonalEffect_ProdSpeedForSparkdew_Name": __result = "Перегрев"; break;
            case "Effect_InstitutionGlobalProductionRate_Description": __result = "Регулярные ванны улучшают самочувствие. Скорость производства увеличена: {0}."; break;
            case "Effect_GlobalProductionSlower_Generic": __result = "Производство замедляется: {0}."; break;
            default: return true;
        }
        return false;
    }

    private static bool legacy;
    private static void Main(string[] args)
    {
        legacy = args.Contains("--legacy-duration");
        new HarmonyLib.Harmony("GG.Timer.Tests.Locale").Patch(typeof(Eremite.Model.LocaText).GetProperty("Text").GetGetMethod(),
            prefix: new HarmonyLib.HarmonyMethod(typeof(Program).GetMethod("FixtureText", Static)));
        // Standalone Mono has no Unity native logging backend.
        DebugModes.DeepLogs = false;
        DebugModes.Assertions = false;
        new HarmonyLib.Harmony("GG.Timer.Tests.Assets").Patch(typeof(UnityEngine.Object).GetMethod("IsNativeObjectAlive", Static),
            prefix: new HarmonyLib.HarmonyMethod(typeof(Program).GetMethod("FixtureAlive", Static)));
        if (args.Contains("--ats-api"))
        {
            var api = Assembly.LoadFrom("API.dll");
            apiSetup = api.GetType("ATS_API.Fixes.GameLoader_Fixes", true).GetMethod("HookedEffectsController_SetUp");
            var info = api.GetType("ATS_API.APILogger", true).GetMethod("LogInfo", Static | BindingFlags.Public,
                null, new[] { typeof(string) }, null);
            var harmony = new HarmonyLib.Harmony("GG.Timer.Tests.API");
            var monitorPrefix = api.GetType("ATS_API.Effects.CustomHookedEffectManager", true)
                .GetMethod("HookedEffectsController_GetMonitorFor_PrePatch", Static);
            harmony.Patch(typeof(HookedEffectsController).GetMethod("GetMonitorFor", Private | BindingFlags.Public),
                prefix: new HarmonyLib.HarmonyMethod(monitorPrefix));
            harmony.Patch(info,
                prefix: new HarmonyLib.HarmonyMethod(typeof(Program).GetMethod("SkipUnityLog", Static)));
        }
        var plugin = Assembly.LoadFrom("ATS.GG-Integration.dll");
        var testBuild = !args.Contains("--restore-only");
        var definitions = plugin.GetType("AtS.GGintegration.TemporaryDefinitions", true);
        foreach (var id in new[] { "Giants", "Giant", "Production", "WorkshopTempo", "Probe" })
        {
            var definition = definitions.GetField(id + "Definition", Static).GetValue(null);
            var type = definition.GetType();
            Check((string)type.GetProperty("Name").GetValue(definition) == "ATS.GG-Integration." + id + ".v1" &&
                (float)type.GetProperty("Seconds").GetValue(definition) == (id == "Giants" ? 180 : 30) &&
                (EffectContextType)type.GetProperty("Context").GetValue(definition) ==
                    (id == "Giant" ? EffectContextType.Villager : EffectContextType.None) &&
                (bool)type.GetProperty("CanStart").GetValue(definition) == (testBuild || id == "Giants"),
                "v1 identity, duration, context and launch policy: " + id);
        }
        Check(plugin.GetManifestResourceNames().Contains("GIANT.png") && plugin.GetManifestResourceNames().Contains("Frame.png") &&
            (plugin.GetType("AtS.GGintegration.UI.StatusPanel", true).GetProperty("RequestProbe") != null) == testBuild &&
            (plugin.GetType("AtS.GGintegration.TemporaryProbe") != null) == testBuild, "embedded icon and diagnostic panel boundary");
        var prefix = plugin.GetType("AtS.GGintegration.Plugin").GetMethod("PreserveTemporaryExtension", Static);
        var slot = typeof(Eremite.View.HUD.EffectSlot);
        var setup = slot.GetMethod("SetUpFrame", Private);
        var framePatch = plugin.GetType("AtS.GGintegration.Plugin").GetMethod("SetTemporaryFrame", Static);
        new HarmonyLib.Harmony("GG.Timer.Tests.Frame").Patch(setup, postfix: new HarmonyLib.HarmonyMethod(framePatch));
        var emptySlot = Empty<Eremite.View.HUD.EffectSlot>();
        Set(emptySlot, "disableFrameColoring", true);
        setup.Invoke(emptySlot, null);
        Check(HarmonyLib.Harmony.GetPatchInfo(setup).Postfixes.Any(p => p.PatchMethod == framePatch), "native EffectSlot frame patch and private field injection");
        new HarmonyLib.Harmony("GG.Timer.Tests").Patch(typeof(HookedEffectsController).GetMethod("PrepareState", Private),
            prefix: new HarmonyLib.HarmonyMethod(prefix));
        Contracts.Verify(definitions, testBuild);
        if (!legacy) StrikeSnapshot(plugin, testBuild);
        if (!legacy)
        {
            if (testBuild) Run(null, pair: "Strike");
            Run("strike-group", pair: "Strike");
            Run("strike-removing", pair: "Strike");
            Run("strike-ended", pair: "Strike");
        }
        if (!legacy) ReplayHistory(plugin, definitions);
        if (!legacy) IncompatibleSnapshots();
        foreach (var id in new[] { "ProductionBoost", "ProductionSlowdown" })
        {
            if (testBuild) Run(null, true, pair: id);
            Run(id, true, pair: id);
        }
        Batch(definitions, !testBuild);
        MixedRoots(plugin, !testBuild);
        Events(!testBuild);
        Periodic(!testBuild);
        if (args.Contains("--restore-only"))
        {
            Run("giant", giant: true);
            Run(null, true, true);
            Run("pending-giants", true);
            Run("stacked", true);
            return;
        }
        Run(null);
        Run(null, giant: true);
        Run("giant", giant: true);
        foreach (var file in new[] { "queued", "mid", "old", "mid", "removing", "finished" }) Run(file);
        Run(null, true, true);
        Run(null, true);
        Run("pending-giants", true);
        Run("stacked", true);
    }

    // Timer.targets runs this process in a temporary directory, never in the save profile.
    private static readonly Type JsonIO = typeof(GameState).Assembly.GetType("Eremite.Services.JsonIO", true);
    private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
    private static string history;
    private static void ReplayHistory(Assembly plugin, Type definitions)
    {
        Run(null, true, true); // independent control, no snapshot writes
        foreach (var revision in new[] { "0beac73", "1f98f4b", "2872953" })
        {
            history = "history/" + revision + "-out/";
            legacy = revision != "2872953";
            foreach (var file in new[] { "queued", "mid", "old", "mid", "removing", "finished" }) Run(file);
            Run("giant", giant: true);
            Run("pending-giants", true);
            Run("stacked", true);
            if (revision != "0beac73")
                foreach (var id in new[] { "ProductionBoost", "ProductionSlowdown" }) Run(id, true, pair: id);
            if (!legacy)
            {
                Batch(definitions, true);
                MixedRoots(plugin, true);
                MixedRoots(plugin, true, 2);
                Events(true);
                Periodic(true);
            }
            Console.WriteLine("PASS frozen snapshots: " + revision);
        }
        legacy = false;
        history = null;
    }

    private static void Save(GameState snapshot, string file)
    {
        if (history != null) throw new InvalidOperationException("Write during historical replay");
        JsonIO.GetMethod("WriteToTemp", Static).Invoke(null, new object[] { snapshot, file });
    }
    private static GameState Load(string file) => (GameState)JsonIO.GetMethod("ExecuteGetFromFile", Static)
        .MakeGenericMethod(typeof(GameState)).Invoke(null, new object[] { history + file });

    // Characterize the installed loader, not a promise that broken saves are playable.
    // Supply an empty native catalog in place of the Unity controller. Keep the real
    // model cache, dynamic registry, JSON reader, monitors and stock update code.
    private static Eremite.Model.Settings emptySettings;
    private static bool EmptyCatalog(ref Eremite.Model.Settings __result)
    {
        __result = emptySettings;
        return false;
    }

    private static void IncompatibleSnapshots()
    {
        var patch = new HarmonyLib.Harmony("GG.Timer.Tests.Missing");
        emptySettings = Empty<Eremite.Model.Settings>();
        var cache = typeof(Eremite.Model.Settings).GetField("effectsCache", Private);
        cache.SetValue(emptySettings, Activator.CreateInstance(cache.FieldType, true));
        emptySettings.effects = new Eremite.Model.EffectModel[0];
        patch.Patch(typeof(Serviceable).GetMethod("GetSettings", Static),
            prefix: new HarmonyLib.HarmonyMethod(typeof(Program).GetMethod("EmptyCatalog", Static)));
        try
        {
            foreach (var fault in new[] { "version", "parent", "trigger", "incomplete" }) LoaderBoundary(fault);
            Periodic(true, true);
        }
        finally { patch.UnpatchSelf(); emptySettings = null; }
    }

    private static void LoaderBoundary(string fault)
    {
        var snapshot = Load("history/2872953-out/mid");
        var name = "ATS.GG-Integration.Mixed16." + (fault == "version" ? "v999" : "v1");
        var active = snapshot.hookedEffects.activeEffects;
        var missing = active.Single(x => x.isRemovalHook && x.model != "Foreign timer");
        active.RemoveAll(x => !x.isRemovalHook);
        missing.model = missing.contextModel = name;
        missing.isRemovalHook = fault != "trigger";
        if (fault == "incomplete") missing.hooks = null;
        active.Reverse(); // the bad model is visited before the healthy timer
        var file = "boundary-" + fault;
        Save(snapshot, file);
        var game = Empty<GameController>();
        var services = Empty<GameServices>();
        var state = Empty<StateService>();
        var models = new GameModelService();
        Set(services, "<StateService>k__BackingField", state);
        Set(services, "<GameModelService>k__BackingField", models);
        Set(services, "<GameTimeService>k__BackingField", Empty<GameTimeService>());
        Set(game, "<GameServices>k__BackingField", services);
        typeof(GameController).GetField("<Instance>k__BackingField", Static).SetValue(null, game);
        var timer = Empty<NativeTimer>();
        Name(timer, name);
        timer.hooks = new HookLogic[0];
        timer.removalHooks = new HookLogic[] { new GameTimePassedHook { seconds = 180, limit = 1, isStaticLimit = true } };
        var neighbour = Empty<NativeTimer>();
        Name(neighbour, "Foreign timer");
        neighbour.removalHooks = timer.removalHooks;
        models.Register(neighbour);
        var perk = Empty<NativeRate>();
        Name(perk, "Foreign");
        models.Register(perk);
        if (fault == "trigger" || fault == "incomplete") models.Register(timer);
        var monitorCurrent = typeof(HookedEffectsController).GetMethod("MonitorCurrentEffects", Private);
        for (int pass = 0; pass < 2; pass++)
        {
            snapshot = Load(file);
            Set(state, "state", snapshot);
            var controller = Empty<HookedEffectsController>();
            var monitor = new ManualMonitor();
            Set(controller, "gameTimePassedMonitor", monitor);
            Exception failure = null;
            var stage = "API";
            try
            {
                if (apiSetup != null) apiSetup.Invoke(null, null);
                stage = "MonitorCurrentEffects";
                monitorCurrent.Invoke(controller, null);
            }
            catch (TargetInvocationException ex) { failure = ex.InnerException; }
            if (pass == 0)
            {
                Console.WriteLine("BOUNDARY " + fault + " " + stage + " " + failure?.GetType().Name + " " + failure?.Message);
                Check((fault == "trigger" ? failure is IndexOutOfRangeException : fault == "incomplete" ? failure is NullReferenceException :
                    failure is KeyNotFoundException && failure.Message.Contains(name)) && monitor.Timers.Count == 0 &&
                    snapshot.hookedEffects.activeEffects.Count == 2 && snapshot.effects.perks["Foreign"].stacks == 3,
                    "B3 reproduced native interruption before neighbour: " + fault);
                if (fault == "incomplete") return;
                Save(snapshot, file + "-retry");
                file += "-retry";
                if (fault == "trigger") timer.hooks = timer.removalHooks;
                else models.Register(timer);
            }
            else
            {
                if (failure != null) throw failure;
                foreach (var tracker in monitor.Timers) Step.Invoke(tracker, new object[] { 1f });
                Check(monitor.Timers.Count == 2 && snapshot.hookedEffects.activeEffects[0].hooks.Single().currentFloatAmount == 11 &&
                    snapshot.hookedEffects.activeEffects[1].hooks.Single().currentFloatAmount == 1 && snapshot.effects.globalProductionRateBonus == 0.125f,
                    "B3 compatible fixture after resave advances both clocks: " + fault);
            }
        }
    }

    // Use a measurable non-perk reward to test native threshold, persistence and removal logic.
    private static void Events(bool reload)
    {
        EventTracker<GoodProducedTracker>(reload, new GoodProducedHook { good = new Eremite.Model.GoodRef { good = Stock("[Mat Raw] Wood"), amount = 5 } }, 12, 2, 3, 3);
        EventTracker<ReputationPenaltyGainedTracker>(reload, new ReputationPenaltyGainedHook { amount = 2, startWithCurrentValue = true }, 6f, 3, -2f, 2);
        EventTracker<TraderValueSoldTracker>(reload, new TraderValueSoldHook { amount = 30 }, 100f, 3, 20f, 4);
        EventTracker<RelicResolvedTracker>(reload, new RelicResolvedHook { amount = 1 }, 1, 1, 1, 2);
        EventTracker<VillagerDeathTracker>(reload, new VillagerDeathHook { amount = 2 }, 1, 0, 1, 1);
    }

    private static void EventTracker<T>(bool reload, HookLogic hook, object first, int earned, object next, int total)
    {
        string file = "events-" + typeof(T).Name;
        var snapshot = reload ? Load(file) : Empty<GameState>();
        if (!reload)
        {
            snapshot.engine = Empty<EngineState>();
            snapshot.effects = new EffectsState();
            snapshot.hookedEffects = new GameHookedEffectsState();
            snapshot.hookedEffects.activeEffects.Add(new HookedEffectState { model = file, hooks = new[] { new HookState { type = hook.Type } } });
        }
        Set(GameController.Instance.GameServices.StateService, "state", snapshot);
        var record = snapshot.hookedEffects.activeEffects.Single();
        var timer = Empty<NativeTimer>();
        Name(timer, file);
        var reward = Empty<NativeRate>();
        Name(reward, file + "-reward");
        reward.amount = 1;
        timer.hooks = new[] { hook };
        timer.hookedEffects = new Eremite.Model.EffectModel[] { reward };
        timer.clearEffectsOnRemove = hook.startWithCurrentValue;
        var tracker = Activator.CreateInstance(typeof(T), record.hooks[0], hook, timer, record);
        var delta = reload ? next : first;
        typeof(T).GetMethod("Update", Private | BindingFlags.Public, null, new[] { delta.GetType() }, null).Invoke(tracker, new[] { delta });
        int expected = reload ? total : earned;
        Check(snapshot.effects.globalProductionRateBonus == expected, "events: " + file + (reload ? " restored" : " threshold"));
        if (!reload) Save(snapshot, file);
        typeof(T).GetMethod("Remove", Private | BindingFlags.Public).Invoke(tracker, null);
        Check(snapshot.effects.globalProductionRateBonus == (hook.startWithCurrentValue ? 0 : expected), "events: " + file + " removal");
    }

    private static void MixedRoots(Assembly plugin, bool reload, int donorAmount = 1)
    {
        const string wood = "[Mat Raw] Wood";
        var services = GameController.Instance.GameServices;
        var snapshot = reload ? Load("mixed-roots") : Empty<GameState>();
        if (!reload)
        {
            snapshot.engine = Empty<EngineState>();
            snapshot.hookedEffects = new GameHookedEffectsState();
            snapshot.effects = new EffectsState();
        }
        Set(services.StateService, "state", snapshot);
        var harvest = Empty<HarvestingRateEffectModel>();
        var planting = Empty<PlantingRateEffectModel>();
        harvest.amount = planting.amount = -0.25f;
        var output = Empty<GoodsRawProductionEffectModel>();
        output.good = new Eremite.Model.GoodRef { good = Stock(wood), amount = donorAmount };
        Name(output, "Wood +1");
        var type = plugin.GetType("AtS.GGintegration.MixedParts", true);
        var parts = Activator.CreateInstance(type, Empty<CompositeEffectModel>(),
            new Eremite.Model.EffectModel[] { harvest, planting, output }, "Mixed01");
        var context = new object[] { "ATS.GG-Integration.Mixed01.v1", 37 };
        if (!reload)
        {
            services.EffectsService.GrantRawGoodProduction(wood, 2);
            type.GetMethod("Apply").Invoke(parts, context);
            services.EffectsService.GrantRawGoodProduction(wood, 1);
            Save(snapshot, "mixed-roots");
        }
        var e = snapshot.effects;
        Check(e.harvestingSpeed == 0.75f && e.plantingSpeed == 0.75f && e.rawGoodsProductionBonus[wood] == 4,
            "mixed: native harvest, planting, wood; reload=" + reload);
        type.GetMethod("Remove").Invoke(parts, context);
        if (donorAmount != 1)
        {
            Check(e.rawGoodsProductionBonus[wood] == 3 && e.harvestingSpeed == 1 && e.plantingSpeed == 1 && output.good.amount == 2,
                "AUD-06: v1 removal ignores changed donor and preserves permanent output");
            return;
        }
        Check(e.harvestingSpeed == 1 && e.plantingSpeed == 1 && e.rawGoodsProductionBonus[wood] == 3,
            "mixed: independent permanent output preserved; reload=" + reload);
    }

    private static void Batch(Type definitions, bool reload)
    {
        var catalog = definitions.GetField("Catalog", Static).GetValue(null);
        var entries = ((System.Collections.IEnumerable)catalog.GetType().GetProperty("Entries").GetValue(catalog))
            .Cast<object>().Where(e => e.GetType().GetProperty("Modifier") != null).ToArray();
        Func<object, int> number = e => (int)e.GetType().GetProperty("Number").GetValue(e);
        Check(entries.Count(e => number(e) == 0) == 25 && entries.Count(e => number(e) != 0) == 160,
            "batch: 160 offers and 25 historical single targets");
        var fields = new Dictionary<string, string> {
            {"Output", "rawGoodsProductionBonus"}, {"BuildingOutput", "buildingPercentageProductionBonus"},
            {"BuildingExtra", "buildingPercentageExtraProductionBonus"}, {"BuildingSpeed", "buildingPercentageProductionRateBonus"},
            {"TagOutput", "recipesTagsPercentageProductionBonus"}, {"TagSpeed", "recipesTagsProductionRateBonus"},
            {"TagChance", "recipesTagsExtraProductionChanceBonus"}, {"JobCapacity", "professionsBonusCapacity"},
            {"JobSpeed", "professionsBonusSpeed"}, {"Planting", "plantingSpeed"}, {"Harvest", "harvestingSpeed"},
            {"Roads", "roadsSpeedFactor"}, {"OffRoad", "offroadSpeedFacotr"}, {"Construction", "constructionSpeed"},
            {"FuelUse", "fuelConsumptionSpeed"}, {"Capacity", "globalBonusCapacity"},
            {"DoubleChance", "globalExtraProductionChanceBonus"}, {"Movement", "globalSpeedFactor"}
        };
        const string gear = "[Needs] Training Gear";
        var services = GameController.Instance.GameServices;
        var snapshot = reload ? Load("batch") : Empty<GameState>();
        if (!reload)
        {
            snapshot.engine = Empty<EngineState>();
            snapshot.hookedEffects = new GameHookedEffectsState();
            snapshot.effects = new EffectsState();
            snapshot.effects.rawGoodsProductionBonus[gear] = 4;
        }
        Set(services.StateService, "state", snapshot);
        var calculator = Empty<ProductionCalculator>();
        var raw = typeof(ProductionCalculator).GetMethod("GetRawProductionBonusFor", Private | BindingFlags.Public);
        Func<string, int> bonus = name => (int)raw.Invoke(calculator, new object[] { name });
        const string tea = "[Needs] Tea";
        var initialTea = bonus(tea);
        var clamped = false;
        foreach (var entry in entries)
        {
            var spec = entry.GetType().GetProperty("Modifier").GetValue(entry);
            var stat = spec.GetType().GetProperty("Stat").GetValue(spec).ToString();
            var keys = (string[])spec.GetType().GetProperty("Keys").GetValue(spec);
            var key = keys[0];
            var units = (int)spec.GetType().GetProperty("Amount").GetValue(spec);
            var delta = stat == "Output" || stat == "JobCapacity" || stat == "Capacity" ? units : units / 100d;
            var field = typeof(EffectsState).GetField(fields[stat]);
            Func<string,double> read = target => Convert.ToDouble(target.Length == 0 ? field.GetValue(snapshot.effects) :
                ((System.Collections.IDictionary)field.GetValue(snapshot.effects))[target]);
            var def = entry.GetType().GetProperty("Definition").GetValue(entry);
            var create = (Delegate)def.GetType().GetProperty("Create").GetValue(def);
            var impact = create.DynamicInvoke(services.StateService, null);
            Action<string> call = method => impact.GetType().GetMethod(method).Invoke(impact, null);
            var before = keys.Select(read).ToArray();
            call(reload ? "Restore" : "Apply");
            var applied = keys.Select(read).ToArray();
            // Both signs were saved. Removing +3 first leaves just the −2 contribution.
            if (reload && key == tea && units == -2)
                clamped = bonus(tea) == -2 && new Eremite.Model.Good(tea, 1 + bonus(tea)).Clamp().amount == 0;
            call("Remove");
            call("Remove");
            if ((bool)def.GetType().GetProperty("CanStart").GetValue(def) != (number(entry) != 0) ||
                (bool)entry.GetType().GetProperty("Random").GetValue(entry) != (number(entry) != 0) ||
                keys.Where((target, i) => Math.Abs(applied[i] - before[i] - (reload ? 0 : delta)) > 1e-5 ||
                    Math.Abs(read(target) - applied[i] + delta) > 1e-5).Any())
                throw new Exception("batch: wrong contribution " + stat + " " + key);
            if (!reload) call("Apply");
        }
        Check(initialTea == (reload ? 1 : 0) && bonus(tea) == (reload ? 0 : 1) && bonus(gear) == (reload ? 6 : 7),
            "batch: native calculator isolates goods, opposite signs and zero residue");
        if (reload) Check(clamped, "batch: negative yield clamped to zero after first timer expires");
        if (!reload)
        {
            services.EffectsService.GrantRawGoodProduction(gear, 2);
            Save(snapshot, "batch");
        }
        Check(snapshot.effects.rawGoodsProductionBonus[gear] == (reload ? 6 : 9) && (!reload ||
            snapshot.effects.rawGoodsProductionBonus.All(p => p.Key == gear || p.Value == 0)),
            "batch: signed contributions, permanent bonus, idempotent removal, reload=" + reload);
    }

    private static void Run(string file, bool production = false, bool control = false, bool giant = false, string pair = null)
    {
        var plugin = Assembly.LoadFrom("ATS.GG-Integration.dll");
        var game = Empty<GameController>();
        var services = Empty<GameServices>();
        Set(services, "<GameTimeService>k__BackingField", Empty<GameTimeService>());
        var state = Empty<StateService>();
        var models = new GameModelService();
        var snapshot = file == null ? Empty<GameState>() : Load(file);
        if (file == null)
        {
            snapshot.engine = Empty<EngineState>();
            snapshot.hookedEffects = new GameHookedEffectsState();
            snapshot.effects = new EffectsState();
            snapshot.effects.perks.Add("Foreign", new PerkState { name = "Foreign", stacks = 3, hidden = true });
        }
        var queue = snapshot.hookedEffects;
        Set(state, "state", snapshot);
        Set(services, "<StateService>k__BackingField", state);
        Set(services, "<GameModelService>k__BackingField", models);
        var perks = new PerksService();
        Set(services, "<PerksService>k__BackingField", perks);
        Set(perks, "<SortedPerks>k__BackingField", snapshot.effects.perks.Values.ToList());
        var comparer = typeof(PerksService).GetNestedType("PerksStateComperer", BindingFlags.NonPublic);
        Set(perks, "perksComperer", Activator.CreateInstance(comparer, new object[] { null }));
        typeof(Service).GetField("<Loaded>k__BackingField", Private).SetValue(perks, true);
        var hudChanges = 0;
        perks.OnPerksChanged.Subscribe(_ => hudChanges++);
        Set(game, "<GameServices>k__BackingField", services);
        typeof(GameController).GetField("<Instance>k__BackingField", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, game);
        var controller = Empty<HookedEffectsController>();
        var monitor = new ManualMonitor();
        Set(controller, "gameTimePassedMonitor", monitor);
        var update = typeof(HookedEffectsController).GetMethod("SelfUpdate", Private);

        var definitions = plugin.GetType("AtS.GGintegration.TemporaryDefinitions", true);
        var definition = definitions
            .GetField(production ? "ProductionDefinition" : "ProbeDefinition", Static).GetValue(null);
        if (pair != null)
        {
            var catalog = definitions.GetField("Catalog", Static).GetValue(null);
            var entry = catalog.GetType().GetMethod("Saved").Invoke(catalog, new object[] { "ATS.GG-Integration." + pair + ".v1" });
            definition = entry.GetType().GetProperty("Definition").GetValue(entry);
        }
        var registrationType = plugin.GetType("AtS.GGintegration.TemporaryRegistration", true);
        if (giant)
        {
            // No Unity transforms under Mono. Only substitute the visual callbacks for the initial launch.
            var actual = definitions.GetField("GiantDefinition", Static).GetValue(null);
            var def = actual.GetType();
            definition = file != null ? actual : Activator.CreateInstance(def, "Giant", 1,
                def.GetProperty("Seconds").GetValue(actual), EffectContextType.Villager,
                def.GetProperty("Availability").GetValue(definition), def.GetProperty("Create").GetValue(definition), true);
            snapshot.actors = new ActorsState();
        }
        var registration = Activator.CreateInstance(registrationType, models);
        var type = plugin.GetType("AtS.GGintegration.TemporaryEffectModel", true);
        var model = (HookedEffectModel)FormatterServices.GetUninitializedObject(type);
        var impact = (SO)FormatterServices.GetUninitializedObject(plugin.GetType("AtS.GGintegration.TemporaryImpactModel", true));
        Name(model, (string)definition.GetType().GetProperty("Name").GetValue(definition));
        Name(impact, "Test impact");
        GlobalProductionRateEffectModel rate = null;
        if (production)
        {
            rate = (GlobalProductionRateEffectModel)FormatterServices.GetUninitializedObject(
                plugin.GetType("AtS.GGintegration.TemporaryProductionModel", true));
            Name(rate, "Temporary production");
        }
        type.GetMethod("Configure").Invoke(model, new object[] { definition, impact, null, rate });
        // EffectModel.CompareTo reads label.displayName.Text for equal rarity and sign.
        var label = Empty<Eremite.Model.LabelModel>();
        label.displayName = new Eremite.Model.OverriddenLocaText { key = "Fixture" };
        if (production) Check(!rate.IsPerk && rate.amount == (pair == "ProductionSlowdown" ? -0.25f : 0.25f) &&
            model.instantEffects.Contains(rate), "private native production asset");
        if (pair != null)
        {
            model.label = label;
            model.overrideIcon = Empty<UnityEngine.Sprite>();
            var frame = model.GetColor();
            Check((pair == "ProductionBoost" ? frame.g > frame.r : frame.r > frame.g) &&
                (pair == "Strike" || model.Description.Contains("25")) && model.hasRemovalDynamicStatePreview, pair + ": native HUD");
        }
        models.Register(model);
        ((System.Collections.IDictionary)registrationType.GetField("_models", Private).GetValue(registration)).Add(definition, model);
        HookedEffectModel crowd = null;
        if (production && !control)
        {
            var group = definitions.GetField("GiantsDefinition", Static).GetValue(null);
            crowd = (HookedEffectModel)FormatterServices.GetUninitializedObject(type);
            var adapter = (SO)FormatterServices.GetUninitializedObject(impact.GetType());
            Name(crowd, "ATS.GG-Integration.Giants.v1");
            Name(adapter, "Giants impact");
            type.GetMethod("Configure").Invoke(crowd, new object[] { group, adapter, null, null });
            crowd.label = label;
            crowd.overrideIcon = Empty<UnityEngine.Sprite>();
            Check(crowd.DisplayName == "Великаны" && crowd.Description.Contains("переносят на 50% больше груза") && crowd.hasRemovalDynamicStatePreview &&
                crowd.GetIcon() == crowd.overrideIcon, "HUD: game model resolves icon and tooltip texts");
            var tint = crowd.GetColor();
            Check(tint.r == 1f && tint.g == 215f / 255f && tint.b == 0f && tint.a == 1f,
                "HUD: native GetColor resolves gold for Giants");
            models.Register(crowd);
            ((System.Collections.IDictionary)registrationType.GetField("_models", Private).GetValue(registration)).Add(group, crowd);
        }
        var foreign = Empty<NativeTimer>();
        Name(foreign, "Foreign timer");
        foreign.hooks = new HookLogic[0];
        foreign.hookedEffects = foreign.instantEffects = new Eremite.Model.EffectModel[0];
        foreign.hasRemovalHooks = true;
        foreign.removalHooks = new HookLogic[] { new GameTimePassedHook { seconds = 100, limit = 1, isStaticLimit = true } };
        if (production)
        {
            var bonus = Empty<NativeRate>();
            Name(bonus, "Native timed bonus");
            bonus.amount = 0.125f;
            foreign.instantEffects = new Eremite.Model.EffectModel[] { bonus };
            foreign.showInstantRewardsAsPerks = true;
        }
        models.Register(foreign);
        var savedPerk = Empty<NativeRate>();
        Name(savedPerk, "Foreign");
        savedPerk.label = label;
        models.Register(savedPerk);
        if (file != null && apiSetup != null)
        {
            var active = queue.activeEffects.ToArray();
            var pending = queue.toAdd.ToArray();
            var removing = queue.toRemove.ToArray();
            Check((bool)apiSetup.Invoke(null, null) && queue.activeEffects.SequenceEqual(active) &&
                queue.toAdd.SequenceEqual(pending) && queue.toRemove.SequenceEqual(removing) &&
                snapshot.effects.perks.ContainsKey("Foreign"), file + ": ATS API preserves registered effects before monitoring");
        }
        if (file != null) typeof(HookedEffectsController).GetMethod("MonitorCurrentEffects", Private).Invoke(controller, null);
        if (pair == "Strike" && file != null) RestoreResidents(plugin, services, snapshot, file == "strike-group");
        registrationType.GetMethod("Bind").Invoke(registration, new object[] { state });
        var session = type.GetProperty("Session").GetValue(model);
        Func<string> launch = () => type.GetMethod("TryStart").Invoke(model, new object[] { EffectContextType.None, null }).ToString();
        Action collect = () => registrationType.GetMethod("Update").Invoke(registration, null);
        Func<int, object> find = id => session.GetType().GetMethod("Find").Invoke(session, new object[] { model.Name, id });
        Func<int, object> getImpact = id => find(id).GetType().GetProperty("Impact").GetValue(find(id));
        Func<object, string, int> calls = (obj, key) => (int)obj.GetType().GetProperty(key).GetValue(obj);
        Action flush = () => update.Invoke(controller, null);
        Action<int, float> tick = (index, seconds) => Step.Invoke(monitor.Timers[index], new object[] { seconds });

        Func<int, HookState> progress = id => queue.activeEffects.Single(x => x.model == model.Name && x.contextId == id && x.isRemovalHook).hooks.Single();
        if (pair == "Strike")
        {
            using ((IDisposable)session)
            {
                if (file != null)
                {
                    var id = snapshot.engine.lastId;
                    var residents = snapshot.actors.villagers;
                    if (file == "strike-group")
                    {
                        var group = getImpact(id);
                        var members = (System.Collections.IList)group.GetType().GetField("_workers", Private).GetValue(group);
                        Check(residents[0].tasksStringStates[model.Name] == id + ":71:0:42:1.5:4.5:1" &&
                            residents[1].tasksStringStates[model.Name] == id + ":72:0:42:2.5:4.5:2" &&
                            residents[2].tasksStringStates[model.Name] == id + ":73:0:42:3.5:4.5:0",
                            "strike saved site and phases: moving, gathered, pending");
                        Check(members.Count == 3 && progress(id).currentFloatAmount == 41.5f && perks.GetStacks(model.Name) == 1 &&
                            queue.toAdd.Count == 0 && residents[1].workId == 88 && residents[1].behaviour == ActorTaskType.Woodcutter &&
                            residents[2].carriedGood.amount == 3, "strike group resumes timer, reassignment, pending cargo and one perk");
                        Check((int)group.GetType().GetMethod("Recruit").Invoke(group, null) == 0, "strike prior departure survives reload and repeat");
                        tick(0, 138);
                        Check(queue.toRemove.Count == 0, "strike group not removed early");
                        tick(0, 0.5f);
                        Check(queue.toRemove.Single().Key == model.Name, "strike group expires after saved remainder");
                        if (plugin.GetType("AtS.GGintegration.TemporaryProbe") != null) SaveStrike(snapshot, "strike-removing");
                    }
                    else Check(find(id) == null, "strike no resurrection: " + file);
                    flush(); collect();
                    Check(find(id) == null && !perks.HasPerk(model.Name) && residents.All(v =>
                        !v.tasksStringStates.ContainsKey(model.Name) && !v.tasksStringStates.ContainsKey(model.Name + ".Excluded") &&
                        v.tasksStringStates["foreign"] == "keep"), "strike clean release: " + file);
                    if (file == "strike-group" && plugin.GetType("AtS.GGintegration.TemporaryProbe") != null) SaveStrike(snapshot, "strike-ended");
                    return;
                }
                Check(launch() == "Started" && launch() == "Refreshed" && queue.toAdd.Count == 2, "strike queued refresh");
                var timer = queue.toAdd.Single(x => x.isRemovalHook);
                flush();
                tick(0, 179);
                var hook = progress(timer.contextId);
                Check(hook.currentFloatAmount == 179 && launch() == "Refreshed" && hook.currentFloatAmount == 0 &&
                    queue.activeEffects.Count == 2 && queue.toAdd.Count == 0 && perks.GetStacks(model.Name) == 1,
                    "strike refresh uses existing tracker and visible perk");
                tick(0, 41.5f);
                WriteResidents(plugin, snapshot, timer.contextId);
                tick(0, 137.5f);
                Check(queue.toRemove.Count == 0 && hook.currentFloatAmount == 179, "strike refreshed tracker still active");
                tick(0, 1);
                Check(queue.toRemove.Single().Key == model.Name && launch() == "Conflict" && !perks.HasPerk(model.Name),
                    "strike removal wins over repeat at expiry");
            }
            return;
        }
        if (giant)
        {
            if (file == null)
            {
                Func<string> start = () => type.GetMethod("TryStart").Invoke(model, new object[] { EffectContextType.Villager, 42 }).ToString();
                Check(start() == "Started" && start() == "Conflict" && queue.toAdd.Count == 2,
                    "giant: native timer starts once for villager 42");
                flush();
                tick(0, 12);
                Save(snapshot, "giant");
            }
            Check(snapshot.engine.lastId == 0 && queue.activeEffects.Count == 2 && queue.activeEffects.All(x =>
                x.contextId == 42 && x.contextType == EffectContextType.Villager && x.contextModel == "" &&
                x.model == "ATS.GG-Integration.Giant.v1") && progress(42).currentFloatAmount == 12,
                "giant: native Villager context and progress retained");
            Check((find(42) == null) == (file != null), "giant: absent saved actor is not replaced");
            tick(0, 17);
            Check(queue.toRemove.Count == 0, "giant: not removed early");
            tick(0, 1);
            Check(queue.toRemove.Single().Value == 42, "giant: native expiry with original villager ID");
            flush(); collect();
            Check(queue.activeEffects.Count == 0 && queue.toRemove.Count == 0 && find(42) == null, "giant: no stale pair");
            ((IDisposable)session).Dispose();
            return;
        }
        if (production)
        {
            if (pair != null)
            {
                using ((IDisposable)session)
                {
                    Production(snapshot, services, foreign, model, crowd, control, file != null, launch, flush, tick, collect, find, pair);
                    var method = registrationType.GetMethod("StartRandom");
                    var category = Enum.Parse(method.GetParameters()[0].ParameterType, pair == "ProductionBoost" ? "Buff" : "Debuff");
                    Func<double> firstRoll = () => 0;
                    var changes = hudChanges;
                    var result = method.Invoke(registration, new object[] { category, firstRoll });
                    Check(result.GetType().GetProperty("Status").GetValue(result).ToString() == "Applied" &&
                        snapshot.effects.globalProductionRateBonus == rate.amount && perks.GetStacks(model.Name) == 1 &&
                        queue.toAdd.Count == 2 && hudChanges == changes + 1, pair + ": random launch via registered native timer and one HUD event");
                    perks.RemovePerk(model.Name);
                    var notifications = 0;
                    using (perks.OnPerksChanged.Subscribe(_ =>
                    {
                        if (++notifications == 1) throw new InvalidOperationException("interrupted HUD subscriber");
                    }))
                    {
                        collect(); collect(); collect();
                        Check(notifications == 2 && perks.GetStacks(model.Name) == 1 && queue.toAdd.Count == 2 &&
                            snapshot.effects.globalProductionRateBonus == rate.amount,
                            pair + ": interrupted native HUD refresh retries notification without another stack or delta");
                    }
                    flush();
                    tick(monitor.Timers.Count - 1, 180); flush(); collect();
                    Check(snapshot.effects.globalProductionRateBonus == 0 && !perks.HasPerk(model.Name) &&
                        queue.activeEffects.Count == 0, pair + ": random expiry leaves no delta or HUD");
                }
                return;
            }
            if (file == "pending-giants")
            {
                var pending = queue.toAdd.Single(x => x.isRemovalHook);
                Check(pending.model == crowd.Name && pending.contextId == 3 && pending.hooks.Single().currentFloatAmount == (legacy ? -240 : -360) &&
                    registrationType.GetProperty("Giants").GetValue(registration) != null,
                    "giants: queued timer restored before first game update");
                flush();
                var active = queue.activeEffects.Single(x => x.model == crowd.Name && x.isRemovalHook);
                Check(queue.toAdd.Count == 0 && active.hooks.Single().currentFloatAmount == (legacy ? -240 : -360) && monitor.Timers.Count == 4,
                    "giants: queue drain preserves saved extensions and one native tracker after reload");
                tick(3, 5);
                Check(type.GetMethod("TryStart").Invoke(crowd, new object[] { EffectContextType.None, null }).ToString() == "Extended",
                    "giants: restored queued timer accepts another donation");
                tick(3, 15);
            }
            if (file != null)
                Check(new[] { 1, 2 }.All(id => calls(getImpact(id), "Applies") == 0 && calls(getImpact(id), "Restores") == 1),
                    "both production bindings restored once without Apply");
            if (registrationType.GetMethod("RequestProbe") == null)
                Check(launch() == "Unchanged" && snapshot.engine.lastId == (file == null ? 0 : 3),
                    "normal build: disabled launches allocate no ID");
            using ((IDisposable)session)
                Production(snapshot, services, foreign, model, crowd, control, file != null, launch, flush, tick, collect, find, pendingSave: file == "pending-giants");
            Check(hudChanges == (control ? 0 : file == null ? 2 : 1), "HUD: only add and expiry notify, no duplicate on reload");
            return;
        }
        if (file != null)
        {
            bool mid = file == "mid", queued = file == "queued", removing = file == "removing";
            bool live = mid || queued;
            int lastId = live ? 1 : file == "old" ? 0 : 2;
            Check(snapshot.engine.lastId == lastId && (find(1) != null) == live && find(2) == null &&
                queue.activeEffects.Count == (mid || removing ? 3 : 1) && queue.toAdd.Count == (queued ? 2 : 0) &&
                queue.toRemove.Count == (removing ? 1 : 0) && (!removing || queue.toRemove.Single().Value == 2),
                file + ": original IDs, bindings and queues");
            flush();
            collect();
            if (live)
            {
                var restored = getImpact(1);
                int elapsed = mid ? 10 : 0;
                Check(progress(1).currentFloatAmount == elapsed && calls(restored, "Applies") == 0 &&
                    calls(restored, "Restores") == 1, file + ": saved progress, one restore without Apply");
                tick(1, 29 - elapsed);
                Check(queue.toRemove.Count == 0 && calls(restored, "Removes") == 0, file + ": not expired early");
                tick(1, 1);
                Check(queue.toRemove.Single().Value == 1 && calls(restored, "Removes") == 1, file + ": expires at 30s");
                flush();
                collect();
                Check(calls(restored, "Releases") == 1, file + ": released once");
            }
            var perk = snapshot.effects.perks.Single().Value;
            Check(find(1) == null && find(2) == null && queue.toAdd.Count == 0 && queue.toRemove.Count == 0 &&
                queue.activeEffects.Single().model == foreign.Name && perk.name == "Foreign" && perk.stacks == 3 && perk.hidden &&
                queue.activeEffects.Single().hooks.Single().currentFloatAmount == (removing ? 20 : file == "finished" ? 21 : 0) &&
                snapshot.effects.globalProductionRateBonus == (mid || removing || file == "finished" ? 0.125f : 0),
                file + ": queues drained, foreign timer, perk and earned bonus preserved");
            ((IDisposable)session).Dispose();
            return;
        }
        queue.toAdd.Add(new HookedEffectState { model = foreign.Name, contextId = 1, isRemovalHook = true });
        flush();
        Save(snapshot, "old");
        Check(launch() == "Started" && queue.toAdd.Count == 2 && queue.toAdd.All(x => x.contextId == 1 &&
            x.contextType == EffectContextType.ParentEffect && x.contextModel == model.Name), "native Apply: both states, nested context and original ID");
        Save(snapshot, "queued");
        flush();
        tick(1, 10);
        snapshot.effects.globalProductionRateBonus = 0.125f;
        Save(snapshot, "mid");
        Check(launch() == "Started", "second launch after ten game seconds");
        var first = getImpact(1);
        var second = getImpact(2);
        flush();
        tick(1, 0);
        tick(2, 0);
        Check(progress(1).currentFloatAmount == 10 && progress(2).currentFloatAmount == 0, "zero game delta preserves both timers");
        for (int i = 0; i < 5; i++) { tick(0, 4); tick(1, 4); tick(2, 4); }
        collect();
        Check(queue.toRemove.Single().Key == model.Name && queue.toRemove.Single().Value == 1 && find(1) != null &&
            progress(2).currentFloatAmount == 20, "RemovalExecutor queues first key only at 30s");
        flush();
        collect();
        Check(find(1) == null && find(2) != null && queue.activeEffects.Count == 3, "native SelfUpdate drains first removal");
        tick(2, 10);
        Check(queue.toRemove.Single().Value == 2, "second key expires independently");
        Save(snapshot, "removing");
        model.Remove(EffectContextType.ParentEffect, model.Name, 2);
        Check(queue.toRemove.Count == 1, "duplicate removal cannot enqueue a second pair");
        flush();
        collect();
        tick(0, 1);
        Save(snapshot, "finished");
        ((IDisposable)session).Dispose();
        Check(new[] { first, second }.All(x => calls(x, "Applies") == 1 && calls(x, "Removes") == 1 &&
            calls(x, "Releases") == 1), "each impact applied, removed and disposed exactly once");
        Check(find(2) == null && queue.toRemove.Count == 0 && queue.activeEffects.Single().model == foreign.Name &&
            queue.activeEffects.Single().hooks.Single().currentFloatAmount == 21, "no second removal on exit; foreign timer advances");
    }
    private static float controlRate, controlProgress;
    private static int controlStacks;
    private static bool controlBlocked, controlLimited;

    private static void Production(GameState snapshot, GameServices services, HookedEffectModel foreign,
        HookedEffectModel model, HookedEffectModel crowd, bool control, bool reload, Func<string> launch, Action flush, Action<int, float> tick,
        Action collect, Func<int, object> find, string pair = null, bool pendingSave = false)
    {
        var meta = Empty<MetaController>();
        var metaServices = Empty<MetaServices>();
        var metaState = Empty<MetaStateService>();
        var data = Empty<MetaState>();
        data.perks = Empty<MetaPerksState>();
        Set(metaState, "state", data);
        Set(metaServices, "<MetaStateService>k__BackingField", metaState);
        Set(meta, "<MetaServices>k__BackingField", metaServices);
        typeof(MetaController).GetField("<Instance>k__BackingField", Static).SetValue(null, meta);
        var effects = Empty<EffectsService>();
        var perks = services.PerksService;
        Set(services, "<EffectsService>k__BackingField", effects);
        typeof(Service).GetField("<Loaded>k__BackingField", Private).SetValue(effects, true);
        typeof(GameController).GetField("<IsGameActive>k__BackingField", Static).SetValue(null, true);
        var config = Empty<Eremite.Model.Configs.PerksConfig>();
        config.maxProductionSpeed = 5;
        Set(effects, "PerksConfig", config);
        var workshop = Empty<WorkshopModel>();
        Name(workshop, "Workshop");
        Func<float> rate = () => effects.GetBuildingRawProductionRate(workshop, null);
        var permanent = Empty<GlobalProductionRateEffectModel>();
        Name(permanent, "Foreign");
        permanent.amount = 0.125f;
        permanent.drawLimit = 3;
        // Exercise the native delta without requiring the Unity perk notification UI.
        Action addPermanent = () => typeof(GlobalProductionRateEffectModel).GetMethod("OnApply", Private)
            .Invoke(permanent, new object[] { EffectContextType.None, "", 0 });
        if (pair != null)
        {
            var boost = pair == "ProductionBoost";
            var bridge = new HarmonyLib.Harmony("GG.Timer.Tests.ScheduleBridge");
            var impactType = model.instantEffects[0].GetType();
            bridge.Patch(impactType.GetMethod("OnApply"), postfix: new HarmonyLib.HarmonyMethod(typeof(Program).GetMethod("Schedule", Static)));
            bridge.Patch(impactType.GetMethod("OnRemove"), postfix: new HarmonyLib.HarmonyMethod(typeof(Program).GetMethod("Unschedule", Static)));
            childrenUnderTest = TickModels((GameModelService)GameController.Instance.GameServices.GameModelService, pair + ".");
            var lists = new[] { snapshot.effects.goodsPerMin, snapshot.effects.goodsToRemove, snapshot.effects.waterPerMinute };
            var delta = boost ? 0.25f : -0.25f;
            var state = snapshot.hookedEffects;
            if (!reload)
            {
                snapshot.buildings = new BuildingsState();
                var room = Empty<WorkshopState>();
                room.production = new[] { Empty<WorkshopProductionState>() };
                snapshot.buildings.workshops.Add(room);
                var work = room.production[0];
                work.startTime = work.lastUpdate = 1;
                work.rawDuration = 256;
                work.multiplierCalculationPoint = 0.5f;
                Check(rate() == 1 && launch() == "Started" && rate() == 1 + delta, pair + ": bare rate");
                snapshot.engine.time = 0.5f;
                Check(launch() == "Extended",
                    pair + ": bare rate and queued extension");
                flush();
                tick(0, 10);
                work.Update(11, rate());
                config.minProductionSpeed = 0.875f;
                config.maxProductionSpeed = 1.125f;
                Check(rate() == (boost ? 1.125f : 0.875f), pair + ": native clamp");
                config.minProductionSpeed = 0;
                config.maxProductionSpeed = 5;
                addPermanent();
                Check(rate() == 1.125f + delta, pair + ": permanent added while active");
                Save(snapshot, pair);
            }
            var jobState = snapshot.buildings.workshops.Single().production.Single();
            var oldPair = history != null && legacy;
            Check(oldPair ? lists.All(l => l.Count == 0) : lists.Select(l => l.Single().nextTick).SequenceEqual(new[] { 60f, 10f, 1.2f }),
                "P extension preserves unique schedules and dates: reload=" + reload);
            var earnedBefore = (1 + delta) * 10 / 256;
            Check(jobState.progress == earnedBefore && rate() == 1.125f + delta && perks.GetStacks(model.Name) == 1 &&
                state.activeEffects.Single(x => x.isRemovalHook).hooks.Single().currentFloatAmount == (oldPair ? -110 : -170),
                pair + ": progress, rate, one slot and saved extension");
            Action removePermanent = () => typeof(GlobalProductionRateEffectModel).GetMethod("OnRemove", Private)
                .Invoke(permanent, new object[] { EffectContextType.None, "", 0 });
            if (!reload) removePermanent();
            tick(0, oldPair ? 289 : 349);
            Check(rate() == (reload ? 1.125f : 1f) + delta && perks.HasPerk(model.Name), pair + ": one second left");
            tick(0, 1); flush(); collect();
            Check(rate() == (reload ? 1.125f : 1f) && jobState.progress == earnedBefore && !perks.HasPerk(model.Name) &&
                perks.GetStacks("Foreign") == 3 && state.activeEffects.Count == 0 && find(1) == null,
                pair + ": exact expiry, both removal orders, no lost work or stacks");
            if (reload) removePermanent();
            Check(lists.All(l => l.Count == 0), "P wrapper expiration removes all child schedules");
            bridge.UnpatchSelf();
            childrenUnderTest = null;
            Check(rate() == 1, pair + ": neutral baseline");
            return;
        }
        var candidate = Empty<GlobalProductionRateEffectModel>();
        Name(candidate, "Candidate");
        candidate.blockedBy = new Eremite.Model.EffectModel[] { permanent };
        Func<Eremite.Model.EffectModel, string, bool> test = (asset, method) => (bool)typeof(Eremite.Model.EffectModel)
            .GetMethod(method, Private | BindingFlags.Public).Invoke(asset, null);
        var queue = snapshot.hookedEffects;
        if (!reload)
        {
            snapshot.buildings = new BuildingsState();
            var building = Empty<WorkshopState>();
            building.production = new[] { Empty<WorkshopProductionState>() };
            snapshot.buildings.workshops.Add(building);
            // SetAsStarted draws from UnityEngine.Random, unavailable outside the player.
            building.production[0].startTime = building.production[0].lastUpdate = 1;
            building.production[0].rawDuration = 256; // Exact binary fraction for the native reciprocal.
            building.production[0].multiplierCalculationPoint = 0.5f;
            addPermanent();
            foreign.Apply(EffectContextType.None, "", 1);
            flush();
            Check(rate() == 1.25f, "permanent and native timed bonuses active");
            if (!control) Check(launch() == "Started" && rate() == 1.5f, "first production delta");
            flush();
            tick(0, 10);
            if (!control) tick(1, 10);
            building.production[0].Update(11, rate());
            if (!control) Check(launch() == "Started" && rate() == 1.75f, "staggered second delta");
            flush();
            addPermanent();
            snapshot.effects.perks[permanent.Name].stacks++;
            if (!control)
            {
                var type = crowd.GetType();
                Check(type.GetMethod("TryStart").Invoke(crowd, new object[] { EffectContextType.None, null }).ToString() == "Started",
                    "giants: settlement timer alongside native and production timers");
                Func<bool> extend = () => type.GetMethod("TryStart").Invoke(crowd, new object[] { EffectContextType.None, null }).ToString() == "Extended";
                Check(extend() && extend(), "giants: two more donations before queue drain");
                Save(snapshot, "pending-giants");
                var pending = Load("pending-giants").hookedEffects.toAdd.Single(x => x.isRemovalHook);
                Check(pending.hooks.Single().currentFloatAmount == -360, "giants: queued extensions serialized");
                flush();
                tick(3, 5);
                Check(extend(), "giants: extend active native hook");
                tick(3, 15);
                Save(snapshot, "stacked");
            }
        }
        if (!control)
        {
            var saved = queue.activeEffects.Single(x => x.model == crowd.Name && x.isRemovalHook);
            Check(perks.GetStacks(crowd.Name) == 1 && perks.SortedPerks.Count(x => x.name == crowd.Name && !x.hidden) == 1,
                "HUD: one visible native perk through extensions and reload");
            var arg = ((HookedStateTextArg[])typeof(HookedEffectModel).GetField("removalStatePreviewArgs", Private).GetValue(crowd)).Single();
            Check(arg.asTime && arg.source == HookedStateTextArg.HookedStateTextSource.RemovalProgressLeftFloat,
                "HUD: removal panel uses remaining time");
            var elapsed = legacy ? (pendingSave ? -400 : -340) : -520;
            Check(saved.contextId == 3 && saved.hooks.Single().currentFloatAmount == elapsed &&
                queue.activeEffects.Count == 8 && snapshot.engine.lastId == 3, "giants: four donations minus 20s, no extra pair");
            tick(3, 180 - elapsed - 1);
            Check(queue.toRemove.Count == 0, "giants: one second remaining after reload");
            tick(3, 1);
            Check(queue.toRemove.Single().Key == crowd.Name, "giants: only settlement effect expires");
            Check(!perks.HasPerk(crowd.Name) && perks.SortedPerks.All(x => x.name != crowd.Name), "HUD: native slot removed on expiry");
            flush(); collect();
        }
        var job = snapshot.buildings.workshops.Single().production.Single();
        Check(job.progress == (control ? 1.25f : 1.5f) * 10 / 256, "workshop retained progress before the second interval");
        Check(rate() == (control ? 1.375f : 1.875f) && (control || (find(1) != null && find(2) != null)),
            "changed native contribution; stacked save resumes without reapplication");
        job.Update(31, rate());
        var earned = job.progress;
        tick(0, 20);
        if (!control) { tick(1, 20); tick(2, 20); }
        flush();
        collect();
        Check(rate() == (control ? 1.375f : 1.625f) && find(1) == null && (control || find(2) != null),
            "first expiry removes only one delta");
        tick(0, 10);
        if (!control) tick(2, 10);
        flush();
        collect();
        var limited = test(permanent, "ReachedLimit");
        var blocked = test(candidate, "IsBlockedByExistingEffects");
        var stacks = perks.GetStacks(permanent.Name);
        candidate.blockedBy = new Eremite.Model.EffectModel[] { model };
        Check(!test(candidate, "IsBlockedByExistingEffects") && !test(candidate, "ReachedLimit"),
            "available candidate remains unblocked by the temporary wrapper");
        if (control)
        {
            controlRate = rate(); controlProgress = earned; controlStacks = stacks;
            controlBlocked = blocked; controlLimited = limited;
            Check(limited && blocked && stacks == 4 && earned > 0, "control: active stack cap, blocker and workshop progress");
        }
        Check(rate() == controlRate && stacks == controlStacks && blocked == controlBlocked && limited == controlLimited &&
            !perks.HasPerk(model.Name) && snapshot.effects.perks.Count == 1 && job.progress == earned &&
            (control || earned > controlProgress) && find(2) == null && queue.activeEffects.Count == 2,
            "control parity: speed, perk stacks, draw restrictions, earned extra progress retained");
        tick(0, 60);
        flush();
        Check(rate() == 1.25f && queue.activeEffects.Count == 0 && queue.toRemove.Count == 0 &&
            permanent.amount == 0.125f && job.progress == earned, "native expiry preserves changed permanent rate and work");
    }
}
