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
int lastGroup = 0;
void Complete(string id)
{
    if (total == lastGroup) throw new InvalidOperationException("Empty scenario: " + id);
    lastGroup = total;
    Console.WriteLine("GROUP " + id);
}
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

TemporaryEffectTests.Run(Check);
Complete("Temporary");
DonationRoutingTests.Run(Check);
Complete("Routing");

var old = GameService.StorageService;
old.Stock["fish"] = 1;
Serviceable.Settings.Goods = [new() { Name = "fish" }];
var bridge = new GameBridge(new TemporaryCommands(() => throw new InvalidOperationException(), _ => throw new InvalidOperationException(),
    () => throw new InvalidOperationException()));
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
GoodModel Material(string name) => new() { Name = name, eatable = false };
var settings = Serviceable.Settings;
var grain = Material("grain");
var flour = Material("flour");
var pipe = Material("pipe");
var wood = Material("[Mat Raw] Wood");
wood.canBeBurned = true;
var unsold = Material("[Mat Raw] Stone");
flour.tradingSellValue = 3;
settings.traders = [new() {
    guaranteedOfferedGoods = [new() { good = grain }, new() { good = wood }],
    offeredGoods = [new() { good = grain }, new() { good = flour, weight = 9 }, new() { good = pipe },
        new() { good = unsold, weight = 0 }]
}];
settings.workshops = [new() { recipes = [new() {
    producedGood = new() { good = flour },
    requiredGoods = [new() { goods = [new() { good = wood }, new() { good = grain }, new() { good = unsold }] }]
}] }];
settings.blightPosts = [new() { recipes = [new() {
    producedGood = new() { good = pipe }, requiredGoods = [new() { goods = [new() { good = flour }] }]
}] }];
settings.Goods = [wood, unsold, grain];
Check("only a sold nonfuel ingredient", () => bridge.Execute(GiftGoods).Status == Applied && stock.GetAmount("grain") == 10);
Check("ingredient alone is not a product", () => bridge.Execute(GiftGoodGoods).Status == NoTarget);
settings.Goods = [pipe];
Check("blight post product", () => bridge.Execute(GiftGoodGoods).Status == Applied && stock.GetAmount("pipe") == 10);
Check("output alone is not an ingredient", () => bridge.Execute(GiftGoods).Status == NoTarget);
settings.Goods = [grain, flour, pipe];
UnityEngine.Random.value = 0.749f;
Check("cheaper ingredient takes three quarters", () => bridge.Execute(GiftGoods).Status == Applied && stock.GetAmount("grain") == 20);
UnityEngine.Random.value = 0.75f;
Check("price weight ignores duplicate offers", () => bridge.Execute(GiftGoods).Status == Applied && stock.GetAmount("flour") == 10);
UnityEngine.Random.value = 0.249f;
Check("same good in both pools", () => bridge.Execute(GiftGoodGoods).Status == Applied && stock.GetAmount("flour") == 20);
UnityEngine.Random.value = 0.25f;
Check("expensive product takes only one quarter", () => bridge.Execute(GiftGoodGoods).Status == Applied && stock.GetAmount("pipe") == 20);
UnityEngine.Random.value = 1;
Check("inclusive random endpoint", () => bridge.Execute(GiftGoodGoods).Status == Applied && stock.GetAmount("pipe") == 30);
ActionResult Raid() => bridge.Execute(StealGoods);
settings.Goods = [wood, unsold, grain, flour, pipe];
stock.Stock[wood.Name] = stock.Stock[unsold.Name] = 100;
stock.Stock["grain"] = 29;
Check("steal a tenth rounded down from just one eligible kind", () =>
    Raid().Goods is [{ Name: "grain", Amount: 2 }] && stock.GetAmount("grain") == 27 &&
    stock.GetAmount("flour") == 20 && stock.GetAmount("pipe") == 30 &&
    stock.GetAmount(wood.Name) == 100 && stock.GetAmount(unsold.Name) == 100);
stock.Stock["grain"] = stock.Stock["flour"] = 0;
stock.Stock["pipe"] = 1;
Check("steal last product", () => Raid().Goods is [{ Name: "pipe", Amount: 1 }] && stock.GetAmount("pipe") == 0);
Check("no theft from empty stacks or excluded goods", () => Raid().Status == NoTarget);
stock.Stock["flour"] = 7;
Check("overlapping good stolen once with minimum one", () => Raid().Goods is [{ Name: "flour", Amount: 1 }] && stock.GetAmount("flour") == 6);
stock.Stock["grain"] = 20;
settings.Goods = [grain, flour, pipe];
flour.isActive = false;
grain.tradingSellValue = 0;
pipe.tradingSellValue = float.NaN;
Check("inactive and invalid weights", () => bridge.Execute(GiftGoods).Status == NoTarget && bridge.Execute(GiftGoodGoods).Status == NoTarget);
Check("theft ignores sale price", () => Raid().Goods is [{ Name: "grain", Amount: 2 }]);
stock.Stock["grain"] = 20;
settings.tradeCurrency.isActive = false;
Check("inactive currency", () => bridge.Execute(GiftGold).Status == NoTarget);
settings.tradeCurrency.isActive = true;
var inactive = Material("[Mat Raw] Clay");
inactive.isActive = false;
Serviceable.Settings.Goods = [inactive, Material("[Water] Storm Water"), Material("[Valuable] Amber"),
    Material("_Meta Machinery"), Material("[Needs] Scrolls - tutorial"), Material("[Mat Raw] Unknown")];
Check("no special, unknown, inactive or tutorial goods", () => bridge.Execute(GiftGoods).Status == NoTarget &&
    bridge.Execute(GiftGoodGoods).Status == NoTarget && bridge.Execute(GiftFood).Status == NoTarget);
