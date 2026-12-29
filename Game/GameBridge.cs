using AtS.GGintegration.Interaction;

namespace AtS.GGintegration.Game;

internal sealed class GameBridge(TemporaryCommands effects)
{
    public ActionResult Execute(GameAction action) => DonationCatalog.Get(action).Execute(effects);
}
