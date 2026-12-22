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
        return ActionResult.Applied($"{villager.raceModel.displayName} {villager.state.name}");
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
        var name = target.state.name;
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
        return ActionResult.Applied(name);
    }
}
