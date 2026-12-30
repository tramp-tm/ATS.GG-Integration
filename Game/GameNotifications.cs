using System.Text;
using AtS.GGintegration.Interaction;
using Eremite.Services;

namespace AtS.GGintegration.Game;

internal enum StrikeNotice { Start, Joined, Refresh }

internal sealed class StrikeReport(StrikeNotice notice, int participants = 0, int population = 0, string? decoration = null)
{
    public StrikeNotice Notice { get; } = notice;
    public int Participants { get; } = participants;
    public int Population { get; } = population;
    public string? Decoration { get; } = decoration;
}

internal static class GameNotifications
{
    public static bool PublishStrike(StrikeNotice notice, UnityEngine.Sprite? icon, string? user = null,
        int participants = 0, int population = 0, string? decoration = null)
    {
        var news = Serviceable.NewsService;
        if (news == null) return false;
        var sender = Sender(user);
        const string refresh = "Продолжительность забастовки обновлена до 3 минут.";
        string title, detail;
        switch (notice)
        {
            case StrikeNotice.Start:
                if (participants <= 0 || population < participants) return false;
                var place = decoration == null
                    ? "Не найдя подходящего места для митинга, бастующие собираются у Древнего очага."
                    : string.IsNullOrWhiteSpace(decoration) ? "Бастующие собираются возле украшения."
                    : $"Бастующие собираются возле украшения «{PlainText(decoration)}».";
                var noun = population % 10 == 1 && population % 100 != 11 ? "поселенца" : "поселенцев";
                title = $"{sender} {DonationCatalog.Get(GameAction.Strike).Success}";
                detail = $"{sender} подговорил {participants} из {population} {noun} прекратить работу. {place} Забастовка продлится 3 минуты.";
                break;
            case StrikeNotice.Joined:
            case StrikeNotice.Refresh:
                title = $"{sender} поддержал бастующих!";
                detail = notice == StrikeNotice.Joined ? "К забастовке присоединились остальные поселенцы. " + refresh : refresh;
                break;
            default: return false;
        }
        news.PublishNews(title, detail, icon: icon, broadcaster: null);
        return true;
    }

    private static string Sender(string? user)
    {
        var name = PlainText(GameCommand.DisplayName(user));
        return name.Length == 0 ? "Неизвестный" : name;
    }

    public static bool Publish(GameAction action, ActionResult result, string? user)
    {
        var news = Serviceable.NewsService;
        if (news == null || result.Status is not (ActionStatus.Applied or ActionStatus.Partial or ActionStatus.NoTarget)) return false;
        if (action == GameAction.Strike && result.Status == ActionStatus.Applied)
            return result.Strike is { } report && PublishStrike(report.Notice, result.Icon, user,
                report.Participants, report.Population, report.Decoration);

        var item = DonationCatalog.Get(action);
        var sender = Sender(user);
        var rejected = result.Status == ActionStatus.NoTarget || action == GameAction.Strike && result.Status == ActionStatus.Partial;
        var eventText = rejected ? item.NoTarget : item.Success;
        var description = rejected ? result.Subject ?? item.Reason : Details(action, result);
        if (description == null) return false;
        if (result.HudPending)
            description += ". Эффект действует. Отображение значка не подтверждено.";
        else if (!rejected && result.Status == ActionStatus.Partial)
            (eventText, description) = DonationCatalog.PartialNews(action, description);
        var title = $"{sender} {eventText}";
        news.PublishNews(title, description, icon: result.Icon == null ? null : result.Icon, broadcaster: result.Broadcaster);
        return true;
    }

    private static string? Details(GameAction action, ActionResult result)
    {
        // StartRandom builds the tooltip from the game model, including native TMP item icons.
        if (action is GameAction.RandomBuff or GameAction.RandomDebuff or GameAction.RandomMixed && result.Subject is { } text)
            return text;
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
