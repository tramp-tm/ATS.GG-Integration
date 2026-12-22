using AtS.GGintegration.Events;

namespace AtS.GGintegration.Interaction;

internal enum GameAction
{
    GiftGold, GiftGoods, GiftGoodGoods, StealFood, StealAllFood, GiftFood,
    DestroyRoads, DestroyBuilding, TraderArrival, NewVillager, ExpelVillager
}

internal sealed class GameCommand(GameAction action, DonationReceived donation)
{
    public GameAction Action { get; } = action;
    public DonationReceived Donation { get; } = donation;
}
