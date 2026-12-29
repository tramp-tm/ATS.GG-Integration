using System;
using System.Collections.Generic;
using AtS.GGintegration.Game;
using static AtS.GGintegration.NativeStat;

namespace AtS.GGintegration;

// v1: SO name, signed units/percentage points and game localization keys. Never localize the save ID.
internal static class NativeBatch
{
    internal static IEnumerable<Func<TemporaryEffectEntry>> Factories()
    {
        // Keep the original F8 numbers. Retired entries are still needed to undo individual saved bonuses.
        var index = 0;
        foreach (var spec in Specs())
        {
            var number = ++index;
            var group = Group(spec);
            if (group == null) yield return () => spec.Entry(true, number);
            else
            {
                // Brewery singles were retired after the 180-second catalog shipped.
                var savedSeconds = group[0] == "Brewery" ? 180 : 120;
                yield return () => spec.Entry(false, 0, savedSeconds);
                if (spec.Key == group[0]) yield return () => spec.Combine(group).Entry(true, number);
            }
        }
    }

    private static string[]? Group(NativeModifier spec) => (spec.Stat, spec.Key) switch
    {
        (Output, "[Water] Clearance Water" or "[Water] Drizzle Water" or "[Water] Storm Water") =>
            ["[Water] Clearance Water", "[Water] Drizzle Water", "[Water] Storm Water"],
        (BuildingOutput or BuildingSpeed, "Brewery" or "Flawless Brewery") => ["Brewery", "Flawless Brewery"],
        (BuildingOutput, "Herb Garden" or "Hallowed Herb Garden") => ["Herb Garden", "Hallowed Herb Garden"],
        (BuildingOutput, "SmallFarm" or "Hallowed SmallFarm") => ["SmallFarm", "Hallowed SmallFarm"],
        (BuildingSpeed, "Fishing Hut" or "Primitive Fishing Hut") => ["Fishing Hut", "Primitive Fishing Hut"],
        (BuildingOutput or BuildingExtra, "Forager\u0027s Camp" or "Primitive Forager\u0027s Camp") =>
            ["Forager\u0027s Camp", "Primitive Forager\u0027s Camp"],
        (BuildingExtra, "Herbalist\u0027s Camp" or "Primitive Herbalist\u0027s Camp") =>
            ["Herbalist\u0027s Camp", "Primitive Herbalist\u0027s Camp"],
        (BuildingExtra, "Trapper\u0027s Camp" or "Primitive Trapper\u0027s Camp") =>
            ["Trapper\u0027s Camp", "Primitive Trapper\u0027s Camp"],
        _ => null
    };

    private static NativeModifier Good(int amount, string key, string title) => new(Output, amount, key, title,
        amount > 0 ? "Reward_Generic_GoodsRawProduction_Description" : key == "[Metal] Crystalized Dew"
            ? "Effect_Generic_GoodsRawProductionPenalty_Description" : "Reward_PerkCrafter_NegativeRawProd_Desc");

    private const string Tools = "Reward_ReinforcedTools_Name";
    private const string Production = "Reward_Generic_BuildingProduction_Description";
    private const string Faster = "Reward_Generic_ProductionRate_Generic_Faster_Description";
    private const string Slower = "Effect_GlobalProductionSlower_Generic";
    private const string CapacityText = "Reward_Generic_ProfessionCapacity_ManyMore_Description";
    private const string SpeedText = "VillagerPerk_Needs_SpeedBonus_Desc";
    private const string Speed = "Effect_HearthProductionSpeed_Desc";
    private const string Chance = "VillagerPerk_Proficiency_Desc";
    private const string Amount = "Reward_Generic_GoodsRawProductionShort_Desc";

