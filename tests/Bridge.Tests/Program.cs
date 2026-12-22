using System;
using AtS.GGintegration.ws_client;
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
Check("first settlement", () => new GameBridge().GiftFood(2) != null && old.Stock["fish"] == 3);
var stock = GameService.StorageService = new();
stock.Stock["pie"] = 1;
var pie = new GoodModel { Name = "pie" };
Serviceable.Settings = new() { Goods = [pie] };
var bridge = new GameBridge();
Check("second settlement", () => bridge.GiftFood(2) != null && stock.Stock["pie"] == 3 && old.Stock["fish"] == 3);
pie.Destroyed = true;
Check("destroyed food", () => bridge.GiftFood(2) == null && stock.Stock["pie"] == 3);
Check("empty goods", () => bridge.GiftGoods(2) == null);
Check("empty theft", () => bridge.StealFood(false) == null && bridge.StealFood(true) == null);
Serviceable.Settings.tradeCurrency = new() { Destroyed = true, Name = "amber" };
Check("dead currency", () => bridge.GiftGold(2) == null && !stock.Stock.ContainsKey("amber"));
Serviceable.Settings.Goods = [null, new() { displayName = null }, new() { Name = "pie" }];
Check("replacement food", () => new GameBridge().StealFood(false) != null && stock.Stock["pie"] == 0);
Serviceable.Settings.Destroyed = true;
Check("dead settings", () => new GameBridge().GiftGold(1) == null);
Serviceable.Settings = null;
Check("missing settings", () => new GameBridge().GiftFood(1) == null);
var villagers = GameMB.VillagersService;
GameMB.RacesService.Races = [];
Check("empty races", () => bridge.SpawnVillager() == null && villagers.Spawns == 0);
GameMB.RacesService.Races = [new() { Destroyed = true }];
Check("dead race", () => bridge.SpawnVillager() == null && villagers.Spawns == 0);
GameMB.RacesService.Races = [new()];
villagers.Spawned.Destroyed = true;
Check("dead villager", () => bridge.SpawnVillager() == null);
villagers.Spawned = new();
villagers.Spawned.raceModel.Destroyed = true;
Check("dead dependent race", () => bridge.SpawnVillager() == null);
villagers.Spawned = new();
Check("spawn", () => bridge.SpawnVillager().Contains("fox Kit"));
villagers.VillagerCount = 0;
Check("empty settlement", () => bridge.LeaveVillager() == null);
villagers.VillagerCount = 1;
var effects = GameMB.EffectsService;
villagers.Kill = () =>
{
    if (effects.Block == null) throw new Exception("missing block");
    GameMB.EffectsService = new();
    throw new InvalidOperationException();
};
Check("release original effect block on failure", () =>
{
    try { bridge.LeaveVillager(); }
    catch (InvalidOperationException) { return effects.Block == null; }
    return false;
});
villagers.Kill = null;
Check("exile", () => bridge.LeaveVillager() != null && GameMB.EffectsService.Block == null);
GameMB.TradeService = null;
Check("absent trade service", () => bridge.TraderArrival() == null);
Serviceable.NewsService = null;
Check("absent news service", () => { bridge.Notify("news", "text"); return true; });

var roads = GameMB.BuildingsService.Roads;
Check("empty roads", () => bridge.DestroyRoads() == null);
var stuck = roads[1] = new();
var next = roads[2] = new() { OnRemove = () => roads.Remove(2) };
Check("bounded removal without false success", () => bridge.DestroyRoads() == null && stuck.Destroyed && next.Destroyed);
roads.Clear();
roads[3] = new() { OnRemove = () => roads.Remove(3) };
Check("road removed", () => bridge.DestroyRoads() != null && roads.Count == 0);
roads[4] = new() { Destroyed = true };
Check("dead road", () => bridge.DestroyRoads() == null);

var buildings = GameMB.BuildingsService.Buildings;
Check("empty buildings", () => bridge.DestroyBuilding(1) == null);
var hut = buildings[1] = new();
var ruin = hut.BuildingModel.ruin;
Check("snapshot before removal", () => bridge.DestroyBuilding(1) == "разрушил hut" &&
    hut.Destroyed && BuildingCreator.Last == (ruin, 7, 2, true));
buildings.Clear();
var invalid = buildings[1] = new();
invalid.BuildingModel.ruin.Destroyed = true;
Check("dead ruin", () => bridge.DestroyBuilding(1) == null && !invalid.Destroyed);
buildings[2] = null;
buildings[3] = new() { Destroyed = true };
buildings[4] = new() { BuildingState = null };
buildings[5] = new();
buildings[5].BuildingModel.Destroyed = true;
Check("invalid building dependencies", () => bridge.DestroyBuilding(5) == null && !buildings[5].Destroyed);
buildings.Clear();
var other = buildings[2] = new();
buildings[1] = new();
other.OnRemove = () => buildings[1].Destroyed = true;
Check("revalidate after sibling removal", () => bridge.DestroyBuilding(2) == "разрушил hut");
buildings.Clear();
buildings[1] = new();
BuildingCreator.Result = null;
Check("no success on failed recreation", () => bridge.DestroyBuilding(1) == null);
Console.WriteLine($"{total - failures}/{total} passed");
return failures;
