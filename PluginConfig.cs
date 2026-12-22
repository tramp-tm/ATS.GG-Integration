using BepInEx.Configuration;

namespace AtS.GGintegration;

internal sealed class PluginConfig(ConfigFile config)
{
    private static string Section => PluginInfo.PLUGIN_NAME;
    public readonly ConfigEntry<string> ChannelId = config.Bind(Section, "ChannelId", "37982", "Channel ID");
    public readonly ConfigEntry<bool> Enable = config.Bind(Section, "Enable", true, "Enable donation interactive");
    public readonly ConfigEntry<bool> Debug = config.Bind(Section, "DEBUG", false, "DEBUG MODE");
    public readonly ConfigEntry<int> BloodFlower = config.Bind(Section, "BloodFlower", 0, "Spawn blood flower");
    public readonly ConfigEntry<int> GiftGold = config.Bind(Section, "GiftGold", 0, "Get 1 Amber");
    public readonly ConfigEntry<int> GiftGoods = config.Bind(Section, "GiftGoods", 0, "Get 10 random goods");
    public readonly ConfigEntry<int> GiftGoodGoods = config.Bind(Section, "GiftGoodGoods", 0, "Get 10 random goods");
    public readonly ConfigEntry<int> StealFood = config.Bind(Section, "StealFood", 0, "Steal 1 stack of food");
    public readonly ConfigEntry<int> StealAllFood = config.Bind(Section, "StealAllFood", 0, "Steal All food");
    public readonly ConfigEntry<int> GiftFood = config.Bind(Section, "GiftFood", 0, "Gift 10 food");
    public readonly ConfigEntry<int> BoostMood = config.Bind(Section, "BoostMood1", 0, "Increase the mood of Villager +1");
    public readonly ConfigEntry<int> WeakMood = config.Bind(Section, "WeakMood1", 0, "Decrease the mood of Villager -1");
    public readonly ConfigEntry<int> DestroyRoads = config.Bind(Section, "DestroyRoads", 0, "Destroy all roads");
    public readonly ConfigEntry<int> DestroyBuilding = config.Bind(Section, "DestroyBuilding", 0, "Destroy random building");
    public readonly ConfigEntry<int> TraderArrival = config.Bind(Section, "TraderArrival", 0, "Force trader arrival");
    public readonly ConfigEntry<int> UpQueen = config.Bind(Section, "UpQueen", 0, "+1 The Queen's Impatience");
    public readonly ConfigEntry<int> DownQueen = config.Bind(Section, "DownQueen", 0, "-1 The Queen's Impatience");
    public readonly ConfigEntry<int> NewVillager = config.Bind(Section, "NewVillager", 0, "1 Newcomers");
    public readonly ConfigEntry<int> ExpelVillager = config.Bind(Section, "ExpelVillager", 0, "Expel a random settler");
}
