using System.Text;
using AtS.GGintegration.Interaction;
using Eremite.Services;

namespace AtS.GGintegration.Game;

internal static class GameNotifications
{
    public static bool Publish(GameAction action, ActionResult result, string? user)
    {
        var news = Serviceable.NewsService;
        if (news == null || result.Status is not (ActionStatus.Applied or ActionStatus.NoTarget)) return false;

        var sender = PlainText(user);
        string title;
        var tooltip = new StringBuilder();
        if (result.Status == ActionStatus.NoTarget)
        {
            var rejection = NotificationText.NoTarget(action);
            title = rejection.Title;
            tooltip.Append(rejection.Reason);
        }
        else
        {
            title = NotificationText.Success(action);
            tooltip.Append(title);
            if (sender.Length > 0) title += " · " + sender;
            if (!string.IsNullOrWhiteSpace(result.Subject)) tooltip.Append("\n").Append(PlainText(result.Subject));
            if (result.Goods != null)
            {
                var settings = Serviceable.Settings;
                if (settings == null) return false;
                foreach (var good in result.Goods)
                    tooltip.Append("\n").Append(good.ToIconNameString(settings));
            }
        }
        if (sender.Length > 0) tooltip.Append("\n").Append(NotificationText.Initiator(sender));
        news.PublishNews(title, tooltip.ToString());
        return true;
    }

    // Keep game-generated item icons intact, but never interpret a viewer name as TMP markup.
    private static string PlainText(string? value) => (value ?? string.Empty).Trim()
        .Replace("<", "‹").Replace(">", "›").Replace("\r", " ").Replace("\n", " ").Replace("\\", "＼");
}
