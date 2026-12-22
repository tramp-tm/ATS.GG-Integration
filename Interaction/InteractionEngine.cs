using System;
using System.Collections.Generic;
using AtS.GGintegration.Events;

namespace AtS.GGintegration.Interaction;

internal sealed class InteractionEngine
{
    private readonly Dictionary<int, GameAction> _actions = new();

    public InteractionEngine(IEnumerable<(GameAction Action, int Price)> rules, Action<string> warn)
    {
        foreach (var (action, price) in rules)
        {
            if (price == 0) continue;
            if (price < 0)
                warn($"Ignoring {action}: negative price {price}.");
            else if (_actions.TryGetValue(price, out var winner))
                warn($"Price {price}: using {winner}, ignoring {action}.");
            else
                _actions.Add(price, action);
        }
    }

    public GameCommand? Match(DonationReceived donation)
    {
        var price = decimal.Truncate(donation.Amount);
        if (price is < 1 or > int.MaxValue) return null;
        return _actions.TryGetValue((int)price, out var action) ? new GameCommand(action, donation) : null;
    }
}
