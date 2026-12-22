using System;
using System.Collections.Generic;
using AtS.GGintegration.Game;
using AtS.GGintegration.Interaction;

namespace AtS.GGintegration.ws_client;

internal sealed class DonatController
{
    private readonly GameBridge _bridge = new();
    private readonly Dictionary<(GameAction Action, string Stage), (Type? Type, string Message)> _failures = new();

    public void Execute(GameCommand command)
    {
        var action = command.Action;
        const string execution = "execution";
        const string notification = "notification";
        ActionResult result;
        try
        {
            result = _bridge.Execute(action);
        }
        catch (Exception ex)
        {
            Report(action, execution, ex.Message, ex);
            return;
        }
        if (result.Status == ActionStatus.NoTarget)
            Report(action, execution, nameof(ActionStatus.NoTarget));
        else if (result.Status == ActionStatus.Applied)
            _failures.Remove((action, execution));
        else
        {
            Report(action, execution, result.Failure ?? result.Status.ToString());
            return;
        }

        try
        {
            if (GameNotifications.Publish(action, result, command.Donation.UserName))
                _failures.Remove((action, notification));
            else
                Report(action, notification, "News service unavailable");
        }
        catch (Exception ex) { Report(action, notification, ex.Message, ex); }
    }

    private void Report(GameAction action, string stage, string message, Exception? error = null)
    {
        var key = (action, stage);
        var failure = (error?.GetType(), message);
        if (_failures.TryGetValue(key, out var previous) && previous == failure) return;
        _failures[key] = failure;
        if (error == null) Plugin.LogWarning($"{action} {stage}: {message}");
        else Plugin.LogError($"{action} {stage}: {error}");
    }
}
