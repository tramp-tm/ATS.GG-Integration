using System;
using System.Collections.Generic;
using AtS.GGintegration.Game;
using Eremite.Model.Effects;

namespace AtS.GGintegration;

// Name of the stock asset, not a localized label. Never apply the original perk.
internal sealed class PeriodicEntry(int number, string id, string source, int amount, float interval, string detail)
    : TemporaryEffectEntry(new("Periodic" + id, 1, TemporaryEffectCatalog.DurationSeconds, EffectContextType.None,
        static (state, _) => state.Effects == null ? TargetAvailability.Waiting : TargetAvailability.Ready,
        static (_, _) => new TemporaryDefinitions.Probe()),
        amount > 0 ? EffectCategory.Buff : EffectCategory.Debuff, EffectRepeat.Extend,
        new(source, detail, source, amount > 0 ? EffectFrame.Green : EffectFrame.Red, EffectIconSource.Native), random: true)
{
    public int Number { get; } = number;
    public int Amount { get; } = amount;
    public float Interval { get; } = interval;

    // v1 stock IDs, not localized labels or donor names. Loss order affects selection.
    public IReadOnlyList<string> Targets { get; } = id switch
    {
        "FoodLoss" => ["[Food Raw] Berries", "[Food Raw] Eggs", "[Food Raw] Insects", "[Food Raw] Meat",
            "[Food Raw] Mushrooms", "[Food Raw] Roots", "[Food Raw] Vegetables", "[Food Processed] Biscuits",
            "[Food Processed] Jerky", "[Food Processed] Pickled Goods", "[Food Processed] Pie", "[Food Processed] Skewers",
            "[Food Processed] Porridge", "[Food Raw] Fish", "[Food Processed] Paste"],
        "FuelLoss" => ["[Mat Raw] Wood", "[Crafting] Coal", "[Crafting] Oil", "[Crafting] Sea Marrow"],
        "WaterLoss" => ["[Water] Clearance Water", "[Water] Drizzle Water", "[Water] Storm Water"],
        "ClearanceWater" => ["[Water] Clearance Water"],
        "DrizzleWater" => ["[Water] Drizzle Water"],
        "StormWater" => ["[Water] Storm Water"],
        "Coal" or "Flour" or "Oil" => ["[Crafting] " + id],
        "SeaMarrow" => ["[Crafting] Sea Marrow"],
        "Amber" => ["[Valuable] Amber"],
        "Biscuits" or "Jerky" or "Pie" or "Skewers" => ["[Food Processed] " + id],
        "Pickledgoods" => ["[Food Processed] Pickled Goods"],
        "Berries" or "Eggs" or "Fish" or "Grain" or "Herbs" or "Insects" or "Meat" or "Mushrooms" or "Roots" or "Vegetables" => ["[Food Raw] " + id],
        "Clay" or "Leather" or "Reeds" or "Stone" or "Resin" => ["[Mat Raw] " + id],
        "Fiber" => ["[Mat Raw] Plant Fibre"],
        "CopperBars" => ["[Metal] Copper Bar"],
        "CopperOre" => ["[Metal] Copper Ore"],
        "Ale" or "Boots" or "Coats" or "Incense" or "Scrolls" or "Tea" or "Wine" => ["[Needs] " + id],
        "TrainingGear" => ["[Needs] Training Gear"],
        "Barrels" or "Pottery" => ["[Vessel] " + id],
        "Waterskins" => ["[Vessel] Waterskin"],
        "Tools" => ["[Tools] Simple Tools"],
        _ => throw new ArgumentException(id)
    };

    internal static IEnumerable<Func<TemporaryEffectEntry>> Factories()
    {
        // Append only: the selector numbers are published in the player catalog.
        string[] goods = ["Coal", "Flour", "Oil", "Sea Marrow", "Amber", "Biscuits", "Jerky", "Pickled goods",
            "Pie", "Skewers", "Berries", "Eggs", "Fish", "Grain", "Herbs", "Insects", "Meat", "Mushrooms",
            "Roots", "Vegetables", "Clay", "Leather", "Fiber", "Reeds", "Stone", "Copper Bars", "Copper Ore",
            "Ale", "Boots", "Coats", "Incense", "Manuscripts (paper)", "Tea", "Training Gear", "Wine", "Barrels",
            "Pottery", "Waterskins", "Resin", "Tools"];
        var index = 173;
        foreach (var good in goods)
        {
            var number = ++index;
            var amount = good switch { "Resin" => 3, "Tools" => 2, _ => 5 };
            var source = good == "Eggs" ? "Eggs 5pm Stormbird" : $"{good} {amount}pm";
            var id = good == "Manuscripts (paper)" ? "Scrolls" : good.Replace(" ", "");
            yield return () => new PeriodicEntry(number, id, source, amount, 60, "Reward_Generic_GoodsPerMin_Description");
        }
        const string water = "Effect_Extractor_ClearanceWaterPerMin_Desc";
        yield return () => new PeriodicEntry(214, "ClearanceWater", "Clearence water 50 pm", 1, 1.2f, water);
        yield return () => new PeriodicEntry(215, "DrizzleWater", "Drizzle water 50 pm", 1, 1.2f, water);
        yield return () => new PeriodicEntry(216, "StormWater", "Storm water 50 pm", 1, 1.2f, water);
        yield return () => new PeriodicEntry(217, "FoodLoss", "Outpost_RemoveFoodOverTime - very hard", -5, 10, "Effect_RemoveFoodOverTime_Generic_Desc");
        yield return () => new PeriodicEntry(218, "FuelLoss", "TEST Plague of Fire", -2, 10, "Effect_PlagueOfFire_Desc");
        yield return () => new PeriodicEntry(219, "WaterLoss", "NoxiousMachinery_RemoveWaterOverTime - hard", -4, 10, "Effect_WaterRemove_Generic_Desc");
    }
}