Serviceable.Settings.Goods = [new() { Name = "[Food Raw] Fish" }];
Check("gift edible food without stock", () => bridge.Execute(GiftFood).Status == Applied && stock.GetAmount("[Food Raw] Fish") == 10);
Serviceable.Settings.Goods = [null, new() { displayName = null }, new() { Name = "pie" }];
Check("replacement food", () => bridge.Execute(StealFood).Goods is [{ Amount: 1 }] && stock.Stock["pie"] == 10);
Serviceable.Settings.Goods = [new() { Name = "pie" }, new() { Name = "fish" }];
stock.Stock["pie"] = 39;
stock.Stock["fish"] = 4;
Check("one theft takes a tenth of one food kind", () => bridge.Execute(StealFood).Goods is [{ Amount: 3 }] &&
    stock.Stock["pie"] == 36 && stock.Stock["fish"] == 4);
stock.Stock["pie"] = 2;
var theft = bridge.Execute(StealAllFood);
Check("steal only food", () => theft.Status == Applied && stock.Stock["pie"] == 0 &&
    stock.Stock["fish"] == 0 && stock.GetAmount("grain") == 20);
foreach (var fault in new[] { "before", "second", "after", "owner", "settlement" })
{
    Check("food interruption: " + fault, () =>
    {
        var storage = GameService.StorageService = new();
        var owner = GameMB.StateService;
        storage.Stock["pie"] = 2;
        storage.Stock["fish"] = 4;
        int calls = 0;
        storage.BeforeRemove = good =>
        {
            calls++;
            if (fault == "before" || fault == "second" && good.Name == "fish") throw new Exception("storage fault");
        };
        storage.AfterRemove = _ =>
        {
            if (fault == "after") throw new Exception("storage fault");
            if (fault == "owner") GameService.StorageService = new();
            if (fault == "settlement") GameMB.StateService = new();
        };
        try
        {
            var result = bridge.Execute(StealAllFood);
            if (fault == "before") return result.Status == Failed && storage.GetAmount("pie") == 2 && calls == 1;
            return result.Status == Partial && result.Goods is [{ Name: "pie", Amount: 2 }] &&
                storage.GetAmount("fish") == 4 && storage.GetAmount("pie") == 0 && calls == (fault == "second" ? 2 : 1) &&
                GameNotifications.Publish(StealAllFood, result, "guest") && Serviceable.NewsService.News == "guest украл еду" &&
                Serviceable.NewsService.Tooltip == "2 <sprite> pie\nКража всей еды не подтверждена.";
        }
        finally { GameService.StorageService = stock; GameMB.StateService = owner; }
    });
}
var coal = Material("coal");
coal.canBeBurned = true;
coal.tradingSellValue = 3;
var disabled = Material("inactive fuel");
disabled.canBeBurned = true;
disabled.isActive = false;
settings.Goods = [disabled, grain, wood, coal];
settings.traders = [];
settings.workshops = [];
stock.Stock[wood.Name] = 0;
stock.Stock[disabled.Name] = 50;
Check("no stocked active fuel", () => bridge.Execute(StealFuel).Status == NoTarget);
UnityEngine.Random.value = 1;
Check("fuel uses uniform list picker, not price roll", () => bridge.Execute(GiftFuel).Goods is [{ Amount: 10 }] && stock.GetAmount(wood.Name) == 10);
coal.tradingSellValue = 0;
settings.Goods = [coal, wood];
Check("unpriced fuel remains eligible", () => bridge.Execute(GiftFuel).Goods is [{ Name: "coal", Amount: 10 }]);
settings.Goods = [disabled, grain, wood, coal];
stock.Stock[wood.Name] = 0;
stock.Stock["coal"] = 29;
Check("only stocked fuel", () => bridge.Execute(StealFuel).Goods is [{ Name: "coal", Amount: 2 }] && stock.GetAmount("coal") == 27);
stock.Stock["coal"] = 1;
Check("minimum one fuel", () => bridge.Execute(StealFuel).Goods is [{ Amount: 1 }] && stock.GetAmount("coal") == 0);
settings.Goods = [disabled, grain];
Check("no fuel fallback", () => bridge.Execute(GiftFuel).Status == NoTarget && stock.GetAmount(disabled.Name) == 50);
var news = Serviceable.NewsService;
Check("one item per line and short news", () => GameNotifications.Publish(StealAllFood, theft, "guest") &&
    news.News == "guest украл всю еду" && news.Tooltip == "2 <sprite> pie\n4 <sprite> fish");
Check("viewer markup cannot create lines or tags", () => GameNotifications.Publish(StealAllFood, theft, "A\n<sprite>") &&
    news.News == "A ‹sprite› украл всю еду" && news.Tooltip == "2 <sprite> pie\n4 <sprite> fish");
Check("gift details retain amount and game icon", () => GameNotifications.Publish(GiftGold, bridge.Execute(GiftGold), "guest") &&
    news.News == "guest передал янтарь" && news.Tooltip == "1 <sprite> amber");
GameService.StorageService = null;
Check("absent storage", () => bridge.Execute(GiftGold).Status == Unavailable);
GameService.StorageService = stock;
Serviceable.Settings.Destroyed = true;
Check("dead settings", () => bridge.Execute(GiftGold).Status == Unavailable);
Serviceable.Settings = null;
Check("missing settings", () => bridge.Execute(GiftFood).Status == Unavailable);
Complete("Storage");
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
Check("spawn", () => GameNotifications.Publish(NewVillager, bridge.Execute(NewVillager), "guest") &&
    news.Tooltip == "fox — Kit" && news.Icon == villagers.Spawned.raceModel.icon);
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
var raceIcon = first.raceModel.icon;
first.Kill = () => first.raceModel = null;
Check("exile snapshot", () => GameNotifications.Publish(ExpelVillager, bridge.Execute(ExpelVillager), "guest") &&
    news.Tooltip == "fox — Kit" && news.Icon == raceIcon && GameMB.EffectsService.Block == null);
