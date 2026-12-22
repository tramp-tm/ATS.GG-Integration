using System.Linq;
using Eremite;
using Eremite.Characters.Villagers;

namespace AtS.GGintegration.Game;

internal static class VillagerActions
{
    public static ActionResult Spawn()
    {
        var races = GameMB.RacesService;
        var villagers = GameMB.VillagersService;
        if (villagers == null || races == null || races.Races == null) return ActionResult.Unavailable;
        if (races.Races.Length == 0) return ActionResult.NoTarget;
        var race = races.GetRandom();
        if (race == null) return ActionResult.NoTarget;
        var villager = villagers.SpawnNewVillager(race);
        if (villager == null || villager.raceModel == null || villager.state == null)
            return ActionResult.Failed("Villager spawn returned invalid state");
        return Describe(villager);
    }

    private static ActionResult Describe(Villager villager)
    {
        var race = villager.raceModel;
        var name = villager.state.name;
        if (race == null) return ActionResult.Applied(name);
        var label = race.displayName?.Text;
        var subject = string.IsNullOrWhiteSpace(label) ? name :
            string.IsNullOrWhiteSpace(name) ? label : $"{label} — {name}";
        return ActionResult.Applied(subject, race.icon);
    }

    public static ActionResult Riot()
    {
        var villagers = GameMB.VillagersService;
        if (villagers?.Villagers == null || GameMB.ReputationService?.IsGameFinished() != false)
            return ActionResult.Unavailable;

        int released = 0;
        // Snapshot before callbacks; use the same release path as the worker slot in the game UI.
        foreach (var villager in villagers.Villagers.Values.ToArray())
        {
            if (villager == null || villager.state == null || !villager.state.isAlive ||
                villager.IsBoundToWorkplace || !villager.HasWorkplace()) continue;
            villagers.ReleaseFromProfession(villager, manual: true);
            released++;
        }
        return released == 0 ? ActionResult.NoTarget : ActionResult.Applied($"Освобождено рабочих мест: {released}");
    }

    public static ActionResult Exile()
    {
        var effects = GameMB.EffectsService;
        var villagers = GameMB.VillagersService;
        if (effects == null || villagers == null) return ActionResult.Unavailable;
        // DieAsync marks the actor dead before its removal from the registry.
        var living = villagers.Villagers.Values.Where(v => v != null && v.state != null && v.state.isAlive).ToList();
        if (living.Count <= 1) return ActionResult.NoTarget;
        var target = living.RandomElement();
        var result = Describe(target);
        effects.BlockVillagerDeathEffect(PluginInfo.PLUGIN_GUID);
        try
        {
            // Same Die overload and arguments as VillagersService.KillVillagers, but only a live target.
            target.Die(VillagerLossType.Exile, "DonatController", true, 25f, null);
        }
        finally
        {
            effects.RemoveVillagerDeathEffectBlock(PluginInfo.PLUGIN_GUID);
        }
        return result;
    }
}
