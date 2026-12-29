#if !MOCK_PAYMENTS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AtS.GGintegration;
using AtS.GGintegration.Game;
using AtS.GGintegration.Interaction;
using Eremite.Controller;
using Eremite.Model.Effects;
using UnityEngine.UI;

internal static partial class Program
{
    static void HudSlots(TemporaryEffectModel timer)
    {
        using var frames = new TemporaryFrames();
        var slots = (System.Collections.IDictionary)typeof(TemporaryFrames).GetField("_slots", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frames);
        var pool = Enumerable.Range(0, 8).Select(_ => new Image { sprite = new(), type = Image.Type.Sliced }).ToArray();
        for (var i = 0; i < 100; i++) foreach (var image in pool) frames.Bind(image, timer, false);
        Check(slots.Count == pool.Length, "HUD: repeated use of eight native slots stays bounded");
        for (var i = 0; i < 64; i++)
        {
            var old = new Image { sprite = new() };
            frames.Bind(old, timer, false);
            UnityEngine.Object.Destroy(old);
        }
        var fresh = new Image { sprite = new() };
        frames.Bind(fresh, timer, false);
        Console.WriteLine($"HUD retention: live={pool.Length + 1}, retained={slots.Count}");
        Check(slots.Count == pool.Length + 1, "HUD: destroyed images do not accumulate on slot replacement");
        var foreign = new UnityEngine.Color(.2f, .4f, .6f);
        pool[0].type = Image.Type.Filled;
        pool[0].color = foreign;
        frames.Bind(pool[0], null, true);
        Check(pool[0].overrideSprite == pool[0].sprite && pool[0].type == Image.Type.Filled && pool[0].color == foreign,
            "HUD: restore sprite without overwriting later type and color");
        var replacement = pool[1].overrideSprite = new UnityEngine.Sprite();
        pool[1].color = foreign;
        frames.Dispose();
        Check(slots.Count == 0 && pool[1].overrideSprite == replacement && pool[1].color == foreign && replacement.DestroyCount == 0 &&
            fresh.overrideSprite == fresh.sprite, "HUD: settlement exit clears slots and leaves foreign overrides alone");
    }

    static void HudFailures()
    {
        var entry = TemporaryDefinitions.Catalog.Current("ProductionBoost");
        var catalog = new TemporaryEffectCatalog(() => entry, () => TemporaryDefinitions.Catalog.Current("Giants"),
            () => TemporaryDefinitions.Catalog.Saved("ATS.GG-Integration.Giant.v1"));
        foreach (var after in new[] { false, true })
        {
            var game = GameController.Instance = new GameController();
            var services = game.GameServices;
            var perks = services.PerksService;
            var state = services.StateService;
            var queue = state.HookedEffects;
            var models = services.GameModelService;
            var name = entry.Definition.Name;
            var label = after ? "after mutation" : "before mutation";
            TemporaryEffectModel Timer() => (TemporaryEffectModel)models.GetEffect(name);
            void Fault() => throw new InvalidOperationException(label);
            void Fail(bool enabled)
            {
                perks.BeforeChange = enabled && !after ? Fault : null;
                perks.AfterChange = enabled && after ? Fault : null;
            }
            using (var reg = new TemporaryRegistration(models, catalog))
            {
                reg.Register();
                reg.Bind(state);
                Fail(true);
                var start = reg.StartRandom(EffectCategory.Buff);
                var timer = Timer();
                if (!after) HudSlots(timer);
                Check(start.Status == ActionStatus.Partial && start.Failure.Contains("HUD") && timer.Applies == 1 &&
                    state.Effects.globalProductionRateBonus == 0.25f && queue.toAdd.Count == 2, "HUD: confirmed start, failed AddPerk " + label);
                Check(GameNotifications.Publish(GameAction.RandomBuff, start, "guest") && GameBridge.LastTooltip.Contains("Отображение значка не подтверждено") &&
                    GameBridge.LastTooltip.Contains(timer.DisplayName), "HUD: news separates applied effect from its slot " + label);
                Fail(false);
                reg.Update(); reg.Update();
                Check(perks.Visible.GetValueOrDefault(name) == 1 && perks.Adds == (after ? 1 : 2), "HUD: retry only missing slot " + label);
                Check(perks.OnPerksChanged.Count == 1, "HUD: refresh after interrupted add notification " + label);
                perks.Visible.Clear();
                Fail(true);
                var extend = reg.StartRandom(EffectCategory.Buff);
                Fail(false);
                reg.Update(); reg.Update();
                Check(extend.Status == ActionStatus.Partial && extend.Failure.Contains("HUD") && perks.Visible.GetValueOrDefault(name) == 1 &&
                    queue.toAdd.Single(r => r.isRemovalHook).hooks[0].currentFloatAmount == -180 && timer.Applies == 1,
                    "HUD: extension committed once despite AddPerk failure " + label);
                perks.Visible.Clear();
                reg.Update();
                Check(perks.HasPerk(name) && timer.Applies == 1, "HUD: repair externally lost slot without a payment " + label);
                perks.Visible.Clear();
                perks.BeforeChange = () => { perks.BeforeChange = null; reg.Update(); };
                reg.Update();
                Check(perks.Visible.GetValueOrDefault(name) == 1, "HUD: nested refresh cannot add a second stack " + label);
                perks.Hidden = true;
                var adds = perks.Adds;
                Check(reg.StartRandom(EffectCategory.Buff).Status == ActionStatus.Partial && perks.Adds == adds,
                    "HUD: hidden perk is not a visible slot and cannot be stacked " + label);
                perks.Hidden = false;
                perks.Visible.Clear();
            }
            using var restored = new TemporaryRegistration(models, catalog);
            restored.Register();
            Fail(true);
            restored.Bind(state);
            Fail(false);
            restored.Update(); restored.Update();
            Check(perks.Visible.GetValueOrDefault(name) == 1 && Timer().Applies == 0 && state.Effects.globalProductionRateBonus == 0.25f,
                "HUD: restore retries presentation only " + label);
            var record = queue.toAdd.Single(r => r.isRemovalHook);
            var changes = perks.OnPerksChanged.Count;
            Fail(true);
            Timer().Remove(record.contextType, record.contextModel, record.contextId);
            queue.toAdd.Clear(); queue.toRemove.Clear();
            restored.Update();
            var attempts = perks.Removes;
            Fail(false);
            restored.Update(); restored.Update();
            Check(!perks.HasPerk(name) && perks.Removes == attempts + (after ? 0 : 1) && Timer().Removes == 1 &&
                Timer().Session.Find(name, record.contextId) == null && state.Effects.globalProductionRateBonus == 0,
                "HUD: cleanup outlives queue drain without repeating undo " + label);
            Check(perks.OnPerksChanged.Count == changes + 1, "HUD: refresh after interrupted removal notification " + label);
            state.Actors.villagers.Add(new() { id = 1 });
            perks.IgnoreAdd = true;
            var giants = restored.StartGiants();
            Check(giants.Status == ActionStatus.Partial && giants.Failure.Contains("HUD"), "HUD: direct Giants verifies silent add failure " + label);
            Check(GameNotifications.Publish(GameAction.Giants, giants, "guest") && GameBridge.LastTooltip.Contains("Отображение значка не подтверждено"),
                "HUD: Giants reports the presentation failure " + label);
            perks.IgnoreAdd = false;
            restored.Update();
            Check(perks.Visible.Count == 1 && queue.toAdd.Count == 2, "HUD: one Giants slot after recovery " + label);
        }
    }
}
#endif
