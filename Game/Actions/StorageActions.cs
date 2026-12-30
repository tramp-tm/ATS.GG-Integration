using System.Collections.Generic;
using System.Linq;
using AtS.GGintegration.Interaction;
using Eremite.Buildings;
using Eremite.Model;
using Eremite.Services;

namespace AtS.GGintegration.Game;

internal static class StorageActions
{
    private static bool IsUsable(GoodModel model) => model != null && model.isActive &&
        !string.IsNullOrEmpty(model.displayName?.key) && !string.IsNullOrEmpty(model.Name);

    private static HashSet<GoodModel> TraderGoods(Settings settings)
    {
        var offered = new HashSet<GoodModel>();
        foreach (var trader in settings.traders ?? [])
        {
            if (trader == null) continue;
            foreach (var item in trader.guaranteedOfferedGoods ?? [])
                if (item != null && item.amount > 0 && item.good != null) offered.Add(item.good);
            foreach (var item in trader.offeredGoods ?? [])
                if (item != null && item.amount > 0 && item.weight > 0 && item.good != null) offered.Add(item.good);
        }
        return offered;
    }

    private static HashSet<GoodModel> RecipeGoods(Settings settings, GameAction action)
    {
        var goods = new HashSet<GoodModel>();
        void Collect(WorkshopRecipeModel[] recipes)
        {
            foreach (var recipe in recipes ?? [])
            {
                if (recipe == null) continue;
                if (action is GameAction.GiftGoodGoods or GameAction.StealGoods)
                {
                    var product = recipe.producedGood?.good;
                    if (product != null) goods.Add(product);
                }
                if (action == GameAction.GiftGoodGoods) continue;
                foreach (var group in recipe.requiredGoods ?? [])
                foreach (var item in group?.goods ?? [])
                    if (item != null && item.good != null) goods.Add(item.good);
            }
        }

        foreach (var workshop in settings.workshops ?? [])
            if (workshop != null) Collect(workshop.recipes);
        foreach (var post in settings.blightPosts ?? [])
            if (post != null) Collect(post.recipes);
        return goods;
    }

    private static IEnumerable<GoodModel> EligibleGoods(Settings settings, GameAction action)
    {
        var pool = TraderGoods(settings);
        pool.IntersectWith(RecipeGoods(settings, action));
        foreach (var model in settings.Goods)
        {
            if (!IsUsable(model) || model == settings.tradeCurrency || model.eatable || model.canBeBurned ||
                !pool.Remove(model)) continue;
            yield return model;
        }
    }

    private static IEnumerable<GoodModel> Candidates(Settings settings, GameAction action) => action switch
    {
        GameAction.GiftFuel or GameAction.StealFuel => settings.Goods.Where(model =>
            IsUsable(model) && model != settings.tradeCurrency && model.canBeBurned),
        GameAction.GiftFood or GameAction.StealFood or GameAction.StealAllFood => settings.Goods.Where(model =>
            IsUsable(model) && model != settings.tradeCurrency && model.eatable),
        GameAction.GiftGoods or GameAction.GiftGoodGoods or GameAction.StealGoods => EligibleGoods(settings, action),
        _ => Enumerable.Empty<GoodModel>()
    };

    private static GoodModel? PickByPrice(Settings settings, GameAction action)
    {
        var candidates = new List<(GoodModel Model, double Weight)>();
        double total = 0;
        foreach (var model in Candidates(settings, action))
        {
            if (!(model.tradingSellValue > 0) || float.IsInfinity(model.tradingSellValue)) continue;
            var weight = 1.0 / model.tradingSellValue;
            candidates.Add((model, weight));
            total += weight;
        }
        if (candidates.Count == 0) return null;

        var roll = UnityEngine.Random.value * total;
        foreach (var candidate in candidates)
        {
            roll -= candidate.Weight;
            if (roll < 0) return candidate.Model;
        }
        // Unity includes 1 in Random.value.
        return candidates[candidates.Count - 1].Model;
    }

    public static ActionResult GiftGold(int amount)
    {
        var storage = GameService.StorageService;
        var settings = Serviceable.Settings;
        if (storage == null || settings == null) return ActionResult.Unavailable;
        return Gift(storage, settings.tradeCurrency, amount);
    }

    public static ActionResult GiftRandom(GameAction action, int amount)
    {
        var storage = GameService.StorageService;
        var settings = Serviceable.Settings;
        if (storage == null || settings == null || settings.Goods == null) return ActionResult.Unavailable;
        if (action is GameAction.GiftGoods or GameAction.GiftGoodGoods)
            return Gift(storage, PickByPrice(settings, action), amount);
        if (action is not (GameAction.GiftFood or GameAction.GiftFuel)) return ActionResult.NoTarget;
        var candidates = Candidates(settings, action).ToList();
        return candidates.Count == 0 ? ActionResult.NoTarget : Gift(storage, candidates.RandomElement(), amount);
    }

    private static ActionResult Gift(IStorageService storage, GoodModel? model, int amount)
    {
        if (model == null || !model.isActive || string.IsNullOrEmpty(model.Name)) return ActionResult.NoTarget;
        var good = new Good(model.Name, amount);
        storage.Store(good, StorageOperationType.Other);
        return ActionResult.Transferred(good);
    }

    public static ActionResult StealRandom(GameAction action, int percent)
    {
        var storage = GameService.StorageService;
        var settings = Serviceable.Settings;
        if (storage == null || settings == null || settings.Goods == null) return ActionResult.Unavailable;
        var candidates = Candidates(settings, action)
            .Where(model => storage.GetAmount(model.Name) > 0).ToList();
        if (candidates.Count == 0) return ActionResult.NoTarget;

        var model = candidates.RandomElement();
        if (model == null) return ActionResult.NoTarget;
        var stock = storage.GetAmount(model.Name);
        if (stock <= 0) return ActionResult.NoTarget;
        var stolen = new Good(model.Name, System.Math.Max(1, (int)((long)stock * percent / 100)));
        storage.Remove(stolen, StorageOperationType.Other);
        return ActionResult.Transferred(stolen);
    }

    public static ActionResult StealAllFood()
    {
        var storage = GameService.StorageService;
        var settings = Serviceable.Settings;
        if (storage == null || settings == null || settings.Goods == null) return ActionResult.Unavailable;
        var stolen = new List<Good>();
        var owner = Eremite.GameMB.StateService;
        bool Current() => ReferenceEquals(owner, Eremite.GameMB.StateService) &&
            ReferenceEquals(storage, GameService.StorageService) && ReferenceEquals(settings, Serviceable.Settings);
        try
        {
            foreach (var model in Candidates(settings, GameAction.StealAllFood))
            {
                if (model == null) continue;
                var name = model.Name;
                var amount = storage.GetAmount(name);
                if (amount <= 0) continue;
                var good = new Good(name, amount);
                try { storage.Remove(good, StorageOperationType.Other); }
                catch
                {
                    // A callback may fail after debiting stock. Never infer a delta from a new owner.
                    if (Current())
                    {
                        var left = storage.GetAmount(name);
                        if (left >= 0 && left < amount) stolen.Add(new Good(name, amount - left));
                    }
                    throw;
                }
                stolen.Add(good);
                if (!Current()) return ActionResult.Partial("Storage owner changed", goods: stolen.ToArray());
            }
        }
        catch (System.Exception ex)
        {
            return stolen.Count == 0 ? ActionResult.Failed(ex.ToString()) : ActionResult.Partial(ex.ToString(), goods: stolen.ToArray());
        }
        return stolen.Count == 0 ? ActionResult.NoTarget : ActionResult.Transferred(stolen.ToArray());
    }
}
