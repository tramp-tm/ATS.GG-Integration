using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Eremite;
using Eremite.Buildings;
using Eremite.Controller;
using Eremite.Model;
using Eremite.Model.Effects;
using Eremite.Model.State;
using Eremite.Services;
using HarmonyLib;
using UniRx;

internal static partial class Program
{
    // Unity RNG is unavailable outside the player. Keep the actual depletion loop.
    private static bool FirstFood(ref int __result) { __result = 0; return false; }
    private static GoodModel Stock(string key)
    {
        var good = Empty<GoodModel>();
        Name(good, key);
        return good;
    }

    private static void Periodic(bool reload, bool boundary = false)
    {
        var patch = new Harmony("GG.Timer.Tests.Periodic");
        patch.Patch(AccessTools.Method(typeof(BaseMB), "LogInfo", new[] { typeof(object) }),
            prefix: new HarmonyMethod(typeof(Program).GetMethod("SkipUnityLog", Static)));
        patch.Patch(typeof(RNG).GetMethod("Int", new[] { typeof(int), typeof(int) }),
            prefix: new HarmonyMethod(typeof(Program).GetMethod("FirstFood", Static)));
        try
        {
            if (boundary) PeriodicOrder(true, true, true);
            else foreach (var foreignFirst in new[] { true, false }) PeriodicOrder(reload, foreignFirst);
        }
        finally { patch.UnpatchSelf(); }
    }

    private const string flour = "[Crafting] Flour", berries = "[Food Raw] Berries", eggs = "[Food Raw] Eggs", water = "[Water] Drizzle Water";

    private static EffectModel[] TickModels(GameModelService models, string prefix)
    {
        var plugin = Assembly.LoadFrom("ATS.GG-Integration.dll");
        Func<string, EffectModel> child = name => (EffectModel)FormatterServices.GetUninitializedObject(
            plugin.GetType("AtS.GGintegration.Game.Periodic" + name, true));
        var foreign = prefix == "Foreign.";
        var supply = foreign ? Empty<GoodsPerMinEffectModel>() : (GoodsPerMinEffectModel)child("Supply");
        supply.good = new GoodRef { good = Stock(flour), amount = 5 };
        var loss = foreign ? Empty<RemoveGoodsInTimeEffectModel>() : (RemoveGoodsInTimeEffectModel)child("Loss");
        loss.possibleGoods = new[] { Stock(berries), Stock(eggs) };
        loss.interval = 10; loss.amount = 5;
        var rain = foreign ? Empty<WaterPerMinEffectModel>() : (WaterPerMinEffectModel)child("Rain");
        rain.water = Empty<WaterModel>(); rain.water.good = Stock(water);
        rain.interval = 1.2f; rain.amount = 1;
        var children = new EffectModel[] { supply, loss, rain };
        if (!foreign) Check(children.All(c => !c.IsPerk), "P native children never add a second HUD slot");
        foreach (var model in children)
        {
            Name(model, prefix + model.GetType().Name + ".v1.Tick");
            models.Register(model);
        }
        return children;
    }

    // Test-only bridge to the actual wrapper lifecycle. No extra clock or save data.
    private static EffectModel[] childrenUnderTest;
    private static void Schedule() => ChangeSchedules(childrenUnderTest, "OnApply", 9);
    private static void Unschedule() => ChangeSchedules(childrenUnderTest, "OnRemove", 9);
    private static void ChangeSchedules(EffectModel[] children, string method, int id)
    {
        foreach (var child in children) child.GetType().GetMethod(method, Private | BindingFlags.Public)
            .Invoke(child, new object[] { EffectContextType.None, "", id });
    }

