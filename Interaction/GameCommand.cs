using System.Globalization;

namespace AtS.GGintegration.Interaction;

internal enum GameAction
{
    GiftGold, GiftGoods, GiftGoodGoods, StealFood, StealAllFood, GiftFood,
    DestroyRoads, DestroyBuilding, TraderArrival, NewVillager, ExpelVillager, StealGoods,
    GiftFuel, StealFuel, BloodFlower, UpQueen, DownQueen, RandomOre, SmallCache, Riot, WanderingTrader, Contraband,
    RandomCornerstone
}

internal sealed class GameCommand(GameAction action, string? userName)
{
    public GameAction Action { get; } = action;
    public string? UserName { get; } = DisplayName(userName);

    // Bound UTF-16 storage even for a single very long combining sequence.
    internal static string? DisplayName(string? name)
    {
        const int limit = 36;
        name = name?.Trim();
        if (name == null || name.Length <= limit) return name;
        var elements = StringInfo.GetTextElementEnumerator(name);
        int end = 0;
        while (elements.MoveNext() && elements.ElementIndex < limit) end = elements.ElementIndex;
        return name.Substring(0, end) + "…";
    }
}
