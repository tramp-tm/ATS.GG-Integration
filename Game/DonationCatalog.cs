using System;
using System.Collections.Generic;
using System.Linq;
using AtS.GGintegration.Interaction;

namespace AtS.GGintegration.Game;

internal sealed class TemporaryCommands(Func<ActionResult> giants, Func<EffectCategory, ActionResult> random,
    Func<ActionResult> strike)
{
    public ActionResult StartGiants() => giants();
    public ActionResult StartStrike() => strike();
    public ActionResult StartRandom(EffectCategory category) => random(category);
}

internal sealed class DonationAction(GameAction key, string description, Func<TemporaryCommands, ActionResult> execute,
    string success, string noTarget, string reason)
{
    public DonationAction(GameAction key, string description, Func<ActionResult> execute,
        string success, string noTarget, string reason)
        : this(key, description, _ => execute(), success, noTarget, reason) { }

    public GameAction Key { get; } = key;
    public string Description { get; } = $"{description}. Triggering donation amount. 0 = disabled.";
    public Func<TemporaryCommands, ActionResult> Execute { get; } = execute;
    public string Success { get; } = success;
    public string NoTarget { get; } = noTarget;
    public string Reason { get; } = reason;
}

internal static class DonationCatalog
{
    private const int _amber = 1;
    private const int _goods = 10;
    private const int _stealPercent = 10;
    private const int _impatience = 1;
    public const string RoadsDetail = "Разрушено дорог: {0}";
    public const string NoTraders = "Нет доступных торговцев.";

