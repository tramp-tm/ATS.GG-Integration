using System.Linq;
using Eremite;
using Eremite.Buildings;

namespace AtS.GGintegration.Game;

internal static class BuildingActions
{
    public static ActionResult DestroyRoads()
    {
        var roads = GameMB.BuildingsService?.Roads;
        if (roads == null) return ActionResult.Unavailable;
        bool attempted = false;
        // A removal callback can delete or replace another road in the registry.
        foreach (var entry in roads.ToList())
        {
            if (entry.Value == null || !roads.TryGetValue(entry.Key, out var road) || road != entry.Value) continue;
            attempted = true;
            road.Remove(false);
        }
        if (!attempted) return ActionResult.NoTarget;
        return roads.Count == 0 ? ActionResult.Applied()
            : ActionResult.Failed("Road removal incomplete or deferred");
    }

    public static ActionResult RuinBuilding()
    {
        var registry = GameMB.BuildingsService?.Buildings;
        if (registry == null) return ActionResult.Unavailable;
        var candidates = registry.Values.Where(b => b != null && b.BuildingModel != null &&
            b.BuildingState != null && b.BuildingModel.canBeRuined && b.BuildingModel.ruin != null &&
            b.IsFinished() && b.CanBeDestroyedByRandomEffects()).ToList();
        if (candidates.Count == 0) return ActionResult.NoTarget;

        // Mirror BuildingDestructionController.Ruin, but never read a removed object.
        var building = candidates.RandomElement();
        var ruin = building.BuildingModel.ruin;
        var name = building.BuildingModel.AggregationName;
        var field = building.Field;
        var rotation = building.BuildingState.rotation;
        var mirror = building.BuildingState.isMirrored;
        var creator = new BuildingCreator();
        building.Remove(false);
        if (ruin == null || creator.CreateCompletedBuilding(ruin, field, rotation, mirror) == null)
            return ActionResult.Failed("Building removed but ruin creation failed");
        return ActionResult.Applied(name);
    }
}
