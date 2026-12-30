using System.Linq;
using Eremite;
using Eremite.Services;

namespace AtS.GGintegration.Game;

internal static class TradeActions
{
    public static ActionResult CallTrader()
    {
        var trade = GameMB.TradeService;
        if (trade == null) return ActionResult.Unavailable;
        // ForceTraderArrival also overwrites a trader already assigned to the visit.
        if (trade.IsMainTraderInTheVillage() || trade.GetNextMainTrader() != null) return ActionResult.NoTarget;
        // The native random picker assumes at least one candidate. Reuse its exact predicates.
        var settings = Serviceable.Settings;
        if (trade is not TradeService service || settings == null || settings.traders == null)
            return ActionResult.Unavailable;
        if (!settings.traders.Any(t => t != null && service.IsAlive(t) && service.IsUnlocked(t)))
            return ActionResult.Rejected(DonationCatalog.NoTraders);
        trade.ForceRandomTraderArrival();
        var trader = trade.GetNextMainTrader();
        return ActionResult.Applied(trader == null ? null : trader.displayName?.Text);
    }
}
