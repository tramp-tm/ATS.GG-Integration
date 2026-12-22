using System;
using AtS.GGintegration.Game;
using AtS.GGintegration.Interaction;
using static AtS.GGintegration.Interaction.GameAction;
using static AtS.GGintegration.Game.ActionStatus;
using Eremite;
using Eremite.Buildings;
using Eremite.Model;
using Eremite.Services;

int failures = 0, total = 0;
void Check(string name, Func<bool> test)
{
    total++;
    try
    {
        if (!test()) throw new Exception("unexpected result or side effect");
        Console.WriteLine("PASS " + name);
    }
    catch (Exception ex)
    {
        failures++;
        Console.WriteLine($"FAIL {name}: {ex.Message}");
    }
}

var old = GameService.StorageService;
old.Stock["fish"] = 1;
Serviceable.Settings.Goods = [new() { Name = "fish" }];
var bridge = new GameBridge();
Check("first settlement", () => bridge.Execute(GiftFood).Status == Applied && old.Stock["fish"] == 11);
var stock = GameService.StorageService = new();
stock.Stock["pie"] = 1;
var pie = new GoodModel { Name = "pie" };
Serviceable.Settings = new() { Goods = [pie] };
Check("current storage even when bridge reused", () => bridge.Execute(GiftFood).Status == Applied && stock.Stock["pie"] == 11 && old.Stock["fish"] == 11);
pie.Destroyed = true;
Check("destroyed food", () => bridge.Execute(GiftFood).Status == NoTarget && stock.Stock["pie"] == 11);
Check("empty goods", () => bridge.Execute(GiftGoods).Status == NoTarget);
Check("empty theft", () => bridge.Execute(StealFood).Status == NoTarget && bridge.Execute(StealAllFood).Status == NoTarget);
Serviceable.Settings.tradeCurrency = new() { Destroyed = true, Name = "amber" };
Check("dead currency", () => bridge.Execute(GiftGold).Status == NoTarget && !stock.Stock.ContainsKey("amber"));
Serviceable.Settings.tradeCurrency = new() { Name = "amber" };
Check("one amber without publishing news", () => bridge.Execute(GiftGold).Status == Applied &&
    stock.Stock["amber"] == 1 && Serviceable.NewsService.News == null);
const string wood = "[Mat Raw] Wood", planks = "[Mat Processed] Planks";
GoodModel Material(string name) => new() { Name = name, eatable = false };
Serviceable.Settings.Goods = [Material(wood)];
Check("basic gift from empty stock", () => bridge.Execute(GiftGoods).Status == Applied && stock.GetAmount(wood) == 10);
Check("basic material never substitutes for advanced goods", () => bridge.Execute(GiftGoodGoods).Status == NoTarget);
Serviceable.Settings.Goods = [Material(planks)];
Check("advanced gift from empty stock", () => bridge.Execute(GiftGoodGoods).Status == Applied && stock.GetAmount(planks) == 10);
Check("advanced material never substitutes for basic goods", () => bridge.Execute(GiftGoods).Status == NoTarget);
var inactive = Material("[Mat Raw] Clay");
inactive.isActive = false;
Serviceable.Settings.Goods = [inactive, Material("[Water] Storm Water"), Material("[Valuable] Amber"),
    Material("_Meta Machinery"), Material("[Needs] Scrolls - tutorial"), Material("[Mat Raw] Unknown")];
Check("no special, unknown, inactive or tutorial goods", () => bridge.Execute(GiftGoods).Status == NoTarget &&
    bridge.Execute(GiftGoodGoods).Status == NoTarget && bridge.Execute(GiftFood).Status == NoTarget);
Serviceable.Settings.Goods = [new() { Name = "[Food Raw] Fish" }];
Check("gift edible food without stock", () => bridge.Execute(GiftFood).Status == Applied && stock.GetAmount("[Food Raw] Fish") == 10);
Serviceable.Settings.Goods = [null, new() { displayName = null }, new() { Name = "pie" }];
Check("replacement food", () => bridge.Execute(StealFood).Status == Applied && stock.Stock["pie"] == 0);
Serviceable.Settings.Goods = [new() { Name = "pie" }, new() { Name = "fish" }];
stock.Stock["pie"] = 2;
stock.Stock["fish"] = 4;
Check("one theft takes one entire kind", () => bridge.Execute(StealFood).Status == Applied &&
    stock.Stock["pie"] == 0 && stock.Stock["fish"] == 4);
