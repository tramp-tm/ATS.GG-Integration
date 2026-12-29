#if !MOCK_PAYMENTS
using System;
using System.Linq;
using System.Reflection;
using AtS.GGintegration;
using AtS.GGintegration.Game;
using AtS.GGintegration.GoodGame;
using AtS.GGintegration.ws_client;
using Doubles;
using Eremite.Controller;
using Eremite.Model.Effects;

internal static partial class Program
{
    sealed class FaultVisual(bool fail) : ITemporaryVisual
    {
        public int Refreshes, Disposals;
        public Action DuringRefresh, DuringDispose;
        public void Apply() { }
        public void Restore() { }
        public void Remove() => throw new InvalidOperationException("unexpected undo");
        public void Refresh()
        {
            Refreshes++;
            DuringRefresh?.Invoke();
            if (fail) throw new InvalidOperationException("visual fault");
        }
        public void Dispose()
        {
            Disposals++;
            DuringDispose?.Invoke();
            if (fail) throw new InvalidOperationException("dispose fault");
        }
    }

    static void LifecycleFailures()
    {
        var host = new Plugin();
        var channel = host.Config.Bind("GoodGame", "ChannelId", "42", "");
        var enabled = host.Config.Bind("GoodGame", "Enable", true, "");
        var price = host.Config.Bind("Actions", "GiftGold", 10, "");
        var starts = ChatSocket.Started.Count;
        Invoke(host, "Awake");
        var game = GameController.Instance = new GameController();
        Invoke(null, "RegisterTemporaryEffects", game.GameServices);
        Invoke(null, "HookEveryGameStart", game);
        var models = game.GameServices.GameModelService.dynamicEffects;
        var session = models.Values.OfType<TemporaryEffectModel>().First().Session;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var visuals = new[] { new FaultVisual(true), new FaultVisual(false), new FaultVisual(true) };
        for (int i = 0; i < visuals.Length; i++)
        {
            var visual = visuals[i];
            var def = new TemporaryEffectDefinition("Fault" + i, 1, 10, EffectContextType.None,
                (_, _) => TargetAvailability.Ready, (_, _) => visual);
            typeof(TemporaryEffects).GetMethod("Bind", flags).Invoke(session, new object[] { def, i, null });
        }
        void Callback(string name)
        {
            try { Invoke(host, name); }
            catch (TargetInvocationException e) { Check(false, name + " leaked " + e.InnerException.Message); }
        }
        Wait(() => ChatSocket.Started.Count == starts + 1, "fault session");
        var first = ChatSocket.Started.Last();
        enabled.Value = false;
        Callback("Update");
        Check(System.Threading.SpinWait.SpinUntil(() => first.Disposals == 1, 1000) && visuals.All(v => v.Refreshes == 1),
            "visual failure permits disable and later visuals");
        enabled.Value = true;
        channel.Value = "43";
        Callback("Update");
        Wait(() => ChatSocket.Started.Count == starts + 2, "enable after fault");
        var second = ChatSocket.Started.Last();
        channel.Value = "42";
        Callback("Update");
        Wait(() => second.Disposals == 1 && ChatSocket.Started.Count == starts + 3, "channel after fault");
        var socket = ChatSocket.Started.Last();
        socket.Receive("""{"type":"welcome","data":{"protocolVersion":2}}""");
        socket.Receive("""{"type":"success_join","data":{"channel_id":"42"}}""");
        const string pay = """{"type":"payment","data":{"channel_id":"42","amount":"10","userName":"guest"}}""";
        var awards = GameBridge.Awards;
        socket.Receive(pay);
        Callback("Update");
        Callback("Update");
        Check(GameBridge.Awards == awards + 1, "refresh fault does not block or replay payment");
        var client = (DonatClient)typeof(Plugin).GetField("_client", flags).GetValue(host);
        socket.Receive(pay);
        int refreshed = visuals[1].Refreshes;
        visuals[0].DuringRefresh = () => GameController.Instance = new GameController();
        Callback("Update");
        Check(visuals[1].Refreshes == refreshed && client.Pending == 0 && GameBridge.Awards == awards + 1,
            "owner change during failed refresh stops visuals and drops old queue");
        visuals[0].DuringRefresh = null;
        GameController.Instance = game;
        Callback("Update");
        Wait(() => ChatSocket.Started.Count == starts + 4, "resume previous owner");
        socket = ChatSocket.Started.Last();
        socket.Receive("""{"type":"welcome","data":{"protocolVersion":2}}""");
        socket.Receive("""{"type":"success_join","data":{"channel_id":"42"}}""");
        socket.Receive(pay);
        client = (DonatClient)typeof(Plugin).GetField("_client", flags).GetValue(host);
        var damaged = models.Values.OfType<TemporaryEffectModel>().First();
        damaged.ImpactModel.FailDestroy = true;
        Check(client.Pending == 1 && channel.Subscribed && price.Subscribed, "pending before teardown");
        visuals[0].DuringDispose = () => Check(client.Pending == 0, "queue closed before visual teardown");
        Callback("OnDestroy");
        Check(Plugin.Instance == null && !channel.Subscribed && damaged.DestroyCount == 1 && damaged.Session == null,
            "child destruction failure does not block parent or require a second destroy");
        Callback("OnDestroy");
        Check(visuals.All(v => v.Disposals == 1) && !session.Bindings.Any() && models.Count == 0,
            "first and last dispose faults do not strand bindings or models");
        Check(!enabled.Subscribed && !channel.Subscribed && !price.Subscribed && Plugin.Instance == null &&
            PatchOwner.Owners.SetEquals(new[] { "foreign" }) && GameBridge.Awards == awards + 1 &&
            System.Threading.SpinWait.SpinUntil(() => socket.Disposals == 1, 1000), "independent teardown after faults");
        Check(host.Logger.Lines.Count(s => s.Contains("dispose fault")) == 2 &&
            host.Logger.Lines.Count(s => s.Contains("visual fault")) == 2 &&
            host.Logger.Lines.Any(s => s.Contains("destroy fault")), "lifecycle errors visible without per-frame spam");
    }
}
#endif
