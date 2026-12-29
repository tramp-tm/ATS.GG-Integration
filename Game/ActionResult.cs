using Eremite;
using Eremite.Model;

namespace AtS.GGintegration.Game;

internal enum ActionStatus { NoTarget, Unavailable, Applied, Partial, Failed }

internal readonly struct ActionResult
{
    public ActionStatus Status { get; }
    public string? Subject { get; }
    public UnityEngine.Sprite? Icon { get; }
    public IBroadcaster? Broadcaster { get; }
    public int? RoadsRemoved { get; }
    public Good[]? Goods { get; }
    public string? Failure { get; }
    public bool HudPending { get; }
    public StrikeReport? Strike { get; }

    private ActionResult(ActionStatus status, string? subject = null, Good[]? goods = null, string? failure = null,
        UnityEngine.Sprite? icon = null, int? roadsRemoved = null, IBroadcaster? broadcaster = null, bool hudPending = false,
        StrikeReport? strike = null)
    {
        Status = status;
        Subject = subject;
        Icon = icon;
        Broadcaster = broadcaster;
        RoadsRemoved = roadsRemoved;
        Goods = goods;
        Failure = failure;
        HudPending = hudPending;
        Strike = strike;
    }

    public static ActionResult NoTarget => new(ActionStatus.NoTarget);
    public static ActionResult StrikeResult(StrikeReport report, UnityEngine.Sprite? icon) =>
        new(ActionStatus.Applied, icon: icon, strike: report);
    public static ActionResult Rejected(string reason) => new(ActionStatus.NoTarget, reason);
    public static ActionResult Unavailable => new(ActionStatus.Unavailable);
    public static ActionResult Applied(string? subject = null, UnityEngine.Sprite? icon = null, IBroadcaster? broadcaster = null) =>
        new(ActionStatus.Applied, subject, icon: icon, broadcaster: broadcaster);
    public static ActionResult RemovedRoads(int count) => new(ActionStatus.Applied, roadsRemoved: count);
    public static ActionResult Transferred(params Good[] goods) => new(ActionStatus.Applied, goods: goods);
    public static ActionResult Failed(string reason) => new(ActionStatus.Failed, failure: reason);
    public static ActionResult PendingHud(string title, UnityEngine.Sprite? icon) =>
        new(ActionStatus.Partial, title, failure: "Temporary effect active; HUD not confirmed", icon: icon, hudPending: true);
    public static ActionResult Partial(string failure, string? subject = null, UnityEngine.Sprite? icon = null,
        IBroadcaster? broadcaster = null, int? roadsRemoved = null, Good[]? goods = null) =>
        new(ActionStatus.Partial, subject, goods, failure, icon, roadsRemoved, broadcaster);
}
