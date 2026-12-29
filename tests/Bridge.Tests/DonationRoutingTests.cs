using System;
using System.Collections.Generic;
using System.Linq;
using AtS.GGintegration.Game;
using AtS.GGintegration.Interaction;

internal static class DonationRoutingTests
{
    public static void Run(Action<string, Func<bool>> check)
    {
        const string order = "GiftGold GiftGoods GiftGoodGoods GiftFuel StealFuel StealGoods StealFood StealAllFood GiftFood " +
            "DestroyRoads DestroyBuilding TraderArrival NewVillager ExpelVillager BloodFlower UpQueen DownQueen RandomOre " +
            "SmallCache Riot WanderingTrader Contraband RandomCornerstone Giants RandomBuff RandomDebuff RandomMixed Strike";
        check("routing: published priority", () => string.Join(" ", DonationCatalog.All.Select(x => x.Key)) == order);
        check("routing: trader duration follows native interval", () => DonationCatalog.All.Single(x => x.Key == GameAction.WanderingTrader)
            .Description.Contains("half the normal visit duration"));
        check("routing: Giants v1 parameters", () => DonationCatalog.All.Single(x => x.Key == GameAction.Giants)
            .Description.Contains("double size, +20% movement, +50% carrying capacity (round up), -10% production speed for 180 game seconds"));
        var calls = new List<string>();
        GameBridge Bridge(string owner) => new(new TemporaryCommands(
            () => { calls.Add(owner + ":direct"); return ActionResult.NoTarget; },
            category => { calls.Add(owner + ":" + category); return ActionResult.Applied(owner); },
            () => { calls.Add(owner + ":strike"); return ActionResult.NoTarget; }));
        var first = Bridge("A");
        var second = Bridge("B");
        check("routing: session isolation, direct Giants and three distinct draws", () =>
            first.Execute(GameAction.Giants).Status == ActionStatus.NoTarget &&
            second.Execute(GameAction.RandomBuff).Subject == "B" &&
            first.Execute(GameAction.RandomDebuff).Subject == "A" &&
            second.Execute(GameAction.RandomMixed).Subject == "B" &&
            second.Execute(GameAction.Strike).Status == ActionStatus.NoTarget &&
            calls.SequenceEqual(new[] { "A:direct", "B:Buff", "A:Debuff", "B:Mixed", "B:strike" }));
    }
}
