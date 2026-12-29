using Eremite;

namespace AtS.GGintegration.Game;

internal static class BlueprintActions
{
    public static ActionResult Contraband()
    {
        if (GameMB.ReputationService?.IsGameFinished() != false) return ActionResult.Unavailable;
        var effects = GameMB.EffectsService;
        var content = GameMB.GameContentService;
        var meta = MB.MetaConditionsService;
        var blueprints = GameMB.BiomeService?.Blueprints;
        if (effects == null || content == null || meta == null || blueprints == null || blueprints.wildcards == null)
            return ActionResult.Unavailable;

        // WildcardPopup clamps pending picks to WildcardSearchBar.CountBlueprintsLeft on open.
        int pending = effects.GetWildcardPicksLeft();
        foreach (var option in blueprints.wildcards)
        {
            var building = option.building;
            if (building == null || content.IsUnlocked(building) || !meta.IsUnlocked(building)) continue;
            if (pending-- > 0) continue;
            effects.GrantWildcardPick(1);
            return ActionResult.Applied("Выберите один из доступных чертежей.");
        }
        return ActionResult.NoTarget;
    }
}