stock.Stock["pie"] = 2;
var theft = bridge.Execute(StealAllFood);
Check("steal only food", () => theft.Status == Applied && stock.Stock["pie"] == 0 &&
    stock.Stock["fish"] == 0 && stock.GetAmount(wood) == 10);
var news = Serviceable.NewsService;
Check("one item per line and short news", () => GameNotifications.Publish(StealAllFood, theft, "guest") &&
    news.News == "Украдены запасы еды · guest" &&
    news.Tooltip == "Украдены запасы еды\n2 <sprite> pie\n4 <sprite> fish\nИнициатор: guest");
Check("viewer markup cannot create lines or tags", () => GameNotifications.Publish(StealAllFood, theft, "A\n<sprite>") &&
    news.News == "Украдены запасы еды · A ‹sprite›" && news.Tooltip.EndsWith("Инициатор: A ‹sprite›"));
Check("gift details retain amount and game icon", () => GameNotifications.Publish(GiftGold, bridge.Execute(GiftGold), "guest") &&
    news.Tooltip == "Получен янтарь\n1 <sprite> amber\nИнициатор: guest");
GameService.StorageService = null;
Check("absent storage", () => bridge.Execute(GiftGold).Status == Unavailable);
GameService.StorageService = stock;
Serviceable.Settings.Destroyed = true;
Check("dead settings", () => bridge.Execute(GiftGold).Status == Unavailable);
Serviceable.Settings = null;
Check("missing settings", () => bridge.Execute(GiftFood).Status == Unavailable);
var villagers = GameMB.VillagersService;
GameMB.RacesService.Races = [];
Check("empty races", () => bridge.Execute(NewVillager).Status == NoTarget && villagers.Spawns == 0);
GameMB.RacesService.Races = [new() { Destroyed = true }];
Check("dead race", () => bridge.Execute(NewVillager).Status == NoTarget && villagers.Spawns == 0);
GameMB.RacesService.Races = [new()];
villagers.Spawned.Destroyed = true;
Check("dead villager", () => bridge.Execute(NewVillager).Status == Failed);
villagers.Spawned = new();
villagers.Spawned.raceModel.Destroyed = true;
Check("dead dependent race", () => bridge.Execute(NewVillager).Status == Failed);
villagers.Spawned = new();
Check("spawn", () => bridge.Execute(NewVillager).Subject == "fox Kit");
Check("empty settlement", () => bridge.Execute(ExpelVillager).Status == NoTarget);
var first = villagers.Villagers[1] = new();
Check("never exile last villager", () => bridge.Execute(ExpelVillager).Status == NoTarget);
villagers.Villagers[2] = new();
var effects = GameMB.EffectsService;
first.Kill = () =>
{
    if (effects.Block == null) throw new Exception("missing block");
    GameMB.EffectsService = new();
    throw new InvalidOperationException();
};
Check("release original effect block on failure", () =>
{
    try { bridge.Execute(ExpelVillager); }
    catch (InvalidOperationException) { return effects.Block == null; }
    return false;
});
first.Kill = null;
Check("exile", () => bridge.Execute(ExpelVillager).Status == Applied && GameMB.EffectsService.Block == null);
Check("second exile protects survivor before registry cleanup", () => !first.state.isAlive &&
    bridge.Execute(ExpelVillager).Status == NoTarget && villagers.Villagers[2].state.isAlive);
var trade = GameMB.TradeService;
trade.Visiting = true;
Check("do not force departure of visiting trader", () => bridge.Execute(TraderArrival).Status == NoTarget && trade.Arrivals == 0);
trade.Visiting = false;
Check("schedule one trader", () => bridge.Execute(TraderArrival).Status == Applied && trade.Arrivals == 1);
GameMB.TradeService = null;
Check("absent trade service", () => bridge.Execute(TraderArrival).Status == Unavailable);
Check("anonymous news", () => GameNotifications.Publish(TraderArrival, ActionResult.Applied(), null) &&
    news.News == "Торговец вызван" && news.Tooltip == news.News);