Check("second exile protects survivor before registry cleanup", () => !first.state.isAlive &&
    bridge.Execute(ExpelVillager).Status == NoTarget && villagers.Villagers[2].state.isAlive);
Complete("Villagers");
Check("missing reputation service", () => QueenActions.Change(1).Status == Unavailable);
var queen = GameMB.ReputationService = new() { Penalty = 3.5f };
Check("raise impatience by one", () => bridge.Execute(UpQueen).Status == Applied && queen.Penalty == 4.5f && queen.Calls == 1);
Check("lower impatience by one", () => bridge.Execute(DownQueen).Status == Applied && queen.Penalty == 3.5f && queen.Calls == 2);
queen.Penalty = 0.25f;
Check("notify game only of actual decrease", () => QueenActions.Change(-1).Status == Applied && queen.Penalty == 0 && queen.LastChange == -0.25f);
Check("empty impatience does not dispatch", () => QueenActions.Change(-1).Status == NoTarget && queen.Calls == 3);
queen = GameMB.ReputationService = new() { Penalty = 6, Limit = 7 };
Check("do not fill last point", () => bridge.Execute(UpQueen).Status == NoTarget && queen.Calls == 0);
queen.Penalty = 6.75f;
Check("do not cross loss threshold", () => bridge.Execute(UpQueen).Status == NoTarget && queen.Calls == 0);
queen.Penalty = 5.75f;
Check("series stops short of defeat without partial increase", () => bridge.Execute(UpQueen).Status == Applied &&
    bridge.Execute(UpQueen).Status == NoTarget && queen.Penalty == 6.75f && queen.Calls == 1);
queen = GameMB.ReputationService = new() { Limit = 7 };
queen.Penalty = 7;
Check("allow relief during grace period", () => QueenActions.Change(-1).Status == Applied && queen.Penalty == 6);
queen.Finished = true;
Check("finished settlement stays unchanged", () => QueenActions.Change(-1).Status == Unavailable && queen.Calls == 1);
queen.Finished = false;
queen.IgnoreChange = true;
Check("ignored change is not success or retried", () => QueenActions.Change(-1).Status == Failed && queen.Calls == 2);
Complete("Queen");
var trade = GameMB.TradeService;
trade.Visiting = true;
Check("do not force departure of visiting trader", () => bridge.Execute(TraderArrival).Status == NoTarget && trade.Arrivals == 0);
trade.Visiting = false;
var assignedTrader = trade.AssignedTrader = new();
Check("do not replace assigned trader visit", () => bridge.Execute(TraderArrival).Status == NoTarget &&
trade.Arrivals == 0 && ReferenceEquals(trade.GetNextMainTrader(), assignedTrader));
trade.AssignedTrader = null;
trade.Arrivals = 0;
Check("missing trader settings", () => bridge.Execute(TraderArrival).Status == Unavailable && trade.Arrivals == 0);
Serviceable.Settings = new();
Check("empty trader pool", () => bridge.Execute(TraderArrival).Status == NoTarget && trade.Arrivals == 0);
Serviceable.Settings.traders = [new() { Alive = false }, new() { Unlocked = false }];
Check("no trader is both alive and unlocked", () =>
    GameNotifications.Publish(TraderArrival, bridge.Execute(TraderArrival), "guest") &&
    news.Tooltip == "Нет доступных торговцев." && trade.Arrivals == 0);
Serviceable.Settings.traders = [new() { Alive = false }, new()];
trade.Arrivals = 0;
Check("schedule one trader", () => GameNotifications.Publish(TraderArrival, bridge.Execute(TraderArrival), "guest") &&
    news.Tooltip == "Zorg" && trade.Arrivals == 1);
GameMB.TradeService = null;
Check("absent trade service", () => bridge.Execute(TraderArrival).Status == Unavailable);
Complete("Trade");
NotificationTests.Run(Check);
Complete("News");
var roads = GameMB.BuildingsService.Roads;
Check("empty roads", () => bridge.Execute(DestroyRoads).Status == NoTarget);
var stuck = roads[1] = new();
var next = roads[2] = new() { OnRemove = () => roads.Remove(2) };
Check("bounded removal reports confirmed roads only", () =>
    GameNotifications.Publish(DestroyRoads, bridge.Execute(DestroyRoads), "Иван") &&
    news.News == "Иван разрушил часть дорог" && news.Tooltip == "Разрушено дорог: 1" && stuck.Destroyed && next.Destroyed);
roads.Clear();
roads[3] = new() { OnRemove = () => roads.Remove(3) };
roads[5] = new() { OnRemove = () => roads.Remove(5) };
Check("roads removed", () => GameNotifications.Publish(DestroyRoads, bridge.Execute(DestroyRoads), "guest") &&
    news.Tooltip == "Разрушено дорог: 2" && roads.Count == 0);
roads[6] = new() { OnRemove = () => { roads.Remove(6); roads.Remove(7); } };
roads[7] = new() { OnRemove = () => { roads.Remove(6); roads.Remove(7); } };
Check("count roads removed by callbacks", () => GameNotifications.Publish(DestroyRoads, bridge.Execute(DestroyRoads), "guest") &&
    news.Tooltip == "Разрушено дорог: 2");
Check("road interruption: stop on registry swap", () =>
{
    roads.Clear();
    roads[8] = new() { OnRemove = () => { roads.Remove(8); GameMB.BuildingsService.Roads = new(); } };
    var untouched = roads[9] = new() { OnRemove = () => roads.Remove(9) };
    try
    {
        var result = bridge.Execute(DestroyRoads);
        return result.Status == Partial && result.RoadsRemoved == 1 && !untouched.Destroyed;
    }
    finally { GameMB.BuildingsService.Roads = roads; roads.Clear(); }
});
roads[4] = new() { Destroyed = true };
Check("dead road", () => bridge.Execute(DestroyRoads).Status == NoTarget);