    private static void PeriodicOrder(bool reload, bool foreignFirst, bool missingTick = false)
    {
        string file = "periodic-" + foreignFirst;
        if (missingTick) file = "history/2872953-out/" + file;
        var snapshot = reload ? Load(file) : Empty<GameState>();
        if (!reload)
        {
            snapshot.engine = Empty<EngineState>();
            snapshot.effects = new EffectsState();
            snapshot.goods = new GoodsStorageState();
            snapshot.trends = new TrendsState();
            snapshot.effects.bonusWaterTanksCapacity = 1;
        }
        var game = Empty<GameController>();
        var services = Empty<GameServices>();
        var state = Empty<StateService>();
        var models = new GameModelService();
        var store = Empty<StorageService>();
        var main = Empty<Storage>();
        var buildings = Empty<BuildingsService>();
        Set(buildings, "<Storages>k__BackingField", new Dictionary<int, Storage> { { 1, main } });
        Set(buildings, "<RainCatchers>k__BackingField", new Dictionary<int, RainCatcher>());
        Set(buildings, "<Extractors>k__BackingField", new Dictionary<int, Extractor>());
        Set(store, "main", main);
        Set(state, "state", snapshot);
        Set(services, "<StateService>k__BackingField", state);
        Set(services, "<GameTimeService>k__BackingField", Empty<GameTimeService>());
        Set(services, "<GameModelService>k__BackingField", models);
        Set(services, "<BuildingsService>k__BackingField", buildings);
        Set(services, "<StorageService>k__BackingField", store);
        Set(services, "<RainpunkService>k__BackingField", Empty<RainpunkService>());
        var board = Empty<GameBlackboardService>();
        Set(board, "<GoodAdded>k__BackingField", new Subject<Good>());
        Set(board, "<GoodRemoved>k__BackingField", new Subject<Good>());
        Set(board, "<OnGoodDiscovered>k__BackingField", new Subject<string>());
        Set(services, "<GameBlackboardService>k__BackingField", board);
        Set(game, "<GameServices>k__BackingField", services);
        typeof(GameController).GetField("<Instance>k__BackingField", Static).SetValue(null, game);
        var schedules = new[] { snapshot.effects.goodsPerMin, snapshot.effects.goodsToRemove, snapshot.effects.waterPerMinute };
        EffectModel[] owned = null;
        foreach (var foreign in new[] { foreignFirst, !foreignFirst })
        {
            var children = TickModels(models, foreign ? "Foreign." : "ATS.GG-Integration.");
            if (!foreign) owned = children;
            if (!reload) ChangeSchedules(children, "OnApply", foreign ? 7 : 9);
        }
        Func<List<TimedGoodsEffectState>, TimedGoodsEffectState> ours = list => list.Single(x => x.contextId == 9);
        Func<List<TimedGoodsEffectState>, TimedGoodsEffectState> other = list => list.Single(x => x.contextId == 7);
        var update = typeof(StorageService).GetMethod("UpdateGoodsEffects", Private);
        Action<float> advance = now => { snapshot.engine.time = now; update.Invoke(store, null); };
        if (!reload)
        {
            foreach (var list in schedules) other(list).nextTick = 1000;
            main.Store(new Good(berries, 2)); main.Store(new Good(eggs, 4));
            advance(1.2f); advance(2.4f);
            Check(main.GetAmount(water) == 1 && ours(schedules[2]).nextTick > 3.5f, "P02 full tank skips without banking");
            main.Remove(new Good(water, 1));
            advance(2.4f);
            Check(main.GetAmount(water) == 0, "P02 paused before next tick");
            advance(10);
            Check(Math.Abs(ours(schedules[2]).nextTick - 4.8f) < 0.001f, "P02 large time step processes one overdue tick per update");
            Check(main.GetAmount(berries) + main.GetAmount(eggs) == 1 && main.GetAmount(water) == 1, "P03 shared limit across stocks");
            advance(20); advance(30);
            Check(main.GetAmount(berries) + main.GetAmount(eggs) == 0 && ours(schedules[1]).nextTick == 40, "P03 no negative stock");
            main.Store(new Good(eggs, 7));
            advance(40);
            Check(main.GetAmount(eggs) == 2, "P03 no shortage debt");
            advance(50); advance(59.9f);
            for (var n = 0; n < 60 && ours(schedules[2]).nextTick <= 59.9f; n++) advance(59.9f);
            Check(main.GetAmount(flour) == 0, "P01 no advance payment");
            Save(snapshot, file);
        }
        Check(schedules.Select((list, i) => list.Count == 2 && models.GetEffect(ours(list).model) == owned[i] &&
            other(list).nextTick == 1000).All(ok => ok), "P dynamic lookup and schedule identity: " + file + " reload=" + reload);
        Check(ours(schedules[0]).nextTick == 60 && ours(schedules[1]).nextTick == 60 &&
            Math.Abs(ours(schedules[2]).nextTick - 60) < 0.001f, "P all deadlines before tick: reload=" + reload);
        if (missingTick)
        {
            var record = ours(schedules[0]);
            record.model = "ATS.GG-Integration.PeriodicFlour.v1.Tick";
            Save(snapshot, "missing-tick");
            var damaged = Load("missing-tick");
            Set(state, "state", damaged);
            damaged.engine.time = 60;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                Exception failure = null;
                try { update.Invoke(store, null); }
                catch (TargetInvocationException ex) { failure = ex.InnerException; }
                Check(failure is KeyNotFoundException && failure.Message.Contains(record.model) && main.GetAmount(flour) == 0 &&
                    ours(damaged.effects.goodsPerMin).nextTick == 60, "B3 missing Tick interrupts storage without delivery: " + attempt);
            }
            Save(damaged, "missing-tick-retry");
            var retry = Load("missing-tick-retry");
            Set(state, "state", retry);
            var returned = Empty<GoodsPerMinEffectModel>();
            Name(returned, record.model);
            returned.good = ((GoodsPerMinEffectModel)owned[0]).good;
            models.Register(returned);
            update.Invoke(store, null);
            update.Invoke(store, null);
            Check(main.GetAmount(flour) == 5 && ours(retry.effects.goodsPerMin).nextTick == 120 && other(retry.effects.goodsPerMin).nextTick == 1000,
                "B3 returned Tick after resave delivers once");
            // Storage runs independently of the plugin binding. Reproduce the risk
            // of trusting the parent refusal to suppress a second native record.
            var duplicate = Load("missing-tick-retry");
            duplicate.effects.goodsPerMin.Add(ours(Load("missing-tick-retry").effects.goodsPerMin));
            Save(duplicate, "duplicate-tick");
            var twice = Load("duplicate-tick");
            Set(state, "state", twice);
            var initial = main.GetAmount(flour);
            update.Invoke(store, null);
            Check(main.GetAmount(flour) - initial == 2 * returned.good.amount &&
                twice.effects.goodsPerMin.Count(r => r.contextId == 9 && r.nextTick == 120) == 2,
                "B3 reproduced native double delivery for duplicate schedule");
            return;
        }
        advance(60); advance(60);
        Check(main.GetAmount(flour) == 5 && ours(schedules[0]).nextTick == 120, "P01 tick at 60 exactly once");
        advance(120);
        main.Store(new Good(eggs, 9));
        main.Remove(new Good(water, 1));
        foreach (var list in schedules) ours(list).nextTick = 180;
        if (foreignFirst) advance(180);
        var finish = Assembly.LoadFrom("ATS.GG-Integration.dll").GetType("AtS.GGintegration.Game.PeriodicExpiry", true).GetMethod("Finish", Static);
        Action<float> expire = end =>
        {
            foreach (var child in owned) finish.Invoke(null, new object[] { store, snapshot.effects, child, 9, end });
        };
        expire(178.99f);
        Check(main.GetAmount(flour) == (foreignFirst ? 15 : 10), "P outside grace window");
        expire(reload ? 179 : 180);
        Check(main.GetAmount(flour) == 15 && main.GetAmount(eggs) == 4 && main.GetAmount(water) == 1,
            "P exactly one final native operation including +1s, storage first=" + foreignFirst);
        ChangeSchedules(owned, "OnRemove", 9);
        expire(180);
        main.Remove(new Good(eggs, 4));
        main.Store(new Good(eggs, 6));
        main.Remove(new Good(water, 1));
        advance(180); advance(240);
        Check(main.GetAmount(eggs) == 6 && main.GetAmount(water) == 0, "P no losses or water after removal");
        Check(main.GetAmount(flour) == 15 && schedules.All(l => l.Count == 1 && other(l).nextTick == 1000),
            "P expiry boundary, no later grants, foreign schedule intact: storage first=" + foreignFirst);
        advance(1000);
        Check(main.GetAmount(flour) == 20 && main.GetAmount(eggs) == 1 &&
            main.GetAmount(water) == 1 && schedules.All(l => other(l).nextTick > 1000), "P foreign schedules still execute");
        ChangeSchedules(new[] { owned[1] }, "OnApply", 9);
        var drain = (RemoveGoodsInTimeEffectModel)owned[1];
        var fuel = new[] { "[Mat Raw] Wood", "[Crafting] Coal", "[Crafting] Oil", "[Crafting] Sea Marrow" };
        drain.possibleGoods = fuel.Select(Stock).ToArray();
        drain.amount = 2;
        foreach (var key in fuel) main.Store(new Good(key, 1));
        expire(1010);
        Check(fuel.Sum(k => main.GetAmount(k)) == 2, "P04 shared fuel loss");
        var waters = new[] { "[Water] Clearance Water", water, "[Water] Storm Water" };
        drain.possibleGoods = waters.Select(Stock).ToArray();
        drain.amount = 4;
        snapshot.effects.bonusWaterTanksCapacity = 10;
        foreach (var key in waters) main.Store(new Good(key, 2));
        var before = waters.Sum(k => main.GetAmount(k));
        expire(1020);
        Check(before >= 4 && waters.Sum(k => main.GetAmount(k)) == before - 4, "P05 shared rainwater loss");
        ChangeSchedules(new[] { drain }, "OnRemove", 9);
    }
}
