using Eremite;

namespace AtS.GGintegration.Game;

internal static class TradeActions
{
    public static ActionResult CallTrader()
    {
        var trade = GameMB.TradeService;
        if (trade == null) return ActionResult.Unavailable;
        // ForceTraderArrival first forces the current visitor to leave.
        if (trade.IsMainTraderInTheVillage()) return ActionResult.NoTarget;
        trade.ForceRandomTraderArrival();
        return ActionResult.Applied();
    }
}
