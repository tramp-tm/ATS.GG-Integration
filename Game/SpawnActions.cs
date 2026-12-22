using System.Linq;
using Eremite;
using Eremite.Buildings;
using Eremite.Model.Effects;
using UnityEngine;

namespace AtS.GGintegration.Game;

internal static class SpawnActions
{
    private const int _maxSpawnAttempts = 256;

    public static ActionResult BloodFlower() => SpawnRelicNearHearth("Spawn Blood Flower Near Hearth", "Blightrot - Clone");
    public static ActionResult SmallCache() => SpawnRelicNearHearth("Spawn Small Cache Near Hearth", "RewardChest_T1");

    private static bool CanSpawn() => GameMB.ReputationService?.IsGameFinished() == false &&
        GameMB.StateService?.World != null && GameMB.MapService != null && GameMB.GladesService != null &&
        GameMB.BuildingsService != null && GameMB.FitnessService != null;

    private static ActionResult SpawnRelicNearHearth(string effectName, string relicName)
    {
        var settings = MB.Settings;
        if (settings == null || !CanSpawn() || !settings.ContainsEffect(effectName) ||
            settings.GetEffect(effectName) is not SpawnBuildingAroundHearth effect || effect == null ||
            effect.toSpawn?.Length != 1 || effect.toSpawn[0] is not RelicModel model ||
            model == null || model.Name != relicName) return ActionResult.Unavailable;

        // Reuse the native placement rules, not OnApply (random count and its own news).
        if (!effect.Fits(model)) return ActionResult.NoTarget;
        var field = effect.FindFieldToSpawn(model);
        return field == Constants.Vector2IntNone ? ActionResult.NoTarget : Create(model, field);
    }

    public static ActionResult WanderingTrader()
    {
        var settings = MB.Settings;
        if (!CanSpawn() || settings == null || settings.Relics == null || GameMB.TradeService == null)
            return ActionResult.Unavailable;
        var fields = GameMB.MapService.Fields;
        if (fields == null) return ActionResult.Unavailable;
        var candidates = settings.Relics.Where(r => r != null &&
            (r.Name is "Glade Trader - The Hermit" or "Glade Trader - The Seer" or "Glade Trader - The Shaman") &&
            GameMB.FitnessService.Fits(r)).ToArray();
        if (candidates.Length == 0) return ActionResult.Rejected(DonationCatalog.NoTraders);
        var model = candidates[Random.Range(0, candidates.Length)];
        var field = FindRandomField(fields.width, fields.height, p => FitsTrader(model, p));
        return field.HasValue ? Create(model, field.Value, trader: true) : ActionResult.NoTarget;
    }

    private static ActionResult Create(RelicModel model, Vector2Int field, bool trader = false)
    {
        var name = model.displayName?.Text;
        var icon = model.icon;
        var created = new BuildingCreator().CreateCompletedBuilding(model, field, 0, false);
        if (created == null || created is not Relic relic || created.BuildingModel != model)
            return ActionResult.Failed("Unexpected result creating " + model.Name);
        if (trader)
        {
            // Construction starts tier 0 synchronously. Only shift this instance’s removal deadline.
            var now = GameMB.GameTime;
            var state = relic.state;
            if (state.currentDynamicEffect == 0 && state.nextDynamicEffectChange > now)
                state.nextDynamicEffectChange = now + (state.nextDynamicEffectChange - now) * 0.5f;
        }
        return ActionResult.Applied(name, icon, created);
    }

    internal static Vector2Int? FindRandomField(int width, int height, System.Func<Vector2Int, bool> fits)
    {
        if (width <= 0 || height <= 0) return null;
        for (int attempt = 0; attempt < _maxSpawnAttempts; attempt++)
        {
            var p = new Vector2Int(Random.Range(0, width), Random.Range(0, height));
            if (fits(p)) return p;
        }
        return null;
    }

    private static bool FitsTrader(RelicModel model, Vector2Int p)
    {
        var map = GameMB.MapService;
        var glades = GameMB.GladesService;
        var end = new Vector2Int(p.x + model.size.x - 1, p.y + model.size.y - 1);
        if (!map.InBounds(end) || !map.CanPlaceOnGrid(model, p, 0, false)) return false;
        for (int x = p.x; x <= end.x; x++)
        for (int y = p.y; y <= end.y; y++)
        {
            var cell = new Vector2Int(x, y);
            if (glades.IsGlade(cell) || !map.IsTraversable(cell)) return false;
        }
        return true;
    }
}