Complete("Roads");
var buildings = GameMB.BuildingsService.Buildings;
Check("empty buildings", () => bridge.Execute(DestroyBuilding).Status == NoTarget);
var hut = buildings[1] = new();
var ruin = hut.BuildingModel.ruin;
var hutIcon = hut.BuildingModel.icon;
Check("snapshot before removal", () => GameNotifications.Publish(DestroyBuilding, bridge.Execute(DestroyBuilding), "guest") &&
    news.Tooltip == "Хижина" && news.Icon == hutIcon &&
    hut.Destroyed && BuildingCreator.Last == (ruin, new UnityEngine.Vector2Int(7, 0), 2, true));
Check("news targets the new ruin, not the removed hut", () => ReferenceEquals(news.Broadcaster, BuildingCreator.Result));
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
Check("partial failure when recreation fails", () =>
    GameNotifications.Publish(DestroyBuilding, bridge.Execute(DestroyBuilding), "Иван") && buildings[1].Destroyed &&
    news.News == "Иван разрушил здание" && news.Tooltip == "Хижина. Создание руин не подтверждено." && news.Broadcaster == null);
buildings[1] = new();
BuildingCreator.ThrowOnCreate = true;
int beforeRuin = BuildingCreator.Calls;
Check("ruin exception reports removal without retry or technical text", () =>
{
    var result = bridge.Execute(DestroyBuilding);
    return result.Status == Partial && result.Failure.Contains("creator failed") &&
        GameNotifications.Publish(DestroyBuilding, result, "Иван") && news.News == "Иван разрушил здание" &&
        !news.Tooltip.Contains("creator failed") && buildings[1].Destroyed && BuildingCreator.Calls == beforeRuin + 1;
});
BuildingCreator.ThrowOnCreate = false;
foreach (var fault in new[] { "before", "after", "replace", "registry", "owner" })
{
    Check("removal interruption: " + fault, () =>
    {
        var owner = GameMB.StateService;
        int calls = 0;
        var original = buildings[1] = new();
        var replacement = new Building();
        original.OnRemove = () =>
        {
            calls++;
            if (fault == "before") throw new Exception("before unregister");
            buildings.Remove(1);
            if (fault == "after") throw new Exception("after unregister");
            if (fault == "replace") buildings[1] = replacement;
            if (fault == "registry") GameMB.BuildingsService.Buildings = new();
            if (fault == "owner") GameMB.StateService = new();
        };
        try
        {
            var count = BuildingCreator.Calls;
            var result = bridge.Execute(DestroyBuilding);
            if (calls != 1 || count != BuildingCreator.Calls || replacement.Destroyed) return false;
            if (fault == "before") return result.Status == Failed && !GameNotifications.Publish(DestroyBuilding, result, "guest");
            return result.Status == Partial && result.Subject == "Хижина" && result.Broadcaster == null &&
                GameNotifications.Publish(DestroyBuilding, result, "guest") && news.News == "guest разрушил здание";
        }
        finally
        {
            GameMB.StateService = owner;
            GameMB.BuildingsService.Buildings = buildings;
            buildings.Clear();
        }
    });
}
Complete("Buildings");
GameMB.ReputationService = new();
BlueprintTests.Run(bridge, Check);
Complete("Blueprints");
Serviceable.Settings = new();
{
    var state = GameMB.StateService.Cornerstones;
    var picks = state.currentPicks;
    var stones = MB.Settings.Stones;
    EffectModel Stone(string name) => stones[name] = new() { Name = name, DisplayName = name };
    var basic = Stone("basic");
    var late = Stone("late");
    var legend = Stone("legend");
    legend.rarity = EffectRarity.Legendary;
    var upgrade = Stone("upgrade");
    var special = Stone("[T] Meat +2");
    var gone = Stone("gone");
    gone.isEthereal = true;
    var locked = Stone("locked");
    locked.Enabled = false;
    MB.Settings.altarEffects = [new() { regularEffect = basic, upgradedEffect = upgrade }];
    GameMB.Biome.SeasonRewards = [
        new() { year = 1, effectsTable = new() { effects = [new(gone, 10), new(locked, 10), new(basic, 1)] } },
        new() { year = 2, effectsTable = new() { effects = [new(legend, 1)] } },
        new() { year = 5, effectsTable = new() { effects = [new(late, 1)] } }];
    bool Draw(int roll, string expected, int weight = 0)
    {
        UnityEngine.Random.Rolls.Enqueue(roll);
        UnityEngine.Random.Rolls.Enqueue(weight);
        var result = bridge.Execute(RandomCornerstone);
        return result.Status == Applied && result.Subject == expected && picks[^1].isExtra &&
            picks[^1].options is [var name] && name == expected && CornerstoneActions.IsDonation(picks[^1]);
    }
    foreach (var (roll, expected) in new[] { (49, "basic"), (50, "legend"), (70, "upgrade"), (95, special.Name) })
    {
        picks.Clear();
        Check("cornerstone roll " + roll, () => Draw(roll, expected));
    }
    Check("one change per offer; no immediate perk", () => GameMB.CornerstonesService.Changes == 4 && state.activeCornerstones.Count == 0);
    foreach (var fault in new[] { "subscriber", "replace", "owner" })
    {
        Check("cornerstone interruption: " + fault, () =>
        {
            var service = GameMB.CornerstonesService;
            var owner = GameMB.StateService;
            var changes = service.Changes;
            picks.Clear();
            service.OnChanged = () =>
            {
                if (fault == "owner") GameMB.StateService = new();
                if (fault == "replace") picks[0] = new() { options = [basic.Name] };
                if (fault == "subscriber") throw new Exception("subscriber fault");
            };
            try
            {
                var result = bridge.Execute(RandomCornerstone);
                if (service.Changes != changes + 1 || picks.Count != 1 || state.activeCornerstones.Count != 0) return false;
                if (fault == "replace") return result.Status == Failed && !CornerstoneActions.IsDonation(picks[0]);
                if (fault == "owner") return result.Status == Partial && GameMB.StateService.Cornerstones.currentPicks.Count == 0;
                return result.Status == Partial && CornerstoneActions.IsDonation(picks[0]) && result.Failure.Contains("subscriber fault") &&
                    GameNotifications.Publish(RandomCornerstone, result, "guest") && news.News == "guest предложил краеугольный камень" &&
                    news.Tooltip == "basic. Предложение добавлено, но обновление списка не подтверждено.";
            }
            finally { service.OnChanged = null; GameMB.StateService = owner; }
        });
    }
    picks.Clear();
    var ordinary = new RewardPickState { options = [basic.Name, legend.Name] };
    picks.Add(ordinary);
    Check("pending ordinary options exclude upgrade and duplicates", () => Draw(4, special.Name) &&
        picks[0] == ordinary && !CornerstoneActions.IsDonation(ordinary) && bridge.Execute(RandomCornerstone).Status == NoTarget);
    picks.Clear();
    state.activeCornerstones.Add(upgrade.Name);
    Check("active upgrade blocks base", () => Draw(0, legend.Name));
    state.activeCornerstones.Clear();
    GameMB.PerksService.Owned.Add(basic.Name);
    Check("owned base perk blocks upgrade", () => Draw(50, special.Name));
    GameMB.PerksService.Owned.Clear();
    picks.Clear();
    GameMB.CalendarService.Year = 5;
    var eggs = Stone("Eggs 15pm");
    Check("year five changes epic pool", () => Draw(0, late.Name));
    Check("special weights after empty annual pools", () => Draw(25, eggs.Name, 99) && Draw(25, special.Name, 49));
    picks.Clear();
    late.blockedBy = [basic];
    special.blockedBy = [late];
    picks.Add(ordinary);
    eggs.Enabled = false;
    special.Enabled = false;
    Check("blocked by pending regular stone", () => bridge.Execute(RandomCornerstone).Status == NoTarget);
    picks.Clear();
    picks.Add(new() { options = [upgrade.Name] });
    GameMB.CalendarService.Year = 1;
    Check("pending upgrade blocks regular stone", () => Draw(0, legend.Name) && bridge.Execute(RandomCornerstone).Status == NoTarget);
    picks.Clear();
    var fourth = Stone("fourth");
    var sixth = Stone("sixth");
    fourth.rarity = sixth.rarity = EffectRarity.Legendary;
    GameMB.Biome.SeasonRewards.Add(new() { year = 4, effectsTable = new() { effects = [new(legend, 50), new(fourth, 100)] } });
    GameMB.Biome.SeasonRewards.Add(new() { year = 6, effectsTable = new() { effects = [new(sixth, 100)] } });
    GameMB.CalendarService.Year = 4;
    Check("year four legendary weight boundary", () => Draw(50, fourth.Name, 50) && picks[0].date == 4);
    picks.Clear();
    GameMB.CalendarService.Year = 11;
    Check("year six legendary table persists after last annual choice", () => Draw(50, sixth.Name, 99) && picks[0].date == 6);
    picks.Clear();
    GameMB.Biome.SeasonRewards.Clear();
    GameMB.Biome.SeasonRewards.Add(new() { year = 1 });
    var water = Stone("Storm Water for Woodcutters");
    MB.Settings.altarEffects = [new() { regularEffect = water, upgradedEffect = upgrade, Unlocked = false }];
    state.activeCornerstones.Add(upgrade.Name);
    Stone("Frog Adding Grace Period");
    Stone("Blight Rate for Resolve Reputation - No Rep From Resolve - Holder");
    Stone("[Altar] Construction cost for nodes");
    Check("special excludes unlisted models and base of active altar stone", () => bridge.Execute(RandomCornerstone).Status == NoTarget);
    state.activeCornerstones.Clear();
    water.Enabled = false;
    Check("special respects native eligibility", () => bridge.Execute(RandomCornerstone).Status == NoTarget);
    water.Enabled = true;
    special.Enabled = true;
    string[] additions = ["Storm Water for Woodcutters", "Blight Rate for Resolve Reputation", "Construction cost for nodes",
        "Fishmen Lower Negative Mysteries", "Amber for Trade Packs", "Woodcutting speed for water",
        "Extra Prod for consumption", "Villagers For Corruption", "Blight Fighter Speed"];
    foreach (var name in additions)
    {
        if (name != water.Name) Stone(name);
        Check("special after tutorial weight: " + name, () => Draw(4, name, 149));
        UnityEngine.Random.Rolls.Clear();
    }
    Check("special pool exhausted after each offer once", () => Draw(0, special.Name, 49) &&
        bridge.Execute(RandomCornerstone).Status == NoTarget);
    picks.Clear();
    UnityEngine.Random.Rolls.Clear();
    GameMB.ReputationService.Finished = true;
    Check("no stone after game end", () => bridge.Execute(RandomCornerstone).Status == Unavailable);
    GameMB.ReputationService.Finished = false;
}
Complete("Cornerstones");
int creations = BuildingCreator.Calls;
Check("missing flower effect", () => SpawnActions.BloodFlower().Status == Unavailable);
var effect = Serviceable.Settings.RelicEffects["Spawn Blood Flower Near Hearth"] = new();
var flower = new RelicModel { Name = "Blightrot", displayName = new() { Text = "Багряный цветок (дубль)" } };
effect.toSpawn = [flower];
Check("reject original glade event", () => SpawnActions.BloodFlower().Status == Unavailable);
flower.Name = "Blightrot - Clone";
effect.Eligible = false;
Check("respect relic fitness", () => SpawnActions.BloodFlower().Status == NoTarget);
effect.Eligible = true;
effect.Field = Constants.Vector2IntNone;
buildings[1] = new();
var noRoom = bridge.Execute(BloodFlower);
Check("no room never creates or removes a building", () => noRoom.Status == NoTarget && BuildingCreator.Calls == creations && buildings.Count == 1 && !buildings[1].Destroyed);
Check("flower refusal explains placement", () => GameNotifications.Publish(BloodFlower, noRoom, "guest") &&
    news.News == "guest попытался вырастить багряный цветок" && news.Tooltip == "Нет подходящего места для размещения.");
