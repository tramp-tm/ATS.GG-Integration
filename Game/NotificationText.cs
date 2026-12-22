using System;
using AtS.GGintegration.Interaction;

namespace AtS.GGintegration.Game;

// Russian templates. Item labels and names come from the game, not this catalog.
internal static class NotificationText
{
    public static string Initiator(string user) => $"Инициатор: {user}";

    public static string Success(GameAction action) => action switch
    {
        GameAction.GiftGold => "Получен янтарь",
        GameAction.GiftFood => "Получена еда",
        GameAction.GiftGoods => "Получены ресурсы",
        GameAction.GiftGoodGoods => "Получены товары",
        GameAction.StealFood => "Украдена еда",
        GameAction.StealAllFood => "Украдены запасы еды",
        GameAction.DestroyRoads => "Дороги разрушены",
        GameAction.DestroyBuilding => "Здание разрушено",
        GameAction.TraderArrival => "Торговец вызван",
        GameAction.NewVillager => "Прибыл новый житель",
        GameAction.ExpelVillager => "Житель изгнан",
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    public static (string Title, string Reason) NoTarget(GameAction action) => action switch
    {
        GameAction.GiftGold => ("Подарок не получен", "Не удалось передать янтарь."),
        GameAction.GiftFood => ("Подарок не получен", "Нет подходящей еды для подарка."),
        GameAction.GiftGoods => ("Подарок не получен", "Нет подходящих базовых ресурсов."),
        GameAction.GiftGoodGoods => ("Подарок не получен", "Нет подходящих продвинутых товаров."),
        GameAction.StealFood or GameAction.StealAllFood => ("Кража не удалась", "На складе нет доступной еды."),
        GameAction.DestroyRoads => ("Дороги не разрушены", "Нет дорог для разрушения."),
        GameAction.DestroyBuilding => ("Здание не разрушено", "Нет подходящего здания для разрушения."),
        GameAction.TraderArrival => ("Вызов торговца не выполнен", "Торговец уже в поселении."),
        GameAction.NewVillager => ("Новый житель не прибыл", "Не удалось выбрать нового жителя."),
        GameAction.ExpelVillager => ("Изгнание не выполнено", "Для изгнания нужно хотя бы два жителя."),
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };
}
