using System.Collections.Generic;
using System.Linq;
using AtS.GGintegration.Interaction;
using Eremite.Model;
using Eremite.Services;

namespace AtS.GGintegration.Game;

internal static class StorageActions
{
    private static bool IsUsable(GoodModel model) => model != null && model.isActive &&
        !string.IsNullOrEmpty(model.displayName?.key) && !string.IsNullOrEmpty(model.Name);

    // HUD categories mix raw and manufactured goods. Use stable asset names, not localized labels.
    private static GameAction? GiftPool(GoodModel model)
    {
        if (model.eatable) return GameAction.GiftFood;
        return model.Name switch
        {
            "[Mat Raw] Algae" or "[Mat Raw] Clay" or "[Mat Raw] Leather" or "[Mat Raw] Plant Fibre" or
            "[Mat Raw] Reeds" or "[Mat Raw] Resin" or "[Mat Raw] Scales" or "[Mat Raw] Stone" or
            "[Mat Raw] Wood" or "[Metal] Copper Ore" or "[Food Raw] Grain" or "[Food Raw] Herbs" or
            "[Crafting] Coal" or "[Crafting] Sea Marrow" or "[Crafting] Salt" => GameAction.GiftGoods,

            "[Mat Processed] Bricks" or "[Mat Processed] Fabric" or "[Mat Processed] Planks" or
            "[Mat Processed] Pipe" or "[Crafting] Dye" or "[Crafting] Flour" or "[Crafting] Oil" or
            "[Metal] Copper Bar" or "[Metal] Crystalized Dew" or "[Vessel] Barrels" or "[Vessel] Pottery" or
            "[Vessel] Waterskin" or "[Needs] Ale" or "[Needs] Boots" or "[Needs] Coats" or "[Needs] Incense" or
            "[Needs] Scrolls" or "[Needs] Tea" or "[Needs] Training Gear" or "[Needs] Wine" or
            "[Tools] Simple Tools" => GameAction.GiftGoodGoods,
            _ => null
        };
    }

    public static ActionResult GiftGold()
    {
        var storage = GameService.StorageService;
        var settings = Serviceable.Settings;
        if (storage == null || settings == null) return ActionResult.Unavailable;
        return Gift(storage, settings.tradeCurrency, 1);
    }

    public static ActionResult GiftRandom(GameAction action)
    {
        var storage = GameService.StorageService;
        var settings = Serviceable.Settings;
        if (storage == null || settings == null || settings.Goods == null) return ActionResult.Unavailable;
        var candidates = settings.Goods.Where(model => IsUsable(model) && model != settings.tradeCurrency &&
            model.showStorageAmount && model.isOnHUD && GiftPool(model) == action).ToList();
        if (candidates.Count == 0) return ActionResult.NoTarget;
        return Gift(storage, candidates.RandomElement(), 10);
    }

    private static ActionResult Gift(IStorageService storage, GoodModel model, int amount)
    {
        if (model == null || string.IsNullOrEmpty(model.Name)) return ActionResult.NoTarget;
        var good = new Good(model.Name, amount);
        storage.Store(good, StorageOperationType.Other);
        return ActionResult.Transferred(good);
    }

    public static ActionResult StealFood(bool all)
    {
        var storage = GameService.StorageService;
        var settings = Serviceable.Settings;
        if (storage == null || settings == null || settings.Goods == null) return ActionResult.Unavailable;
        var food = settings.Goods.Where(model => IsUsable(model) && model.eatable &&
            storage.GetAmount(model.Name) > 0).ToList();
        if (food.Count == 0) return ActionResult.NoTarget;
        if (!all) food = [food.RandomElement()];

        var stolen = new List<Good>();
        foreach (var model in food)
        {
            if (model == null) continue;
            var amount = storage.GetAmount(model.Name);
            if (amount <= 0) continue;
            var good = new Good(model.Name, amount);
            storage.Remove(good, StorageOperationType.Other);
            stolen.Add(good);
        }
        return stolen.Count == 0 ? ActionResult.NoTarget : ActionResult.Transferred(stolen.ToArray());
    }
}
