using System.Globalization;

namespace AtS.GGintegration.Interaction;

internal enum GameAction
{
    GiftGold, GiftGoods, GiftGoodGoods, StealFood, StealAllFood, GiftFood,
    DestroyRoads, DestroyBuilding, TraderArrival, NewVillager, ExpelVillager, StealGoods,
    GiftFuel, StealFuel, BloodFlower, UpQueen, DownQueen, RandomOre, SmallCache, Riot, WanderingTrader, Contraband,
    RandomCornerstone, Giants, RandomBuff, RandomDebuff, RandomMixed, Strike
}

internal sealed class GameCommand(GameAction action, string? userName)
{
    public GameAction Action { get; } = action;
    public string? UserName { get; } = DisplayName(userName);

    internal static string? DisplayName(string? name) => name == null ? null : DisplayText.Shorten(name, DisplayText.NameLimit);
}

internal static class DisplayText
{
    public const int NameLimit = 36;

    // Reserve one UTF-16 unit for the ellipsis, even for an oversized first element.
    public static string Shorten(string text, int limit)
    {
        text = text.Trim();
        if (text.Length <= limit) return text;
        var elements = StringInfo.GetTextElementEnumerator(text);
        int end = 0;
        while (elements.MoveNext() && elements.ElementIndex < limit) end = elements.ElementIndex;
        return text.Substring(0, end) + "…";
    }
}
