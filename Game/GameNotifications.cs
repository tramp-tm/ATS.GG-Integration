using System.Text;
using AtS.GGintegration.Interaction;
using Eremite.Services;

namespace AtS.GGintegration.Game;

internal static class GameNotifications
{
    public static bool Publish(GameAction action, ActionResult result, string? user)
    {
        var news = Serviceable.NewsService;
        if (news == null || result.Status is not (ActionStatus.Applied or ActionStatus.Partial or ActionStatus.NoTarget)) return false;

        var item = DonationCatalog.Get(action);
        var sender = PlainText(GameCommand.DisplayName(user));
        if (sender.Length == 0) sender = "Неизвестный";
        var rejected = result.Status == ActionStatus.NoTarget;
        var eventText = rejected ? item.NoTarget : item.Success;
        var description = rejected ? result.Subject ?? item.Reason : Details(result);
        if (description == null) return false;
        if (result.Status == ActionStatus.Partial)
            (eventText, description) = DonationCatalog.PartialNews(action, description);
        var title = $"{sender} {eventText}";
        news.PublishNews(title, description, icon: result.Icon == null ? null : result.Icon, broadcaster: result.Broadcaster);
        return true;
    }

    private static string? Details(ActionResult result)
    {
        if (result.RoadsRemoved is int count) return string.Format(DonationCatalog.RoadsDetail, count);
        if (result.Goods == null) return PlainText(result.Subject);
        var settings = Serviceable.Settings;
        if (settings == null) return null;
        var tooltip = new StringBuilder();
        foreach (var good in result.Goods)
        {
            if (tooltip.Length > 0) tooltip.Append("\n");
            tooltip.Append(good.ToIconNameString(settings));
        }
        return tooltip.ToString();
    }

    // Keep game-generated item icons intact, but never interpret a viewer name as TMP markup.
    private static string PlainText(string? value) => (value ?? string.Empty).Trim()
        .Replace("<", "‹").Replace(">", "›").Replace("\r", " ").Replace("\n", " ").Replace("\\", "＼");
}
