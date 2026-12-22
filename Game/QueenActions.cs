using System;
using Eremite;
using Eremite.Services;

namespace AtS.GGintegration.Game;

internal static class QueenActions
{
    public static ActionResult Change(int points)
    {
        var reputation = GameMB.ReputationService;
        if (reputation == null || reputation.IsGameFinished()) return ActionResult.Unavailable;

        var limit = reputation.GetReputationPenaltyToLoose();
        var remaining = reputation.GetPenaltyLeftToLoose();
        if (limit <= 0 || !(remaining >= 0 && remaining <= limit)) return ActionResult.Unavailable;

        // The game checks defeat immediately and publishes the requested delta before clamping is reflected in the event.
        var before = limit - remaining;
        var delta = Math.Max(-before, points);
        if (delta == 0 || before + delta >= limit) return ActionResult.NoTarget;

        reputation.AddReputationPenalty(delta, ReputationChangeSource.Other, false, "GoodGame");
        var after = limit - reputation.GetPenaltyLeftToLoose();
        if (delta > 0 ? after <= before : after >= before)
            return ActionResult.Failed("Impatience did not change as requested");
        return ActionResult.Applied($"Нетерпение Королевы: {before:0.##} → {after:0.##}");
    }
}
