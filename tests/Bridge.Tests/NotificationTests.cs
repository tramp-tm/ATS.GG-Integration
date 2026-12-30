using System;
using AtS.GGintegration.Game;
using AtS.GGintegration.Interaction;
using static AtS.GGintegration.Interaction.GameAction;
using Eremite.Model;
using Eremite.Services;

internal static class NotificationTests
{
    // Independent wording contract, not derived from the runtime templates.
    private static readonly (GameAction Key, string Success, string Attempt, string Reason)[] Expected =
    [
        (GiftGold, "передал янтарь", "не смог передать янтарь", "Янтарь недоступен."),
        (GiftGoods, "принёс ресурсы", "не смог принести ресурсы", "Нет доступных ресурсов для передачи."),
        (GiftGoodGoods, "передал товары", "не смог передать товары", "Нет доступных товаров для передачи."),
        (GiftFuel, "принёс топливо", "не смог принести топливо", "Нет доступного топлива для передачи."),
        (GiftFood, "принёс провизию", "не смог принести провизию", "Нет доступных продуктов для передачи."),
        (StealFuel, "украл топливо", "попытался украсть топливо", "На складе нет топлива."),
        (StealGoods, "обокрал склад", "попытался обокрасть склад", "На складе нет подходящих товаров."),
        (StealFood, "забрал провизию", "попытался отобрать провизию", "На складе нет еды."),
        (StealAllFood, "украл всю еду", "попытался украсть всю еду", "На складе нет еды."),
        (DestroyRoads, "уничтожил все дороги", "попытался уничтожить дороги", "В поселении нет дорог."),
        (DestroyBuilding, "превратил здание в руины", "попытался превратить здание в руины", "Нет подходящих зданий для разрушения."),
        (TraderArrival, "призвал торговца", "попытался призвать торговца", "Основной торговец уже назначен или находится в поселении."),
        (NewVillager, "привёл нового жителя", "не смог привести жителя", "Нет доступных переселенцев."),
        (ExpelVillager, "изгнал жителя", "попытался изгнать жителя", "Нельзя изгнать последнего жителя."),
        (BloodFlower, "вырастил багряный цветок", "попытался вырастить багряный цветок", "Нет подходящего места для размещения."),
        (UpQueen, "разозлил Королеву", "попытался разозлить Королеву", "Нельзя заполнить шкалу нетерпения донатом."),
        (DownQueen, "успокоил Королеву", "попытался успокоить Королеву", "Нетерпение Королевы уже на нуле."),
        (RandomOre, "выкопал шахту", "не смог найти руду", "Не удалось найти подходящее место для залежей."),
        (SmallCache, "нашел клад", "попытался найти клад", "Нет свободного места для тайника."),
        (Riot, "устроил бунт", "попытался устроить бунт", "Нет жителей, назначенных на рабочие места."),
        (WanderingTrader, "привёл бродячего торговца", "попытался привести бродячего торговца", "Не удалось найти свободное место для торговца."),
        (Contraband, "доставил контрабанду", "попытался доставить контрабанду", "Нет доступных чертежей для дополнительного выбора."),
        (RandomCornerstone, "принёс краеугольный камень", "попытался принести краеугольный камень", "Нет доступных краеугольных камней."),
        (Giants, "превратил жителей в великанов", "не смог превратить жителей в великанов", "Нет живых жителей."),
        (RandomBuff, "благословил поселение", "попытался благословить поселение", "Сейчас нет доступных положительных эффектов."),
        (RandomDebuff, "проклял поселение", "попытался проклясть поселение", "Сейчас нет доступных отрицательных эффектов."),
        (RandomMixed, "провёл древний ритуал", "попытался провести древний ритуал", "Сейчас нет доступных эффектов для ритуала."),
        (Strike, "организовал забастовку!", "попытался организовать забастовку", "Нет подходящих участников или места для митинга.")
    ];

