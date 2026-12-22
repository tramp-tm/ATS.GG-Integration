using Eremite.Model;

namespace AtS.GGintegration.Game;

internal enum ActionStatus { NoTarget, Unavailable, Applied, Failed }

internal readonly struct ActionResult
{
    public ActionStatus Status { get; }
    public string? Subject { get; }
    public Good[]? Goods { get; }
    public string? Failure { get; }

    private ActionResult(ActionStatus status, string? subject = null, Good[]? goods = null, string? failure = null)
    {
        Status = status;
        Subject = subject;
        Goods = goods;
        Failure = failure;
    }

    public static ActionResult NoTarget => new(ActionStatus.NoTarget);
    public static ActionResult Unavailable => new(ActionStatus.Unavailable);
    public static ActionResult Applied(string? subject = null) => new(ActionStatus.Applied, subject);
    public static ActionResult Transferred(params Good[] goods) => new(ActionStatus.Applied, goods: goods);
    public static ActionResult Failed(string reason) => new(ActionStatus.Failed, failure: reason);
}
