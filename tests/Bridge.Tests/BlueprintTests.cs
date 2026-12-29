using System;
using AtS.GGintegration.Game;
using static AtS.GGintegration.Interaction.GameAction;
using static AtS.GGintegration.Game.ActionStatus;
using Eremite;
using Eremite.Buildings;
using Eremite.Model;
using Eremite.Services;

internal static class BlueprintTests
{
    public static void Run(GameBridge bridge, Action<string, Func<bool>> check)
    {
        var pool = GameMB.BiomeService.wildcards = new BlueprintDouble[] { new(), new(), new() };
        var grants = GameMB.EffectsService;
        GameMB.GameContentService.Known.Add(pool[0].building);
        MB.MetaConditionsService.Known.Add(pool[0].building);
        check("no blueprint already known or locked by progression", () => bridge.Execute(Contraband).Status == NoTarget && grants.Picks == 0);
        MB.MetaConditionsService.Known.Add(pool[1].building);
        MB.MetaConditionsService.Known.Add(pool[2].building);
        GameMB.ReputationService.Finished = true;
        check("no blueprint after settlement end", () => bridge.Execute(Contraband).Status == Unavailable && grants.Picks == 0);
        GameMB.ReputationService.Finished = false;
        check("one wildcard per donation without unlocking a building", () => bridge.Execute(Contraband).Status == Applied &&
            grants.Picks == 1 && GameMB.GameContentService.Known.Count == 1);
        check("wildcards stack up to remaining choices", () => bridge.Execute(Contraband).Status == Applied && grants.Picks == 2 &&
            bridge.Execute(Contraband).Status == NoTarget && grants.Picks == 2);
    }
}