    public static void Run(Action<string, Func<bool>> check)
    {
        var news = Serviceable.NewsService;
        var strikeIcon = new UnityEngine.Sprite();
        check("strike decoration and sender", () => GameNotifications.PublishStrike(StrikeNotice.Start, strikeIcon, "Зритель", 23, 31, "Фонтан") &&
            news.News == "Зритель организовал забастовку!" && news.Icon == strikeIcon && news.Tooltip ==
            "Зритель подговорил 23 из 31 поселенца прекратить работу. Бастующие собираются возле украшения «Фонтан». Забастовка продлится 3 минуты.");
        check("strike hearth", () => GameNotifications.PublishStrike(StrikeNotice.Start, strikeIcon, "Зритель", 23, 31) && news.Tooltip ==
            "Зритель подговорил 23 из 31 поселенца прекратить работу. Не найдя подходящего места для митинга, бастующие собираются у Древнего очага. Забастовка продлится 3 минуты.");
        check("strike markup", () => GameNotifications.PublishStrike(StrikeNotice.Start, strikeIcon, "<tag>", 7, 11, "<tree>") &&
            news.News == "‹tag› организовал забастовку!" && news.Tooltip.StartsWith("‹tag› подговорил 7 из 11 поселенцев") &&
            news.Tooltip.EndsWith("Бастующие собираются возле украшения «‹tree›». Забастовка продлится 3 минуты."));
        check("strike no false start", () => !GameNotifications.PublishStrike(StrikeNotice.Start, strikeIcon, "guest", 0, 1));
        check("anonymous news", () => GameNotifications.Publish(TraderArrival, ActionResult.Applied(), null) &&
            news.News == "Неизвестный призвал торговца" && string.IsNullOrEmpty(news.Tooltip));
        check("named news", () => GameNotifications.Publish(NewVillager, ActionResult.Applied("fox — Kit"), "guest") &&
            news.News == "guest привёл нового жителя" && news.Tooltip == "fox — Kit");
        check("no target is not viewer speech", () => GameNotifications.Publish(ExpelVillager, ActionResult.NoTarget, "guest") &&
            news.News == "guest попытался изгнать жителя" && news.Tooltip == "Нельзя изгнать последнего жителя.");
        check("blank viewer fallback", () => GameNotifications.Publish(TraderArrival, ActionResult.NoTarget, "  ") &&
            news.News == "Неизвестный попытался призвать торговца" &&
            news.Tooltip == "Основной торговец уже назначен или находится в поселении.");
        check("technical details stay out of news", () => !GameNotifications.Publish(GiftGold, ActionResult.Failed("internal"), "guest") &&
            !GameNotifications.Publish(GiftGold, ActionResult.Unavailable, "guest") &&
            news.Tooltip == "Основной торговец уже назначен или находится в поселении.");
        foreach (var action in new[] { RandomBuff, RandomDebuff, RandomMixed })
        {
            const string tea = "Заварник · 180 с\nПроизводство: +3 — <sprite name=\"[needs] tea\"> Чай";
            check($"{action} preserves native tooltip markup but escapes viewer tags", () =>
                GameNotifications.Publish(action, ActionResult.Applied(tea), "Иван<sprite>") &&
                news.News.StartsWith("Иван‹sprite› ") && news.Tooltip == tea);
        }
        check("mixed news keeps the effect description on a separate line", () =>
            Enum.TryParse<GameAction>("RandomMixed", out var mixed) &&
            GameNotifications.Publish(mixed, ActionResult.Applied("Эффект · 180 с\nПольза и цена"), "guest") &&
            news.News == "guest провёл древний ритуал" && news.Tooltip == "Эффект · 180 с\nПольза и цена" &&
            GameNotifications.Publish(mixed, ActionResult.Partial("internal", "Эффект"), "guest") &&
            news.Tooltip == "Эффект. Не удалось подтвердить действие эффекта целиком." &&
            GameNotifications.Publish(mixed, ActionResult.NoTarget, "guest") &&
            news.Tooltip == "Сейчас нет доступных эффектов для ритуала.");
        check("all actions have distinct success and no-target templates", () =>
        {
            foreach (var action in Enum.GetValues<GameAction>())
            {
                var item = DonationCatalog.Get(action);
                if (item.Execute == null || string.IsNullOrWhiteSpace(item.Reason) || string.IsNullOrWhiteSpace(item.NoTarget) ||
                    string.IsNullOrWhiteSpace(item.Success) || item.NoTarget == item.Success) return false;
            }
            return true;
        });
        Serviceable.Settings = new();
        check("one wording fixture per action", () => Expected.Length == Enum.GetValues<GameAction>().Length &&
            Array.TrueForAll(Enum.GetValues<GameAction>(), key => Array.Exists(Expected, row => row.Key == key)));
        foreach (var item in Expected)
        {
            var goods = item.Key is GiftGold or GiftGoods or GiftGoodGoods or GiftFood or GiftFuel or StealFuel or StealGoods or StealFood or StealAllFood;
            var sample = goods ? ActionResult.Transferred(new Good("item", 3)) : ActionResult.Applied("detail");
            if (item.Key == Strike) sample = ActionResult.StrikeResult(new(StrikeNotice.Start, 1, 2, "Фонтан"), strikeIcon);
            var detail = item.Key == Strike
                ? "guest подговорил 1 из 2 поселенцев прекратить работу. Бастующие собираются возле украшения «Фонтан». Забастовка продлится 3 минуты."
                : goods ? "3 <sprite> item" : "detail";
            check(item.Key + " success content and details", () =>
                GameNotifications.Publish(item.Key, sample, "guest") &&
                news.News == "guest " + item.Success && news.Tooltip == detail);
            check(item.Key + " attempt and reason", () => GameNotifications.Publish(item.Key, ActionResult.NoTarget, "") &&
                news.News == "Неизвестный " + item.Attempt && news.Tooltip == item.Reason);
        }
        Serviceable.NewsService = null;
        check("absent news service", () => !GameNotifications.Publish(TraderArrival, ActionResult.Applied(), "guest"));
        Serviceable.NewsService = news;
    }
}
