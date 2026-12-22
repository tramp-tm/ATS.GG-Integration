using System;
using AtS.GGintegration.Interaction;

namespace AtS.GGintegration.Game;

internal sealed class GameBridge
{
    public ActionResult Execute(GameAction action) => action switch
    {
        GameAction.GiftGold => StorageActions.GiftGold(),
        GameAction.GiftFood or GameAction.GiftGoods or GameAction.GiftGoodGoods => StorageActions.GiftRandom(action),
        GameAction.StealFood => StorageActions.StealFood(false),
        GameAction.StealAllFood => StorageActions.StealFood(true),
        GameAction.DestroyRoads => BuildingActions.DestroyRoads(),
        GameAction.DestroyBuilding => BuildingActions.RuinBuilding(),
        GameAction.TraderArrival => TradeActions.CallTrader(),
        GameAction.NewVillager => VillagerActions.Spawn(),
        GameAction.ExpelVillager => VillagerActions.Exile(),
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };
}