    public static (string Title, string Detail) PartialNews(GameAction action, string detail) => action switch
    {
        GameAction.DestroyBuilding => ("разрушил здание", (detail.Length == 0 ? "" : detail + ". ") + "Создание руин не подтверждено."),
        GameAction.DestroyRoads => ("разрушил часть дорог", detail),
        GameAction.StealAllFood => ("украл еду", detail + "\nКража всей еды не подтверждена."),
        GameAction.Riot => ("устроил бунт", detail + ". Бунт прерван."),
        GameAction.RandomCornerstone => ("предложил краеугольный камень",
            detail + ". Предложение добавлено, но обновление списка не подтверждено."),
        GameAction.Giants => ("попытался превратить жителей в великанов", "Не удалось подтвердить действие эффекта целиком."),
        GameAction.RandomOre => (Get(action).Success, detail + ". Размещение остальных залежей не подтверждено."),
        GameAction.RandomBuff or GameAction.RandomDebuff or GameAction.RandomMixed =>
            (Get(action).NoTarget, detail + ". Не удалось подтвердить действие эффекта целиком."),
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    // First match wins. Only bind handlers here; game services are resolved at execution.
    public static IReadOnlyList<DonationAction> All { get; } = Array.AsReadOnly<DonationAction>(
    [
        new(GameAction.GiftGold, $"Get {_amber} amber",
            () => StorageActions.GiftGold(_amber),
            "передал янтарь", "не смог передать янтарь", "Янтарь недоступен."),
        new(GameAction.GiftGoods, $"Get {_goods} units of a random recipe ingredient sold by traders. More expensive ingredients are less likely",
            () => StorageActions.GiftRandom(GameAction.GiftGoods, _goods),
            "принёс ресурсы", "не смог принести ресурсы", "Нет доступных ресурсов для передачи."),
        new(GameAction.GiftGoodGoods, $"Get {_goods} units of a random recipe product sold by traders. More expensive products are less likely",
            () => StorageActions.GiftRandom(GameAction.GiftGoodGoods, _goods),
            "передал товары", "не смог передать товары", "Нет доступных товаров для передачи."),
        new(GameAction.GiftFuel, $"Get {_goods} units of one random fuel. All fuel types are equally likely",
            () => StorageActions.GiftRandom(GameAction.GiftFuel, _goods),
            "принёс топливо", "не смог принести топливо", "Нет доступного топлива для передачи."),
        new(GameAction.StealFuel, $"Remove {_stealPercent}% of one random stocked fuel, rounded down to at least 1 unit",
            () => StorageActions.StealRandom(GameAction.StealFuel, _stealPercent),
            "украл топливо", "попытался украсть топливо", "На складе нет топлива."),
        new(GameAction.StealGoods, $"Remove {_stealPercent}% of one random stocked recipe ingredient or product sold by traders, rounded down to at least 1 unit",
            () => StorageActions.StealRandom(GameAction.StealGoods, _stealPercent),
            "обокрал склад", "попытался обокрасть склад", "На складе нет подходящих товаров."),
        new(GameAction.StealFood, $"Remove {_stealPercent}% of one random stocked food type, rounded down to at least 1 unit",
            () => StorageActions.StealRandom(GameAction.StealFood, _stealPercent),
            "забрал провизию", "попытался отобрать провизию", "На складе нет еды."),
        new(GameAction.StealAllFood, "Remove all raw and prepared food from storage",
            StorageActions.StealAllFood,
            "украл всю еду", "попытался украсть всю еду", "На складе нет еды."),
        new(GameAction.GiftFood, $"Get {_goods} units of one random raw or prepared food",
            () => StorageActions.GiftRandom(GameAction.GiftFood, _goods),
            "принёс провизию", "не смог принести провизию", "Нет доступных продуктов для передачи."),
        new(GameAction.DestroyRoads, "Destroy all roads", BuildingActions.DestroyRoads,
            "уничтожил все дороги", "попытался уничтожить дороги", "В поселении нет дорог."),
        new(GameAction.DestroyBuilding, "Turn one random eligible completed building into a ruin", BuildingActions.RuinBuilding,
            "превратил здание в руины", "попытался превратить здание в руины", "Нет подходящих зданий для разрушения."),
        new(GameAction.TraderArrival, "Call a random trader unless a main trader is already assigned or visiting", TradeActions.CallTrader,
            "призвал торговца", "попытался призвать торговца", "Основной торговец уже назначен или находится в поселении."),
        new(GameAction.NewVillager, "Add one newcomer", VillagerActions.Spawn,
            "привёл нового жителя", "не смог привести жителя", "Нет доступных переселенцев."),
        new(GameAction.ExpelVillager, "Expel one random settler, never the last", VillagerActions.Exile,
            "изгнал жителя", "попытался изгнать жителя", "Нельзя изгнать последнего жителя."),
        new(GameAction.BloodFlower, "Spawn one Blood Flower clone near the main hearth if space is available. It can spread and destroy buildings later",
            SpawnActions.BloodFlower, "вырастил багряный цветок", "попытался вырастить багряный цветок", "Нет подходящего места для размещения."),
        new(GameAction.UpQueen, $"Raise Queen’s Impatience by {_impatience} only if the bar will stay below the defeat threshold",
            () => QueenActions.Change(_impatience), "разозлил Королеву", "попытался разозлить Королеву", "Нельзя заполнить шкалу нетерпения донатом."),
        new(GameAction.DownQueen, $"Lower Queen’s Impatience by {_impatience}, down to zero",
            () => QueenActions.Change(-_impatience), "успокоил Королеву", "попытался успокоить Королеву", "Нетерпение Королевы уже на нуле."),
        new(GameAction.RandomOre, "Try to add 1–2 revealed ore tiles in a 3×3 area outside the range of all lit hearths. Each tile rolls coal, copper or salt with 25–50% of normal reserves",
            OreActions.Dig, "выкопал шахту", "не смог найти руду", "Не удалось найти подходящее место для залежей."),
        new(GameAction.SmallCache, "Spawn one small abandoned cache near the main hearth if space is available",
            SpawnActions.SmallCache, "нашел клад", "попытался найти клад", "Нет свободного места для тайника."),
        new(GameAction.Riot, "Unassign all villagers from their workplaces, including firekeepers, until reassigned",
            VillagerActions.Riot, "устроил бунт", "попытался устроить бунт", "Нет жителей, назначенных на рабочие места."),
        new(GameAction.WanderingTrader, "Bring a random glade trader to a random free spot on revealed land for half the normal visit duration, without using the trading post",
            SpawnActions.WanderingTrader, "привёл бродячего торговца", "попытался привести бродячего торговца", "Не удалось найти свободное место для торговца."),
        new(GameAction.Contraband, "Choose one available building blueprint using the native wildcard picker",
            BlueprintActions.Contraband, "доставил контрабанду", "попытался доставить контрабанду", "Нет доступных чертежей для дополнительного выбора."),
        new(GameAction.RandomCornerstone, "Offer one random cornerstone to accept without reroll, expansion or decline",
            CornerstoneActions.Offer, "принёс краеугольный камень", "попытался принести краеугольный камень", "Нет доступных краеугольных камней."),
        new(GameAction.Giants, $"All villagers including newcomers: double size, +{GiantsV1.MovementPercent}% movement, +{GiantsV1.CapacityPercent}% carrying capacity (round up), -{GiantsV1.ProductionPenaltyPercent}% production speed for {GiantsV1.Seconds} game seconds. Each repeat adds {GiantsV1.Seconds} seconds without stacking modifiers",
            effects => effects.StartGiants(), "превратил жителей в великанов", "не смог превратить жителей в великанов", "Нет живых жителей."),
        new(GameAction.RandomBuff, "Apply one random available temporary buff", effects => effects.StartRandom(EffectCategory.Buff),
            "благословил поселение", "попытался благословить поселение", "Сейчас нет доступных положительных эффектов."),
        new(GameAction.RandomDebuff, "Apply one random available temporary debuff", effects => effects.StartRandom(EffectCategory.Debuff),
            "проклял поселение", "попытался проклясть поселение", "Сейчас нет доступных отрицательных эффектов."),
        new(GameAction.RandomMixed, "Древний ритуал: один случайный временный эффект с преимуществом и штрафом",
            effects => effects.StartRandom(EffectCategory.Mixed), "провёл древний ритуал",
            "попытался провести древний ритуал", "Сейчас нет доступных эффектов для ритуала."),
        new(GameAction.Strike, "Забастовка: 50–100% доступных поселенцев прекращают работу на 3 игровые минуты. При повторе присоединяются остальные, время обновляется до 3 минут",
            effects => effects.StartStrike(), "организовал забастовку!", "попытался организовать забастовку",
            "Нет подходящих участников или места для митинга.")
    ]);

    private static readonly Dictionary<GameAction, DonationAction> ByKey = All.ToDictionary(item => item.Key);

    public static DonationAction Get(GameAction key) => ByKey[key];
}