effect.Field = new(17, 0);
GameMB.ReputationService.Finished = true;
Check("no spawns after game end", () => SpawnActions.BloodFlower().Status == Unavailable && BuildingCreator.Calls == creations);
GameMB.ReputationService.Finished = false;
BuildingCreator.Result = new Relic { BuildingModel = flower };
var spawn = bridge.Execute(BloodFlower);
Check("one clone on native field with localized details", () => spawn.Status == Applied && spawn.Subject == flower.displayName.Text &&
    spawn.Icon == flower.icon && BuildingCreator.Last == (flower, effect.Field, 0, false) && BuildingCreator.Calls == creations + 1);
Check("flower news targets the created flower", () => GameNotifications.Publish(BloodFlower, spawn, "Иван") &&
    ReferenceEquals(news.Broadcaster, BuildingCreator.Result));
BuildingCreator.Result = null;
Check("failed spawn is not repeated", () => SpawnActions.BloodFlower().Status == Failed && BuildingCreator.Calls == creations + 2);
flower.Destroyed = true;
Check("destroyed flower model rejected", () => SpawnActions.BloodFlower().Status == Unavailable && BuildingCreator.Calls == creations + 2);
int beforeCache = BuildingCreator.Calls;
var cache = new RelicModel { Name = "RewardChest_T1", displayName = new() { Text = "Малый позабытый тайник" } };
var cacheEffect = Serviceable.Settings.RelicEffects["Spawn Small Cache Near Hearth"] = new() { toSpawn = [cache], Field = Constants.Vector2IntNone };
var blockedCache = bridge.Execute(SmallCache);
Check("no room for cache leaves buildings intact", () => blockedCache.Status == NoTarget && BuildingCreator.Calls == beforeCache &&
    !buildings[1].Destroyed && GameNotifications.Publish(SmallCache, blockedCache, "Иван") && news.Tooltip == "Нет свободного места для тайника.");
