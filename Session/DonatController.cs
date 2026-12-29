using System;
using System.Collections.Generic;
using AtS.GGintegration.Game;
using AtS.GGintegration.Interaction;
using Eremite.Controller;

namespace AtS.GGintegration.ws_client;

internal sealed class DonatController(SessionLog log, GameBridge bridge)
{
    private readonly Dictionary<(GameAction Action, string Stage), (Type? Type, string Message)> _failures = new();

    public void Execute(GameCommand command)
    {
        var action = command.Action;
        var owner = GameController.Instance;
        var state = owner?.GameServices?.StateService;
        const string execution = "execution";
        const string notification = "notification";
        ActionResult result;
        try
        {
            result = bridge.Execute(action);
        }
        catch (Exception ex)
        {
            log.Write($"{action}: ошибка выполнения ({ex.GetType().Name})", true);
            Report(action, execution, ex.Message, ex);
            return;
        }
        if (result.Status == ActionStatus.NoTarget)
        {
            log.Write($"{action}: {result.Subject ?? DonationCatalog.Get(action).Reason}");
            Report(action, execution, nameof(ActionStatus.NoTarget));
        }
        else if (result.Status == ActionStatus.Applied)
        {
            log.Write($"{action}: выполнено");
            _failures.Remove((action, execution));
        }
        else
        {
            log.Write(result.Status == ActionStatus.Partial ? $"{action}: выполнено частично" : $"{action}: {result.Status}", true);
            Report(action, execution, result.Failure ?? result.Status.ToString());
            if (result.Status != ActionStatus.Partial) return;
        }

        try
        {
            if (owner == null || !ReferenceEquals(owner, GameController.Instance) || !ReferenceEquals(state, owner.GameServices?.StateService))
                Report(action, notification, "Settlement changed during execution");
            else if (GameNotifications.Publish(action, result, command.UserName))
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
        if (stage == "notification") log.Write($"{action}: ошибка уведомления", true);
        if (error == null) Plugin.LogWarning($"{action} {stage}: {message}");
        else Plugin.LogError($"{action} {stage}: {error}");
    }
}
