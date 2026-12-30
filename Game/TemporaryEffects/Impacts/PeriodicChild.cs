using System;
using System.Collections.Generic;
using System.Linq;
using Eremite;
using Eremite.Controller;
using Eremite.Model;
using Eremite.Model.Effects;
using Eremite.Model.State;
using Eremite.Services;
using UnityEngine;

namespace AtS.GGintegration.Game;

// StorageService resolves the saved child by name. Only the parent owns a HUD slot.
internal sealed class PeriodicSupply : GoodsPerMinEffectModel { public override bool IsPerk => false; }
internal sealed class PeriodicRain : WaterPerMinEffectModel { public override bool IsPerk => false; }
internal sealed class PeriodicLoss : RemoveGoodsInTimeEffectModel { public override bool IsPerk => false; }

internal sealed class PeriodicChild(EffectModel model, bool restoreOnly)
{
    public EffectModel Model { get; } = model;
    public bool RestoreOnly => restoreOnly;
    private sealed class Detail(EffectModel child) : LocaText
    {
        public override string Text => child.Description;
    }

    public static PeriodicChild? Create(PeriodicEntry entry, TemporaryEffectModel parent)
    {
        var settings = Serviceable.Settings;
        var assets = settings.effects ?? [];
        EffectModel? Find(string name) => Array.Find(assets, e => e != null && e.Name == name);
        var hud = entry.Presentation!;
        var source = Find(hud.Icon);
        // A different schedule may still reference the exact target. Never borrow
        // the suspect donor, its quantities, or its ordering for this fallback.
        var others = assets.Where(e => e != null && e.Name != hud.Icon);
        GoodModel? Stock(string key) => UniqueTarget(
            (settings.Goods ?? []).OfType<GoodModel>().Where(g => g != null && g.Name == key),
            others.OfType<GoodsPerMinEffectModel>().Select(e => e.good?.good).OfType<GoodModel>()
                .Concat(others.OfType<RemoveGoodsInTimeEffectModel>().SelectMany(e => e.possibleGoods ?? []))
                .Where(g => g != null && g.Name == key));
        EffectModel child;
        var target = entry.Targets[0];
        var fallback = false;
        switch (entry)
        {
            case { Interval: 60, Amount: > 0 }:
                var supplied = (source as GoodsPerMinEffectModel)?.good?.good;
                fallback = supplied == null || supplied.Name != target;
                var good = fallback ? Stock(target) : supplied;
                if (good == null) return null;
                var delivery = ScriptableObject.CreateInstance<PeriodicSupply>();
                delivery.good = new GoodRef { good = good, amount = entry.Amount };
                child = delivery;
                parent.overrideIcon = fallback ? good.icon : source!.overrideIcon ?? good.icon;
                parent.displayName = fallback ? good.displayName : source!.displayName;
                break;
            case { Amount: > 0 }:
                var rain = (source as WaterPerMinEffectModel)?.water;
                fallback = rain?.good?.Name != target;
                if (fallback) rain = UniqueTarget(
                    (settings.Waters ?? []).Where(w => w != null && w.good != null && w.good.Name == target),
                    others.OfType<WaterPerMinEffectModel>().Select(e => e.water)
                        .Where(w => w != null && w.good != null && w.good.Name == target));
                if (rain == null) return null;
                var water = ScriptableObject.CreateInstance<PeriodicRain>();
                water.water = rain;
                water.interval = entry.Interval;
                water.amount = entry.Amount;
                child = water;
                parent.overrideIcon = rain.good.icon;
                parent.displayName = rain.good.displayName;
                break;
            case { Amount: < 0 }:
                var candidates = (source as RemoveGoodsInTimeEffectModel)?.possibleGoods;
                fallback = candidates == null || !candidates.Select(g => g?.Name).SequenceEqual(entry.Targets);
                var goods = fallback ? entry.Targets.Select(key => Stock(key)!).ToArray() : (GoodModel[])candidates!.Clone();
                if (goods.Any(g => g == null)) return null;
                var drain = ScriptableObject.CreateInstance<PeriodicLoss>();
                drain.possibleGoods = goods;
                drain.interval = entry.Interval;
                drain.amount = -entry.Amount;
                child = drain;
                var title = entry.Definition.Id == "PeriodicWaterLoss" ? Find("Noxious Machinery - Water Remove and Spawn Cyst - hard") : source;
                parent.displayName = title?.displayName ?? source?.displayName ?? parent.displayName;
                parent.overrideIcon = title?.overrideIcon ?? parent.overrideIcon;
                break;
            default: return null;
        }
        child.name = entry.Definition.Name + ".Tick";
        child.displayName = parent.displayName;
        child.description = new LocaText { key = hud.Detail };
        child.formatDescription = true;
        parent.description = new Detail(child) { key = hud.Detail };
        parent.instantEffects = [parent.ImpactModel, child];
        return new PeriodicChild(child, fallback);
    }

    private static T? UniqueTarget<T>(IEnumerable<T> catalog, IEnumerable<T> references) where T : class
    {
        var matches = catalog.Take(2).ToArray();
        if (matches.Length == 0) matches = references.Distinct().Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private List<TimedGoodsEffectState> Records(EffectsState state) => Model switch
    {
        GoodsPerMinEffectModel => state.goodsPerMin,
        WaterPerMinEffectModel => state.waterPerMinute,
        _ => state.goodsToRemove
    };

    public bool Available(TemporaryEffects session, string name)
    {
        var services = GameController.Instance.GameServices;
        if (restoreOnly || services.StorageService is not StorageService || !ReferenceEquals(services.GameModelService.GetEffect(Model.Name), Model)) return false;
        if (Model is GoodsPerMinEffectModel supply && !((IModel)supply.good.good).IsActive ||
            Model is WaterPerMinEffectModel water && !((IModel)water.water.good).IsActive) return false;
        var active = session.Active(name);
        var records = Records(session.Owner.Effects);
        return active == null ? !records.Exists(r => r.model == Model.Name) : Owns(session.Owner, active.Key.ContextId);
    }

    public bool Owns(IStateService owner, int id)
    {
        var records = Records(owner.Effects);
        var i = records.FindIndex(r => r.model == Model.Name);
        return i >= 0 && records[i].contextId == id && records.FindLastIndex(r => r.model == Model.Name) == i;
    }

    public void Cancel(IStateService owner, int id) => Records(owner.Effects).RemoveAll(r => r.model == Model.Name && r.contextId == id);

    public void Finish(IStateService owner, int id, float overrun)
    {
        var services = GameController.Instance.GameServices;
        if (overrun < 0 || services.StorageService is not StorageService storage) return;
        try { PeriodicExpiry.Finish(storage, owner.Effects, Model, id, services.GameTimeService.Time - overrun); }
        catch (Exception ex) { Plugin.LogError($"Last tick failed {Model.Name}: {ex}"); }
    }
}