Check("blocked cache news has no focus target", () => news.Broadcaster == null);
cacheEffect.Field = new(23, 0);
BuildingCreator.Result = new Relic { BuildingModel = cache };
var treasure = bridge.Execute(SmallCache);
Check("one small cache with localized news", () => treasure.Status == Applied && BuildingCreator.Calls == beforeCache + 1 &&
    BuildingCreator.Last == (cache, cacheEffect.Field, 0, false) && GameNotifications.Publish(SmallCache, treasure, "Иван") &&
    news.News == "Иван нашел клад" && news.Tooltip == cache.displayName.Text && news.Icon == cache.icon);
Check("cache news targets the created cache", () => ReferenceEquals(news.Broadcaster, BuildingCreator.Result));
{
    const GameAction wandering = WanderingTrader;
    GameMB.TradeService = trade;
    GameMB.GameTime = 500;
    var site = GameMB.MapService;
    var draws = UnityEngine.Random.Rolls;
    GameMB.BuildingsService.Hearths.Clear();
    site.Roads.Add(new(1, 1));
    site.Taken.Add(new(3, 1));
    site.Hidden.Add(new(5, 1));
    var hermit = new RelicModel { Name = "Glade Trader - The Hermit", displayName = new() { Text = "Отшельник" } };
    Serviceable.Settings.Relics = [cache, hermit];
    int beforeVisit = BuildingCreator.Calls;
    Serviceable.Settings.RelicEffects.Clear();
    draws.Enqueue(0);
    for (int i = 0; i < 256; i++) { draws.Enqueue(4); draws.Enqueue(1); }
    draws.Enqueue(70);
    Check("trader stops after 256 hidden footprints without fallback", () => bridge.Execute(wandering).Status == NoTarget &&
        BuildingCreator.Calls == beforeVisit && draws.Count == 1 && draws.Peek() == 70);
    draws.Clear();
    foreach (var draw in new[] { 0, 100, 1, 1, 1, 2, 1, 4, 1, 70, 1 }) draws.Enqueue(draw);
    var natural = new Relic { BuildingModel = hermit, state = new() { nextDynamicEffectChange = 620 } };
    var visitor = new Relic { BuildingModel = hermit, state = new() { nextDynamicEffectChange = 620 } };
    BuildingCreator.Result = visitor;
    var visitResult = bridge.Execute(wandering);
    Check("only donated visit lasts half the native interval", () => visitResult.Status == Applied &&
        visitor.state.nextDynamicEffectChange == 560 && natural.state.nextDynamicEffectChange == 620 &&
        BuildingCreator.Calls == beforeVisit + 1 && BuildingCreator.Last.Item1 == hermit);
    Check("without hearth skip edge, road, occupied and fogged tiles then use first valid random site", () =>
        visitResult.Status == Applied && BuildingCreator.Last.Item2 == new UnityEngine.Vector2Int(70, 1) && draws.Count == 0);
    draws.Clear();
    GameMB.BuildingsService.Hearths[1] = new();
    GameMB.BuildingsService.Hearths[1].Area.Add(new(8, 1));
    Check("wandering trader news focuses visitor", () => GameNotifications.Publish(wandering, visitResult, "Иван") &&
        news.News == "Иван привёл бродячего торговца" && news.Tooltip == "Отшельник" && ReferenceEquals(news.Broadcaster, visitor));
    foreach (var suffix in new[] { "The Shaman", "The Seer" })
    {
        var traderModel = new RelicModel { Name = "Glade Trader - " + suffix };
        Serviceable.Settings.Relics = [hermit, traderModel];
        draws.Enqueue(1);
        draws.Enqueue(8);
        draws.Enqueue(1);
        var second = new Relic { BuildingModel = traderModel, state = new() { nextDynamicEffectChange = 620 } };
        BuildingCreator.Result = second;
        Check("independent visit: " + suffix, () => bridge.Execute(wandering).Status == Applied &&
            BuildingCreator.Last.Item1 == traderModel && BuildingCreator.Last.Item2 == new UnityEngine.Vector2Int(8, 1) &&
            second.state.nextDynamicEffectChange == 560 && visitor.state.nextDynamicEffectChange == 560);
        draws.Clear();
    }
    GameMB.BuildingsService.Hearths.Clear();
}
villagers.Villagers.Clear();
Complete("Spawn");
var worker = villagers.Villagers[1] = new() { Assigned = true };
villagers.Villagers[2] = new() { Assigned = true };
villagers.Villagers[3] = new();
villagers.Villagers[4] = new() { Assigned = true, state = new() { isAlive = false } };
villagers.Villagers[5] = new() { Assigned = true, Destroyed = true };
villagers.Villagers[6] = new() { Assigned = true, IsBoundToWorkplace = true };
GameMB.ReputationService.Finished = true;
Check("riot skips finished settlement", () => bridge.Execute(Riot).Status == Unavailable && villagers.Releases == 0);
GameMB.ReputationService.Finished = false;
var riot = bridge.Execute(Riot);
Check("riot releases all living assigned villagers only", () => riot.Status == Applied && villagers.Releases == 2 &&
    !worker.Assigned && !villagers.Villagers[2].Assigned && worker.state.isAlive && villagers.Villagers[2].state.isAlive &&
    GameNotifications.Publish(Riot, riot, "Иван") && news.News == "Иван устроил бунт" && news.Tooltip == "Освобождено рабочих мест: 2");