Check("named news", () => GameNotifications.Publish(NewVillager, ActionResult.Applied("fox Kit"), "guest") &&
    news.Tooltip == "Прибыл новый житель\nfox Kit\nИнициатор: guest");
Check("no target is not viewer speech", () => GameNotifications.Publish(ExpelVillager, ActionResult.NoTarget, "guest") &&
    news.News == "Изгнание не выполнено" && news.Tooltip == "Для изгнания нужно хотя бы два жителя.\nИнициатор: guest");
Check("blank viewer omitted", () => GameNotifications.Publish(TraderArrival, ActionResult.NoTarget, "  ") &&
    news.Tooltip == "Торговец уже в поселении.");
Check("technical details stay out of news", () => !GameNotifications.Publish(GiftGold, ActionResult.Failed("internal"), "guest") &&
    !GameNotifications.Publish(GiftGold, ActionResult.Unavailable, "guest") && news.Tooltip == "Торговец уже в поселении.");
Check("all actions have distinct success and no-target templates", () =>
{
    foreach (var action in Enum.GetValues<GameAction>())
    {
        var (title, reason) = NotificationText.NoTarget(action);
        if (string.IsNullOrWhiteSpace(reason) || string.IsNullOrWhiteSpace(title) || title == NotificationText.Success(action)) return false;
    }
    return true;
});
Serviceable.NewsService = null;
Check("absent news service", () => !GameNotifications.Publish(TraderArrival, ActionResult.Applied(), "guest"));

var roads = GameMB.BuildingsService.Roads;
Check("empty roads", () => bridge.Execute(DestroyRoads).Status == NoTarget);
var stuck = roads[1] = new();
var next = roads[2] = new() { OnRemove = () => roads.Remove(2) };
Check("bounded removal without false success", () => bridge.Execute(DestroyRoads).Status == Failed && stuck.Destroyed && next.Destroyed);
roads.Clear();
roads[3] = new() { OnRemove = () => roads.Remove(3) };
Check("road removed", () => bridge.Execute(DestroyRoads).Status == Applied && roads.Count == 0);
roads[4] = new() { Destroyed = true };
Check("dead road", () => bridge.Execute(DestroyRoads).Status == NoTarget);

var buildings = GameMB.BuildingsService.Buildings;
Check("empty buildings", () => bridge.Execute(DestroyBuilding).Status == NoTarget);
var hut = buildings[1] = new();
var ruin = hut.BuildingModel.ruin;
Check("snapshot before removal", () => bridge.Execute(DestroyBuilding).Subject == "hut" &&
    hut.Destroyed && BuildingCreator.Last == (ruin, 7, 2, true));
buildings.Clear();
var invalid = buildings[1] = new();
invalid.BuildingModel.ruin.Destroyed = true;
Check("dead ruin", () => bridge.Execute(DestroyBuilding).Status == NoTarget && !invalid.Destroyed);
var valid = buildings[6] = new();
Check("filter invalid ruins before choosing a target", () => bridge.Execute(DestroyBuilding).Status == Applied && valid.Destroyed);
buildings.Remove(6);
buildings[2] = null;
buildings[3] = new() { Destroyed = true };
buildings[4] = new() { BuildingState = null };
buildings[5] = new();
buildings[5].BuildingModel.Destroyed = true;
Check("invalid building dependencies", () => bridge.Execute(DestroyBuilding).Status == NoTarget && !buildings[5].Destroyed);
buildings.Clear();
var other = buildings[2] = new();
buildings[1] = new();
Check("only one building per command", () => bridge.Execute(DestroyBuilding).Status == Applied && other.Destroyed && !buildings[1].Destroyed);
buildings.Clear();
buildings[1] = new();
BuildingCreator.Result = null;
Check("partial failure when recreation fails", () => bridge.Execute(DestroyBuilding).Status == Failed && buildings[1].Destroyed);
Console.WriteLine($"{total - failures}/{total} passed");
return failures;
