#if !MOCK_PAYMENTS
using System;
using System.Linq;
using AtS.GGintegration;
using AtS.GGintegration.Game;
using Doubles;
using Eremite.Controller;
using Eremite.Model.Effects;
using Newtonsoft.Json;

internal static partial class Program
{
    static void BlockedRestores()
    {
        var settings = Eremite.Services.Serviceable.Settings;
        var previous = GameController.Instance;
        var original = (settings.effects, settings.Goods, settings.Waters);
        var host = new Plugin();
        var priorHost = Plugin.Instance;
        var instance = typeof(Plugin).GetProperty("Instance", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        try
        {
            instance.SetValue(null, host);
            var control = TemporaryDefinitions.Catalog.Current("Mixed01");
            foreach (var id in new[] { "Mixed04", "Mixed13", "Mixed16", "Mixed18", "CacheHostility", "LossHostility",
                "PeriodicFlour", "PeriodicDrizzleWater", "PeriodicFuelLoss" })
            {
                var entry = TemporaryDefinitions.Catalog.Current(id);
                var name = entry.Definition.Name;
                var tick = name + ".Tick";
                settings.effects = [];
                settings.Goods = [];
                settings.Waters = [];
                if (id == "Mixed04") settings.effects = [new TraderIntervalEffectModel { name = ((MixedEntry)entry).Children[0], amount = -0.5f }];
                if (id == "PeriodicFuelLoss") settings.Goods = ((PeriodicEntry)entry).Targets.Skip(1)
                    .Select(key => new Eremite.Model.GoodModel { Name = key }).ToArray();
                foreach (var fault in id == "PeriodicFlour" ? new[] { "target", "missing", "duplicate", "foreign" } : new[] { "target" })
                {
                    var game = GameController.Instance = new GameController();
                    var services = game.GameServices;
                    var state = services.StateService;
                    var queue = state.HookedEffects;
                    var models = services.GameModelService;
                    var records = id == "PeriodicFuelLoss" ? state.Effects.goodsToRemove :
                        id == "PeriodicDrizzleWater" ? state.Effects.waterPerMinute : state.Effects.goodsPerMin;
                    if (fault != "target")
                    {
                        var flour = new Eremite.Model.GoodModel { Name = ((PeriodicEntry)entry).Targets[0] };
                        settings.Goods = [flour];
                        settings.effects = [new GoodsPerMinEffectModel { name = entry.Presentation.Icon, label = new(),
                            overrideIcon = new(), displayName = new() { key = "flour" }, good = new() { good = flour, amount = 5 } }];
                    }
                    if (entry is PeriodicEntry && fault != "missing") records.Add(new() { model = tick, contextId = fault == "foreign" ? 99 : 37, nextTick = 61 });
                    if (fault == "duplicate") records.Add(new() { model = tick, contextId = 37, nextTick = 72 });
                    records.Add(new() { model = "Foreign.Tick", contextId = 37, nextTick = 90 });
                    queue.activeEffects.Add(new() { model = name, contextModel = name, contextId = 37, hooks = [] });
                    queue.activeEffects.Add(new() { model = name, contextModel = name, contextId = 37, isRemovalHook = true,
                        hooks = [new() { currentFloatAmount = -30 }] });
                    queue.toAdd.Add(new() { model = control.Definition.Name, contextModel = control.Definition.Name, contextId = 38, isRemovalHook = true });
                    var before = JsonConvert.SerializeObject(new { queue, records });
                    var start = host.Logger.Lines.Count;
                    using var reg = new TemporaryRegistration(models, new TemporaryEffectCatalog(() => entry, () => control));
                    reg.Register();
                    reg.Bind(state);
                    var timer = (TemporaryEffectModel)models.GetEffect(name);
                    var label = $"blocked {id}/{fault}: ";
                    Check(timer.Session.Find(name, 37) == null && timer.Session.Find(control.Definition.Name, 38) != null &&
                        (entry is not PeriodicEntry || (fault == "target" ? timer.Periodic == null : timer.Periodic is { RestoreOnly: false })),
                        label + "isolated from valid neighbour");
                    reg.RequestNative(id);
                    reg.Update();
                    reg.Update();
                    Check(!timer.CanOffer(timer.Session, null) && timer.TryStart(entry.Definition.Context) is (TimerResult.Unchanged or TimerResult.Conflict) &&
                        reg.StartRandom(entry.Category).Status == ActionStatus.NoTarget, label + "no grant or extension");
                    timer.OnRemove(EffectContextType.ParentEffect, name, 37);
                    Check(timer.Applies == 0 && timer.Removes == 0 && before == JsonConvert.SerializeObject(new { queue, records }) &&
                        host.Logger.Lines.Skip(start).Count(line => line.Contains("Temporary restore blocked " + name)) == 1,
                        label + "one diagnostic; no replay, expiry or schedule changes");
                }
            }
        }
        finally
        {
            instance.SetValue(null, priorHost);
            (settings.effects, settings.Goods, settings.Waters) = original;
            GameController.Instance = previous;
        }
    }

    static void RemovalFailures()
    {
        BlockedRestores();
        var settings = Eremite.Services.Serviceable.Settings;
        var original = settings.effects;
        var entry = (MixedEntry)TemporaryDefinitions.Catalog.Current("Mixed01");
        var catalog = new TemporaryEffectCatalog(() => entry);
        try
        {
            var fallbackGame = GameController.Instance = new GameController();
            var services = fallbackGame.GameServices;
            settings.effects = [];
            using (var fallback = new TemporaryRegistration(services.GameModelService, catalog))
            {
                var name = entry.Definition.Name;
                var effects = services.StateService.Effects;
                effects.harvestingSpeed = effects.plantingSpeed = 0.75f;
                services.EffectsService.Output["[Mat Raw] Wood"] = 4;
                services.StateService.HookedEffects.toAdd.Add(new() { model = name, contextModel = name, contextId = 37, isRemovalHook = true });
                fallback.Register();
                fallback.Bind(services.StateService);
                var roots = (TemporaryEffectModel)services.GameModelService.GetEffect(name);
                Check(roots.Session.Find(name, 37) != null && !roots.CanOffer(roots.Session, null) && fallback.NativeLabel(entry.Definition.Id) == "Эффект недоступен",
                    "donor: missing roots are restore-only, not an offer");
                roots.Remove(EffectContextType.ParentEffect, name, 37);
                Check(effects.harvestingSpeed == 1 && effects.plantingSpeed == 1 && services.EffectsService.Output["[Mat Raw] Wood"] == 3,
                    "donor: absent roots remove only v1 contribution");
            }
            foreach (var active in new[] { false, true })
            foreach (var after in new[] { false, true })
            foreach (var index in new[] { 2, 1, -1 })
            {
                var game = GameController.Instance = new GameController();
                var models = game.GameServices.GameModelService;
                var state = game.GameServices.StateService;
                var queue = state.HookedEffects;
                var leaves = MixedLeaf.Roots(1);
                settings.effects = [new CompositeEffectModel { name = entry.Presentation.Icon, rewards = leaves,
                    displayName = new() { key = "roots" }, description = new() { key = "native details" }, overrideIcon = new(), label = new() }];
                var label = $"removal: active={active} after={after} child={index}";
                string snapshot;
                int id;
                using (var reg = new TemporaryRegistration(models, catalog))
                {
                    reg.Register();
                    reg.Bind(state);
                    var timer = (TemporaryEffectModel)models.GetEffect(entry.Definition.Name);
                    timer.TryStart(EffectContextType.None);
                    var record = queue.toAdd.Single(r => r.isRemovalHook);
                    id = record.contextId;
                    if (active) { queue.activeEffects.AddRange(queue.toAdd); queue.toAdd.Clear(); }
                    if (index >= 0)
                    {
                        leaves[index].ThrowBefore = !after;
                        leaves[index].ThrowAfter = after;
                    }
                    else if (after) timer.AfterQueueRemoval = () => throw new InvalidOperationException();
                    else timer.BeforeQueueRemoval = () => throw new InvalidOperationException();
                    timer.Remove(record.contextType, record.contextModel, id);
                    timer.Remove(record.contextType, record.contextModel, id);
                    timer.UpdateBindings();
                    var binding = timer.Session.Find(timer.Name, id);
                    Check(binding.Removal == RemovalState.Partial && binding.Progress.Children.SequenceEqual(leaves.Select((_, i) =>
                        i == index ? RemovalState.Partial : RemovalState.Confirmed)), label + " identifies every confirmed child");
                    Check(timer.Removes == 1 && queue.toRemove.Count == 1 && timer.Session.Find(timer.Name, id) != null &&
                        game.GameServices.PerksService.Visible.Count == 0, label + " queues once and hides perk");
                    snapshot = JsonConvert.SerializeObject(queue);
                    queue.toAdd.Clear(); queue.activeEffects.Clear(); timer.UpdateBindings();
                    Check(timer.Session.Find(timer.Name, id) != null, label + " waits for removal receipt");
                    queue.toRemove.Clear(); timer.UpdateBindings();
                    Check(timer.Session.Find(timer.Name, id) == null, label + " releases after drain");
                }
                JsonConvert.PopulateObject(snapshot, queue);
                using var restored = new TemporaryRegistration(models, catalog);
                restored.Register();
                restored.Bind(state);
                var loaded = (TemporaryEffectModel)models.GetEffect(entry.Definition.Name);
                loaded.Remove(EffectContextType.ParentEffect, loaded.Name, id);
                Check(loaded.Session.Find(loaded.Name, id) == null && leaves.Select((leaf, i) =>
                    leaf.RemoveCalls == 1 && leaf.Current == (i == index && !after ? 2 : 1)).All(ok => ok), label + " reload never replays undo");
            }
        }
        finally { settings.effects = original; }
    }
}
#endif
