using System.Linq;
using Eremite;
using Eremite.Buildings;

namespace AtS.GGintegration.Game;

internal static class BuildingActions
{
    public static ActionResult DestroyRoads()
    {
        var owner = GameMB.StateService;
        var service = GameMB.BuildingsService;
        var roads = service?.Roads;
        if (roads == null) return ActionResult.Unavailable;
        // A removal callback can delete or replace another road in the registry.
        var snapshot = roads.Where(entry => entry.Value != null).ToList();
        if (snapshot.Count == 0) return ActionResult.NoTarget;
        string? failure = null;
        try
        {
            foreach (var entry in snapshot)
            {
                if (entry.Value == null || !roads.TryGetValue(entry.Key, out var road) || road != entry.Value) continue;
                road.Remove(false);
                if (!ReferenceEquals(owner, GameMB.StateService) || !ReferenceEquals(service, GameMB.BuildingsService) ||
                    !ReferenceEquals(roads, service.Roads))
                {
                    failure = "Road registry changed during removal";
                    break;
                }
            }
        }
        catch (System.Exception ex) { failure = ex.ToString(); }
        if (roads.Count == 0 && failure == null) return ActionResult.RemovedRoads(snapshot.Count);
        var removed = snapshot.Count(entry => !roads.TryGetValue(entry.Key, out var road) || !ReferenceEquals(road, entry.Value));
        failure ??= "Road removal incomplete or deferred";
        return removed == 0 ? ActionResult.Failed(failure) : ActionResult.Partial(failure, roadsRemoved: removed);
    }

    public static ActionResult RuinBuilding()
    {
        var owner = GameMB.StateService;
        var service = GameMB.BuildingsService;
        var registry = service?.Buildings;
        if (registry == null) return ActionResult.Unavailable;
        var candidates = registry.Where(entry =>
        {
            var b = entry.Value;
            return b != null && b.BuildingModel != null &&
                b.BuildingState != null && b.BuildingModel.canBeRuined && b.BuildingModel.ruin != null &&
                b.IsFinished() && b.CanBeDestroyedByRandomEffects();
        }).ToList();
        if (candidates.Count == 0) return ActionResult.NoTarget;

        // Mirror BuildingDestructionController.Ruin, but never read a removed object.
        var target = candidates.RandomElement();
        var building = target.Value;
        var ruin = building.BuildingModel.ruin;
        var name = building.BuildingModel.displayName?.Text;
        var icon = building.BuildingModel.icon;
        var field = building.Field;
        var rotation = building.BuildingState.rotation;
        var mirror = building.BuildingState.isMirrored;
        var creator = new BuildingCreator();
        try { building.Remove(false); }
        catch (System.Exception ex)
        {
            // IsRemoved is set before unregistering. Only the original registry confirms removal.
            return registry.TryGetValue(target.Key, out var current) && ReferenceEquals(current, building)
                ? ActionResult.Failed(ex.ToString()) : ActionResult.Partial(ex.ToString(), name, icon);
        }
        try
        {
            if (!ReferenceEquals(owner, GameMB.StateService) || !ReferenceEquals(service, GameMB.BuildingsService) ||
                !ReferenceEquals(registry, service.Buildings) ||
                registry.TryGetValue(target.Key, out var current) && !ReferenceEquals(current, building))
                return ActionResult.Partial("Building registry changed during removal", name, icon);
            var created = ruin == null ? null : creator.CreateCompletedBuilding(ruin, field, rotation, mirror);
            return created == null
                ? ActionResult.Partial("Building removed but ruin creation failed", name, icon)
                : ActionResult.Applied(name, icon, created);
        }
        catch (System.Exception ex)
        {
            return ActionResult.Partial($"Building removed but ruin creation failed: {ex}", name, icon);
        }
    }
}
