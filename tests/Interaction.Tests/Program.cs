using AtS.GGintegration.Events;
using AtS.GGintegration.Interaction;
using static AtS.GGintegration.Interaction.GameAction;

static void Check(bool valid, string name)
{
    if (!valid) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}

static DonationReceived Payment(decimal amount) => new("42", amount, 8, "guest", "!donate 9");
static DonationReceived? DebugDonation(string text) => DebugCommandParser.Parse(new MessageReceived("42", 8, "guest", 55, 123, text));

var warnings = new List<string>();
var rules = new InteractionEngine([(NewVillager, 10), (GiftGold, 10), (GiftFood, 9), (DestroyRoads, 0), (StealFood, -5)], warnings.Add);
Check(warnings.Count == 2 && warnings.Any(w => w.Contains("StealFood")) && warnings.Any(w => w.Contains("NewVillager") && w.Contains("GiftGold")), "invalid price and duplicate warn; zero is silent");
Check(rules.Match(Payment(10))?.Action == NewVillager, "configuration order beats alphabetical order");
Check(new InteractionEngine([(GiftGold, 10), (NewVillager, 10)], warnings.Add).Match(Payment(10))?.Action == GiftGold, "reverse order changes winner");
Check(rules.Match(Payment(9.999m))?.Action == GiftFood, "fraction below price never rounds up");
var donation = Payment(10.99m);
var command = rules.Match(donation);
Check(command?.Action == NewVillager && donation.Message == "!donate 9" && donation.Amount == 10.99m, "preserve original event");
Check(typeof(GameCommand).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic |
    System.Reflection.BindingFlags.Public).All(f => f.FieldType == typeof(GameAction) || f.FieldType == typeof(string)),
    "queued commands never retain donation objects");
var huge = new string('a', 64000);
Check(rules.Match(new("42", 10, 8, "guest", huge))?.UserName == "guest" &&
    typeof(GameCommand).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic |
        System.Reflection.BindingFlags.Public).Length == 2, "queued payload contains only action and name");
Check(rules.Match(new("42", 10, 8, huge, null))?.UserName == huge[..35] + "…", "bound long viewer names");
Check(rules.Match(new("42", 10, 8, huge[..34] + "🌲abc", null))?.UserName == huge[..34] + "…", "keep surrogate pairs intact");
Check(new[] { -5m, 0m, 0.99m, 5m, 20m, decimal.MaxValue }.All(n => rules.Match(Payment(n)) == null), "invalid, unknown and oversized prices ignored");
Check(new InteractionEngine([(GiftGold, int.MaxValue)], warnings.Add).Match(Payment(2147483647.9m))?.Action == GiftGold, "truncate before range check");
var debug = DebugDonation("!donate 10.99 !donate 9");
Check(debug is { ChannelId: "42", UserId: 8, UserName: "guest", Amount: 10.99m, Message: "!donate 9" } && rules.Match(debug)?.Action == command?.Action, "same event fields and matching for debug");
Check(DebugDonation("!donate 10") is { Amount: 10, Message: null }, "optional comment");
Check(new[] { "hello", "!donate", " !donate 10", "!Donate 10", "!donatex 10", "!donate 0", "!donate -1", "!donate 10,5", "!donate 1e1", "!donate 9.99999999999999999999999999999999" }.All(s => DebugDonation(s) == null), "reject other chat and inexact numbers");