    private static IEnumerable<NativeModifier> Specs()
    {
        yield return Good(3, "[Needs] Training Gear", "Reward_RawProdBonus_TrainingGear_Name");
        yield return Good(2, "[Mat Processed] Planks", "Reward_ReinforcedSawBlades_Name");
        yield return Good(1, "[Mat Raw] Wood", "Reward_SteelAxe_Name");
        yield return Good(1, "[Crafting] Salt", "Reward_SaltRawProd_Name");
        yield return Good(1, "[Mat Raw] Algae", "Reward_AlgaeRawProd_Name");
        yield return Good(1, "[Mat Raw] Scales", "Reward_ScalesRawProd_Name");
        yield return Good(2, "[Mat Raw] Clay", "Reward_SteelShovel_Name");
        yield return Good(2, "[Mat Raw] Leather", "Reward_RawProdBonus_Leather_Name");
        yield return Good(2, "[Mat Raw] Plant Fibre", "Reward_RawProd_PlantFibre_Name");
        yield return Good(2, "[Mat Raw] Reeds", "Reward_LeatherGloves_Name");
        yield return Good(2, "[Mat Raw] Resin", "Reward_RawProd_Resin_Name");
        yield return Good(2, "[Mat Raw] Stone", "Reward_SteelPickaxe_Name");
        yield return Good(2, "[Metal] Copper Ore", "Reward_CopperRawProd_Name");
        yield return Good(2, "[Food Raw] Berries", "Reward_BerriesRawProd_Name");
        yield return Good(2, "[Food Raw] Eggs", "Reward_EggContainers_Name");
        yield return Good(2, "[Food Raw] Grain", "Reward_MoldSupply_Name");
        yield return Good(2, "[Food Raw] Herbs", "Reward_RawProd_Herbs_Name");
        yield return Good(2, "[Food Raw] Insects", "Reward_InsectLure_Name");
        yield return Good(2, "[Food Raw] Meat", "Reward_Nets_Name");
        yield return Good(2, "[Food Raw] Mushrooms", "Reward_RawProd_Mushroom_Name");
        yield return Good(2, "[Food Raw] Roots", "Reward_SteelPenknifes_Name");
        yield return Good(2, "[Food Raw] Vegetables", "Reward_RawProd_Vegetables_Name");
        yield return Good(1, "[Food Raw] Fish", "Reward_FishRawProd_Name");
        yield return Good(1, "[Other] Fishing Bait", "Good_FishingBait_Name");
        yield return Good(3, "[Food Processed] Biscuits", "Reward_BiscuitsRawProd_Name");
        yield return Good(3, "[Food Processed] Jerky", "Reward_JerkyRawProd_Name");
        yield return Good(3, "[Food Processed] Paste", "Reward_PasteRawProd_Name");
        yield return Good(3, "[Food Processed] Pickled Goods", "Reward_PickleJars_Name");
        yield return Good(3, "[Food Processed] Pie", "Reward_BiggerOvens_Name");
        yield return Good(3, "[Food Processed] Porridge", "Reward_PuffedGrain_Name");
        yield return Good(3, "[Food Processed] Skewers", "Reward_SkewersRawProd_Name");
        yield return Good(2, "[Mat Processed] Bricks", "Reward_RawProdBricks_Name");
        yield return Good(2, "[Mat Processed] Fabric", "Reward_ReinforcedNeedles_Name");
        yield return Good(2, "[Metal] Copper Bar", "Reward_RawProdCopperBar_Name");
        yield return Good(2, "[Metal] Crystalized Dew", "Reward_CrystalizedDewRawProd_Name");
        yield return Good(1, "[Mat Processed] Pipe", "Reward_RawProdPipes_Name");
        yield return Good(1, "[Tools] Simple Tools", "Reward_RawProdCopperTools_Name");
        yield return Good(2, "[Crafting] Coal", "Reward_CoalRawProd_Name");
        yield return Good(2, "[Crafting] Dye", "Reward_RawProdInk_Name");
        yield return Good(2, "[Crafting] Flour", "Reward_HeavyMillStone_Name");
        yield return Good(2, "[Crafting] Oil", "Reward_OilRawProd_Name");
        yield return Good(2, "[Crafting] Sea Marrow", "Reward_FossilLeaching_Name");
        yield return Good(2, "Blight Fuel", "Reward_FuelMixed_Name");
        yield return Good(3, "[Needs] Ale", "Reward_BiggerBarrels_Name");
        yield return Good(3, "[Needs] Boots", "Reward_BootsRawProd_Name");
        yield return Good(3, "[Needs] Coats", "Reward_AncientSewingTechnique_Name");
        yield return Good(3, "[Needs] Incense", "Reward_Incense_Name");
        yield return Good(3, "[Needs] Scrolls", "Reward_PaperRawProd_Name");
        yield return Good(3, "[Needs] Tea", "Reward_TeaRawProd_Name");
        yield return Good(3, "[Needs] Wine", "Reward_RawProdWine_Name");
        yield return Good(2, "[Vessel] Barrels", "Reward_RawProdBonus_Barrels_Name");
        yield return Good(2, "[Vessel] Pottery", "Reward_RainPoweredPotteryWheel_Name");
        yield return Good(2, "[Vessel] Waterskin", "Reward_AdvancedLeatherworking_Name");
        yield return Good(1, "[Packs] Pack of Building Materials", "Order_IBBuildingMaterials_Name");
        yield return Good(1, "[Packs] Pack of Crops", "Reward_MorePacksOfCrops_Name");
        yield return Good(1, "[Packs] Pack of Luxury Goods", "Good_PackofLuxuryGoods_Name");
        yield return Good(1, "[Packs] Pack of Provisions", "Reward_RawProdBonus_PackOfProvisions_Name");
        yield return Good(1, "[Packs] Pack of Trade Goods", "Good_PackofTradeGoods_Name");
        yield return Good(1, "[Water] Clearance Water", "Effect_StormWaterProdBonus_Name");
        yield return Good(1, "[Water] Drizzle Water", "Effect_StormWaterProdBonus_Name");
        yield return Good(1, "[Water] Storm Water", "Effect_StormWaterProdBonus_Name");
        yield return Good(-2, "[Food Processed] Pickled Goods", "Good_PickledGoods_Name");
        yield return Good(-2, "[Needs] Tea", "Good_Tea_Name");
        yield return Good(-1, "[Metal] Crystalized Dew", "Reward_CrystalizedDewRawProd_Name");

        const string ovens = "Reward_BakeryProd50_Name";
        const string pumps = "Reward_RainPumps_Name";
        const string beer = "Reward_BreweryProd50_Name";
        const string fishing = "Effect_FishingSpeed_Name";
        foreach (var (key, volume, name, extra, speed, rateName) in new (string, int, string, bool, int, string)[]
        {
            ("Apothecary", 50, ovens, false, 0, ""), ("Bakery", 50, ovens, false, 50, "Reward_BreadPeels_Name"),
            ("Brewery", 50, beer, false, 50, pumps), ("Flawless Brewery", 50, beer, false, 50, pumps),
            ("Butcher", 50, "Reward_ButcherProd50_Name", false, 0, ""), ("Clothier", 50, ovens, false, 0, ""),
            ("Crude Workstation", 50, "Reward_CrudeWorkstationProd50_Name", false, 50, "Reward_BuildingMaterialsForPlanks_Name"),
            ("Makeshift Post", 50, "Effect_ExtraProductionForRelicsInProgress_Name", false, 0, ""),
            ("Provisioner", 50, ovens, false, 0, ""), ("Supplier", 50, ovens, false, 0, ""),
            ("Forager\u0027s Camp", 50, Tools, true, 0, ""), ("Primitive Forager\u0027s Camp", 50, Tools, true, 0, ""),
            ("Harvester Camp", 50, Tools, true, 0, ""), ("Herbalist\u0027s Camp", 50, Tools, true, 0, ""),
            ("Stonecutter\u0027s Camp", 50, Tools, true, 0, ""), ("Trapper\u0027s Camp", 50, Tools, true, 0, ""),
            ("Woodcutters Camp", 50, Tools, true, 30, "Reward_QuickWoodcutting_Name"),
            ("Primitive Herbalist\u0027s Camp", 0, "", true, 0, ""), ("Primitive Trapper\u0027s Camp", 0, "", true, 0, ""),
            ("Mine", 30, "Reward_MineProd30_Name", false, 100, "Building_Mine_Name"),
            ("Smithy", 100, "Building_Smithy_Name", false, 50, "Building_Smithy_Name"),
            ("Blight Post", 0, "", false, 50, "Building_BlightPost_Name"), ("Cookhouse", 0, "", false, 50, "Building_Cookhouse_Name"),
            ("Smokehouse", 0, "", false, 50, "Reward_FlavourEnhancer_Name"),
            ("Fishing Hut", 0, "", false, 25, fishing), ("Primitive Fishing Hut", 0, "", false, 25, fishing)
        })
        {
            if (volume != 0) yield return new(BuildingOutput, volume, key, name, Production);
            if (extra) yield return key == "Woodcutters Camp"
                ? new(BuildingExtra, 100, key, "Reward_SeasonalEffect_IntensiveMutations_Name", "Reward_SeasonalEffect_IntensiveMutations_Desc")
                : new(BuildingExtra, 100, key, "SeasonalEffect_NodesBonuses_Name", "SeasonalEffect_NodesBonuses_Desc");
            if (speed != 0) yield return new(BuildingSpeed, speed, key, rateName, Faster);
        }
        yield return new(BuildingSpeed, -25, "Woodcutters Camp", "Reward_ExploringExpedition_Name", Slower);
        foreach (var key in new[] { "Brineworks", "Clay Pit Workshop", "Greenhouse Workshop", "Grove", "Homestead",
                     "Plantation", "Herb Garden", "Hallowed Herb Garden", "SmallFarm", "Hallowed SmallFarm" })
        {
            yield return new(BuildingOutput, 50, key, Tools, Production);
            // The building template contains a literal plus; use the signed production template for penalties.
            yield return new(BuildingOutput, -50, key, Tools, Amount);
        }

        const string mats = "GoodCategory_BuildingMaterials_Name";
        const string ore = "Order_IIIUpgradeMineCopper_Name";
        const string metal = "Reward_MetalProdBoost_Name";
        const string packs = "GoodCategory_TradeGoods_Name";
        const string gather = "BuildingCategory_Camps_Name";
        yield return new(TagOutput, -50, "Building Material Tag", "ConditionalNeedEffect_BuildingMaterialsProdLess_Name", Amount, mats);
        yield return new(TagOutput, -50, "[Tag] Metal Bars in recipe", "ConditionalNeedEffect_LessMetalProduced_Name", "ConditionalNeedEffect_LessMetalProduced_Desc");
        yield return new(TagOutput, 33, "Fuel Tag", "Reward_FuelRecipeRate_Name", Amount, "GameUI_HearthPanel_Fuel");
        yield return new(TagOutput, 100, "Gathering Tag", "Effect_InstitutionCampsProduction_Name", "Reward_Composite_IncreaseCampProductionForFarmDecrease_Name_Desc");
        yield return new(TagOutput, 50, "Packs Tag", "Reward_PacksRawProd_Name", "Reward_PacksRawProd_Desc");
        yield return new(TagOutput, -50, "Packs Tag", "Effect_BuildingAndPacksProductionHalved_Name", Amount, packs);
        yield return new(TagSpeed, 3, "Building Material Tag", mats, Speed, mats);
        yield return new(TagSpeed, 15, "Complex Food Tag", "NeedCategory_Food_Name", "Reward_PerkCrafter_ComplexFoodProdSpeed_Desc");
        yield return new(TagSpeed, 5, "Fabric Tag", "Good_Fabric_Name", Speed, "Good_Fabric_Name");
        yield return new(TagSpeed, -50, "Fishing Tag", "GameUI_LakePanel_FishingHeader", Slower, "GameUI_LakePanel_FishingHeader");
        yield return new(TagSpeed, 20, "Food Tag", "Effect_FoodProductionSpeed20_Name", "Effect_FoodProductionSpeed20_Desc");
        yield return new(TagSpeed, -15, "Food Tag", "Effect_FoodProductionSpeed50_Name", "Effect_FoodProductionSpeed50_Desc");
        yield return new(TagSpeed, 33, "Fuel Tag", "Reward_FuelRecipeRate_Name", "Reward_FuelRecipeRate_Desc");
        yield return new(TagSpeed, 33, "Ore Tag", ore, Speed, ore);
        yield return new(TagSpeed, 33, "Packs Tag", "Reward_PackProdBoost_Name", "Reward_PackProdBoost_Desc");
        yield return new(TagSpeed, 33, "[Tag] Metal Bars in recipe", metal, "Reward_MetalProdBoost_Desc");
        yield return new(TagSpeed, 30, "Gathering Tag", "ConditionalNeedEffect_SpeedGathering_Name", "ConditionalNeedEffect_SpeedGathering_Desc");
        yield return new(TagSpeed, -50, "Gathering Tag", "ConditionalNeedEffect_SlowGathering_Name", Slower, gather);
        yield return new(TagChance, 8, "Building Material Tag", mats, "Reward_PerkCrafter_BuildingMatsExtraProd_Desc");
        yield return new(TagChance, 8, "Copper Bar and Crystalized Tag", metal, "Reward_PerkCrafter_MetalExtraProd_Desc");
        yield return new(TagChance, 8, "Farm Recipe Tag", "Effect_Biome_FarmsExtraProductionForFertilizer_Name", "Reward_PerkCrafter_FarmsExtraProd_Desc");
        yield return new(TagChance, 3, "Ore Tag", ore, Chance, ore);
        yield return new(TagChance, 5, "Recipe With Water Tag", "GameUI_RainCatcherPanel_RainHeader", Chance, "GameUI_RainCatcherPanel_RainHeader");

        yield return new(JobCapacity, 5, "Builder", "Reward_Builder\u0027sPack_Name", CapacityText);
        yield return new(JobCapacity, 5, "Farmer", "Reward_ProfessionCapacityFarmer_Name", CapacityText);
        yield return new(JobCapacity, 5, "Hauler", "Reward_HaulerCapacity_Name", "Reward_HaulerCapacity_Desc");
        yield return new(JobCapacity, 5, "Scout", "Reward_ProfCapacity_Scout_Name", CapacityText);
        yield return new(JobCapacity, 5, "Woodcutter", "Reward_WoodcutterCapacity5_Name", CapacityText);
        foreach (var job in new[] { "Forager", "Harvester", "Herbalist", "Stonecutter", "Trapper", "Scout" })
            yield return new(JobSpeed, job == "Scout" ? 7 : 15, job, $"Profession_{job}_Name", SpeedText);

        yield return new(Planting, 25, "", "Reward_PlantingRatePlus25_Name", "Reward_Generic_PlantingRate_Description");
        yield return new(Harvest, 25, "", "Reward_HarvestingRatePlus25_Name", "Reward_Generic_HarvestingRate_Description");
        yield return new(FuelUse, 20, "", "Reward_FuelConsumptionWildfire_Name", "Reward_FuelConsumptionGeneric_Desc");
        yield return new(Movement, 25, "", "Reward_VillagerSpeed10_Name", "Reward_VillagerSpeed_Generic_Desc");
        yield return new(Planting, -25, "", "Reward_PlantingRate_Minus50_Name", "GameUI_GameEffects_PlantingSpeed");
        yield return new(Harvest, -25, "", "Reward_HarvestingRate_Minus50_Name", "GameUI_GameEffects_HarvestingSpeed");
        yield return new(FuelUse, -20, "", "Perk_FuelConsumption25Slower_Name", "Perk_FuelConsumptionSlowerGeneric_Desc");
        yield return new(Movement, -25, "", "Reward_RainTotemSlow_Name", "Reward_VillagerSpeed_Generic_Slower_Desc");
        yield return new(Roads, 25, "", "Reward_RoadSpeed10_Name", "Reward_RoadSpeed10_Desc");
        yield return new(OffRoad, -30, "", "Reward_SeasonalEffect_MuddyGround_Name", "Reward_SeasonalEffect_MuddyGround_Desc");
        yield return new(Construction, 50, "", "Reward_FasterConstruction_Name", "Reward_FasterConstruction_Desc");
        yield return new(Construction, -25, "", "GameUI_GameEffects_BuildingPercentageProductionBonus", "GameUI_GameEffects_BuildingPercentageProductionBonus");
        yield return new(Capacity, 3, "", "Reward_InstitutionGlobalCapacity_Name", "Reward_PerkCrafter_GlobalCapacity_Desc");
        yield return new(DoubleChance, 10, "", "Effect_TW_GlobalExtraProd_Name", "Reward_PerkCrafter_DoubleProdChance_Desc");
    }
}