var quiet = bridge.Execute(Riot);
Check("repeat riot has no target", () => quiet.Status == NoTarget && villagers.Releases == 2 &&
    GameNotifications.Publish(Riot, quiet, "Иван") && news.Tooltip == "Нет жителей, назначенных на рабочие места.");
worker.Assigned = true;
Check("riot allows reassignment", () => bridge.Execute(Riot).Status == Applied && villagers.Releases == 3);
foreach (var fault in new[] { "before", "second", "after", "owner", "replace" })
{
    Check("riot interruption: " + fault, () =>
    {
        var service = GameMB.VillagersService = new();
        var firstWorker = service.Villagers[1] = new() { Assigned = true };
        var secondWorker = service.Villagers[2] = new() { Assigned = true };
        service.BeforeRelease = () =>
        {
            if (fault == "before" || fault == "second" && service.Releases == 1) throw new Exception("release fault");
        };
        service.AfterRelease = () =>
        {
            if (fault == "after") throw new Exception("release fault");
            if (fault == "owner") GameMB.VillagersService = new();
            if (fault == "replace") service.Villagers[2] = new() { Assigned = true };
        };
        try
        {
            var result = bridge.Execute(Riot);
            if (fault == "before") return result.Status == Failed && firstWorker.Assigned && service.Releases == 0;
            return result.Status == Partial && service.Releases == 1 && !firstWorker.Assigned && secondWorker.Assigned &&
                service.Villagers[2].Assigned && GameNotifications.Publish(Riot, result, "guest") &&
                news.News == "guest устроил бунт" && news.Tooltip == "Освобождено рабочих мест: 1. Бунт прерван.";
        }
        finally { GameMB.VillagersService = villagers; }
    });
}
Complete("Riot");
var map = GameMB.MapService = new();
var deposits = GameMB.StateService.World.ore;
var rolls = UnityEngine.Random.Rolls;
Serviceable.Settings.effects = [new() { ore = new() { Name = "Coal Ore", displayName = new() { Text = "Уголь" } } },
    new() { ore = new() { Name = "Copper Ore", displayName = new() { Text = "Медь" } } },
    new() { ore = new() { Name = "Salt Ore", displayName = new() { Text = "Соль" } } }];
{
    const GameAction mine = RandomOre;
    var hearths = GameMB.BuildingsService.Hearths;
    hearths[1] = new();
    hearths[1].Area.Add(new(0, 1));
    Check("outside native hearth area is allowed even within 30 tiles", () => bridge.Execute(mine).Status == Applied && deposits.ContainsKey(new(0, 0)));
    deposits.Clear();
    foreach (var roll in new[] { 0, 1, 41, 1, UnityEngine.Random.Highest, 0, 0, 0, 2 }) rolls.Enqueue(roll);
    foreach (var percent in new[] { 25, 50 }) UnityEngine.Random.OrePercentages.Enqueue(percent);
    var mined = bridge.Execute(mine);
    Check("highest roll places only two ore tiles", () => mined.Status == Applied && deposits.Count == 2);
    Check("one square, separate ore draws and localized news", () =>
        System.Linq.Enumerable.All(deposits.Keys, p => p.x >= 40 && p.x <= 42) && GameNotifications.Publish(mine, mined, "Иван") &&
        news.News == "Иван выкопал шахту" && news.Tooltip == "Залежи (2): Уголь, Соль");
    var oreNews = news.Broadcaster;
    Check("ore news focuses the first deposit", () =>
    {
        oreNews.Focus();
        return ReferenceEquals(map.Focused, map.Ore[new(40, 0)]);
    });
    map.Ore[new(40, 0)] = new() { Field = new(40, 0) };
    Check("skip replacement and focus remaining deposit", () =>
    {
        oreNews.Focus();
        return ReferenceEquals(map.Focused, map.Ore[new(40, 1)]);
    });
    map.Ore.Remove(new(40, 1));
    map.Focused = null;
    Check("stale ore news leaves camera alone", () => { oreNews.Focus(); return map.Focused == null; });
    Check("ore keeps independent fractions across all layers", () => deposits.Count == 2 &&
        deposits[new(40, 0)].mainCharges is [25, 10, 1] && deposits[new(40, 0)].extraCharges is [0, 5, 3] &&
        deposits[new(40, 1)].mainCharges is [50, 20, 1] && deposits[new(40, 1)].extraCharges is [0, 10, 6] &&
        Serviceable.Settings.effects[0].ore.mainCharges[0] == 100);
    rolls.Clear();
    deposits.Clear();
    foreach (var roll in new[] { 45, 1, 2, 0, 1, 0, 1 }) rolls.Enqueue(roll);
    Check("random map coordinates allow duplicate resource types", () => bridge.Execute(mine).Status == Applied && deposits.Count == 2 &&
        System.Linq.Enumerable.All(deposits, pair => pair.Key.x == 44 && pair.Value.model == "Copper Ore"));
    deposits.Clear();
    map = GameMB.MapService = new();
    map.Taken.UnionWith([new(40, 0), new(41, 0), new(42, 0)]);
    map.Hidden.Add(new(40, 1));
    map.Springs.Add(new(42, 2));
    map.Terrain[new(42, 1)] = FieldType.Water;
    map.Terrain[new(40, 2)] = FieldType.Grass;
    deposits.Add(new(41, 2), new() { model = "original", mainCharges = [100] });
    foreach (var roll in new[] { 40, 1, 41, 1 }) rolls.Enqueue(roll);
    Check("one remaining tile is enough", () => bridge.Execute(mine).Status == Applied && deposits.Count == 2 &&
        deposits.ContainsKey(new(41, 1)) && deposits[new(41, 2)].model == "original" && map.Taken.Count == 3);
    Check("fog excluded and original ore unchanged", () => !deposits.ContainsKey(new(40, 1)) &&
        deposits[new(41, 2)].mainCharges[0] == 100 && deposits[new(41, 1)].mainCharges[0] == 25);
    map.Taken.Add(new(0, 0));
    Check("no valid draw leaves everything intact", () => bridge.Execute(mine).Status == NoTarget && map.Attempts == 1);
    deposits.Clear();
    map = GameMB.MapService = new();
    hearths[2] = new();
    hearths[2].Area.Add(new(40, 1));
    map.Taken.UnionWith([new(40, 0), new(40, 2), new(41, 0), new(41, 2), new(42, 0), new(42, 1), new(42, 2)]);
    foreach (var roll in new[] { 41, 1 }) rolls.Enqueue(roll);
    Check("exclude final cell inside second hearth area", () => bridge.Execute(mine).Status == Applied &&
        deposits.Count == 1 && deposits.ContainsKey(new(41, 1)));
    deposits.Clear();
    hearths[2].Area.Add(new(0, 0));
    for (int i = 0; i < 256; i++) { rolls.Enqueue(0); rolls.Enqueue(0); }
    rolls.Enqueue(41);
    rolls.Enqueue(1);
    var refused = bridge.Execute(mine);
    Check("stop after 256 protected draws without fallback", () => refused.Status == NoTarget && deposits.Count == 0 && rolls.Count == 2 &&
        GameNotifications.Publish(mine, refused, "Иван") && news.News == "Иван не смог найти руду");
    rolls.Clear();
    hearths[2].Lit = false;
    map = GameMB.MapService = new();
    for (int i = 0; i < 255; i++) { rolls.Enqueue(0); rolls.Enqueue(1); }
    Check("last draw can use an unlit hearth area", () => bridge.Execute(mine).Status == Applied && deposits.ContainsKey(new(0, 0)));
    deposits.Clear();
    map = GameMB.MapService = new();
    map.Ignore = true;
    Check("unconfirmed placement is not success or retried", () => bridge.Execute(mine).Status == Failed && map.Attempts == 1);
    foreach (bool throws in new[] { false, true })
    {
        deposits.Clear();
        map = GameMB.MapService = new();
        map.AfterSpawn = () => { if (throws) map.ThrowOnSpawn = true; else map.Ignore = true; };
        foreach (var roll in new[] { 41, 1, 2 }) rolls.Enqueue(roll);
        Check("only first ore confirmed; second throws=" + throws, () =>
        {
            var result = bridge.Execute(mine);
            if (result.Status != Partial || !GameNotifications.Publish(mine, result, "Иван")) return false;
            news.Broadcaster.Focus();
            return map.Attempts == 2 && deposits.Count == 1 && map.Focused == map.Ore[new(40, 0)] &&
                news.Tooltip == "Залежи (1): Уголь. Размещение остальных залежей не подтверждено.";
        });
    }
    deposits.Clear();
    map = GameMB.MapService = new();
    map.AfterSpawn = () => { for (int x = 40; x < 43; x++) for (int y = 0; y < 3; y++) map.Taken.Add(new(x, y)); };
    foreach (var roll in new[] { 41, 1, 2 }) rolls.Enqueue(roll);
    Check("recheck occupied tiles after callbacks", () => bridge.Execute(mine).Status == Applied && deposits.Count == 1 && map.Attempts == 1);
    Serviceable.Settings.effects = [];
    Check("no native ore effects", () => bridge.Execute(mine).Status == Unavailable);
}
Complete("Ore");
Console.WriteLine($"{total - failures}/{total} passed");
return failures;
