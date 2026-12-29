using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Eremite;
using Eremite.Model;
using Random = UnityEngine.Random;

namespace AtS.GGintegration.Game;

internal static class CornerstoneActions
{
    // Nothing identifying donations goes into the save. The game owns the lifetime of each pick.
    private static readonly ConditionalWeakTable<RewardPickState, object> Offers = new();
    private static readonly (string Name, int Weight)[] SpecialStones =
    [
        // Tutorial I and II.
        ("Crude Workstation Speed +50", 50), ("Eggs 15pm", 100), ("Fiber 15pm", 100),
        ("[T] Barrels 5pm", 100), ("[T] Meat +2", 50), ("[T] Jerky +5", 50),
        ("[T] Ale 5pm", 50), ("[T] Oil 5pm", 50),
        // Default Year 1 and Default Year 2+.
        ("Storm Water for Woodcutters", 100), ("Blight Rate for Resolve Reputation", 100),
        ("Construction cost for nodes", 100),
        // Standalone effects without a seasonal weight use the same baseline.
        ("Fishmen Lower Negative Mysteries", 100), ("Amber for Trade Packs", 100),
        ("Woodcutting speed for water", 100), ("Extra Prod for consumption", 100),
        ("Villagers For Corruption", 100), ("Blight Fighter Speed", 100)
    ];

    public static bool IsDonation(RewardPickState? pick) => pick != null && Offers.TryGetValue(pick, out _);

    public static ActionResult Offer()
    {
        if (GameMB.ReputationService?.IsGameFinished() != false) return ActionResult.Unavailable;
        var owner = GameMB.StateService;
        var state = owner?.Cornerstones;
        var service = GameMB.CornerstonesService;
        var calendar = GameMB.CalendarService;
        var biome = GameMB.Biome;
        var settings = MB.Settings;
        var twitch = MB.TwitchService;
        if (state?.currentPicks == null || state.activeCornerstones == null || service == null || calendar == null ||
            settings == null || biome == null || biome.seasons == null || twitch == null || GameMB.PerksService == null)
            return ActionResult.Unavailable;

        var rewards = biome.seasons.SeasonRewards;
        // Reroll and Extend resolve the table by date after reloading. Use a real reward date even for altar picks.
        var anchor = rewards?.Where(r => r.year <= calendar.Year).OrderByDescending(r => r.year).FirstOrDefault();
        if (anchor == null || anchor.effectsTable == null) return ActionResult.NoTarget;
        var pending = new HashSet<string>(state.currentPicks.SelectMany(p => p.options));
        var excluded = Exclusions(settings, pending, state.activeCornerstones);
        var stone = Draw(settings, rewards!, calendar.Year, excluded, pending);
        if (stone == null) return ActionResult.NoTarget;

        var result = ActionResult.Applied(stone.DisplayName);
        var pick = new RewardPickState
        {
            date = anchor.Date,
            seed = Random.Range(0, int.MaxValue),
            id = twitch.GetUniqueTwitchId(),
            isExtra = true,
            options = [stone.Name]
        };
        Offers.Add(pick, new object());
        var picks = state.currentPicks;
        picks.Add(pick);
        string? failure = null;
        try { service.OnPicksChanged.OnNext(default); }
        catch (System.Exception ex) { failure = ex.ToString(); }
        // An identical option on a replacement pick is not our offer.
        if (!ReferenceEquals(picks, state.currentPicks) || !picks.Any(item => ReferenceEquals(item, pick)))
            return ActionResult.Failed(failure ?? "Cornerstone offer no longer present");
        if (!ReferenceEquals(owner, GameMB.StateService) || !ReferenceEquals(state, owner.Cornerstones) ||
            !ReferenceEquals(service, GameMB.CornerstonesService))
            failure ??= "Cornerstone owner changed during notification";
        return failure == null ? result : ActionResult.Partial(failure, result.Subject);
    }

    private static HashSet<string> Exclusions(Settings settings, HashSet<string> pending, List<string> active)
    {
        var excluded = new HashSet<string>(pending);
        bool InUse(string name) => pending.Contains(name) || active.Contains(name) || GameMB.PerksService.HasPerk(name);
        foreach (var name in pending)
        {
            if (!settings.ContainsEffect(name)) continue;
            var option = settings.GetEffect(name);
            if (option == null || option.blockedBy == null) continue;
            foreach (var blocker in option.blockedBy)
                if (blocker != null) excluded.Add(blocker.Name);
        }
        foreach (var pair in settings.altarEffects)
        {
            if (pair == null || pair.regularEffect == null || pair.upgradedEffect == null) continue;
            if (InUse(pair.regularEffect.Name)) excluded.Add(pair.upgradedEffect.Name);
            if (InUse(pair.upgradedEffect.Name)) excluded.Add(pair.regularEffect.Name);
        }
        return excluded;
    }

    private static EffectModel? Draw(Settings settings, List<SeasonRewardModel> rewards, int year,
        HashSet<string> excluded, HashSet<string> pending)
    {
        var epic = new Pool();
        var legendary = new Pool();
        var altar = new Pool();
        var special = new Pool();
        bool Eligible(EffectModel effect) => effect != null && !effect.isEthereal && !excluded.Contains(effect.Name) &&
            (effect.blockedBy == null || !effect.blockedBy.Any(b => b != null && pending.Contains(b.Name)));

        void Annual(Pool pool, int tableYear, EffectRarity rarity)
        {
            var table = rewards.Find(r => r.year == tableYear)?.effectsTable;
            if (table == null) return;
            foreach (var entry in table.effects)
                if (entry.chance > 0 && Eligible(entry.effect) && entry.effect.rarity == rarity && entry.effect.CanBeDrawn())
                    pool.Add(entry.effect, entry.chance);
        }

        Annual(epic, year >= 5 ? 5 : 1, EffectRarity.Epic);
        Annual(legendary, year >= 6 ? 6 : year >= 4 ? 4 : 2, EffectRarity.Legendary);
        foreach (var pair in settings.altarEffects)
            if (pair != null && Eligible(pair.upgradedEffect) && pair.CanBeDrawn()) altar.Add(pair.upgradedEffect, 1);
        foreach (var (name, weight) in SpecialStones)
        {
            if (!settings.ContainsEffect(name)) continue;
            var effect = settings.GetEffect(name);
            if (Eligible(effect) && effect.CanBeDrawn()) special.Add(effect, weight);
        }

        var categories = new[] { (epic, 50), (legendary, 20), (altar, 25), (special, 5) };
        var total = categories.Where(c => c.Item1.Total > 0).Sum(c => c.Item2);
        if (total == 0) return null;
        int roll = Random.Range(0, total);
        foreach (var (pool, weight) in categories)
            if (pool.Total > 0 && (roll -= weight) < 0) return pool.Pick();
        return null;
    }

    private sealed class Pool
    {
        private readonly List<(EffectModel Effect, int Threshold)> _items = new();
        public int Total { get; private set; }

        public void Add(EffectModel effect, int weight)
        {
            Total += weight;
            _items.Add((effect, Total));
        }

        public EffectModel Pick()
        {
            int roll = Random.Range(0, Total);
            return _items.First(item => roll < item.Threshold).Effect;
        }
    }
}
