using System;
using System.Linq;
using System.Reflection;
using AtS.GGintegration;
using AtS.GGintegration.ws_client.Handlers;
using Doubles;
using AtS.GGintegration.ws_client;
using Eremite.Controller;
using Websocket.Client;
using System.Threading;

internal static class Program
{
    static int failures;
    static void Check(bool ok, string description)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + description);
        if (!ok) failures++;
    }
    static void Invoke(Plugin plugin, string name, params object[] args) =>
        typeof(Plugin).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
            .Invoke(plugin, args);

    static void Wait(Func<bool> ready, string name)
    {
        if (!SpinWait.SpinUntil(ready, 4000)) throw new TimeoutException(name);
    }

    static void Maintenance(Plugin host, WebsocketClient socket, string pay)
    {
        var update = typeof(Plugin).GetMethod("Update", BindingFlags.NonPublic | BindingFlags.Instance)
            .CreateDelegate<Action>(host);
        var channel = host.Config.Bind("", "ChannelId", "42", "");
        channel.Value = " 42 ";
        for (int i = 0; i < 100; i++) update();
        var logs = host.Logger.Lines;
        int before = logs.Count;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) update();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Console.WriteLine($"MEASURE 1000 idle Update: {bytes} bytes, {logs.Count - before} log lines");
        Check(bytes == 0 && logs.Count == before && socket.Disposals == 0, "idle update on padded channel");

        for (int i = 0; i < 10; i++) socket.Receive("{private-marker");
        socket.Receive("""{"type":"private-marker","data":{}}""");
        socket.Receive("""{"type":"pong"}""");
        var burst = logs.Skip(before).ToArray();
        Console.WriteLine($"MEASURE 10 malformed frames: {burst.Count(s => s.StartsWith("WARN "))} warnings");
        Check(burst.Count(s => s.StartsWith("WARN ")) == 1 &&
            !burst.Any(s => s.Contains("private-marker") || s.StartsWith("INFO ")), "quiet protocol and sanitized warning burst");
        socket.Receive(pay);
        socket.Receive("{private-marker");
        update();
        Check(logs.Skip(before).Count(s => s.StartsWith("WARN ")) == 2, "valid payment resets input warning");
        var price = host.Config.Bind("", "GiftGold", 0, "");
        int awards = GameBridge.Awards;
        price.Value = 17;
        socket.Receive(pay);
        update();
        Check(GameBridge.Awards == awards, "previous price no longer activates the command");
        socket.Receive(pay.Replace("10", "17"));
        update();
        Check(GameBridge.Awards == awards + 1, "live price change reaches game exactly once");
        price.Value = 0;
        socket.Receive(pay.Replace("10", "17"));
        update();
        Check(GameBridge.Awards == awards + 1, "zero price disables action without rebuilding rules");
        price.Value = 10;
        before = logs.Count;
        for (int i = 0; i < 10; i++)
        {
            GameBridge.FailNext = true;
            socket.Receive(pay);
            update();
        }
        var errors = logs.Skip(before).Where(s => s.StartsWith("ERROR ")).ToArray();
        Console.WriteLine($"MEASURE 10 action failures: {errors.Length} errors");
        Check(errors.Length == 1 && errors[0].Contains("GiftGold"), "first repeated action failure keeps stack");
        socket.Receive(pay);
        update();
        GameBridge.FailNext = true;
        socket.Receive(pay);
        update();
        Check(logs.Skip(before).Count(s => s.StartsWith("ERROR ")) == 2 && GameBridge.Awards == awards + 2,
            "successful action resets error reporting");
        awards = GameBridge.Awards;
        for (int i = 0; i < 100; i++) socket.Receive(pay);
        update();
        int first = GameBridge.Awards - awards;
        Console.WriteLine($"MEASURE first frame of 100 payments: {first}");
        Check(first > 0 && first <= 16, "bounded command work per frame");
        for (int i = 0; i < 100; i++) update();
        Check(GameBridge.Awards == awards + 100, "burst processed without loss or duplicate");
        Check(!logs.Any(s => s.Contains("guest") || s.Contains("private-marker")), "no sender or malformed content in logs");
        Check(logs.Count(s => s.StartsWith("INFO ") && s.Contains("is loaded")) == 1, "single activation log");
    }

    static void Sessions()
    {
        const string welcome = """{"type":"welcome","data":{"protocolVersion":1}}""";
        const string joined = """{"type":"success_join","data":{"channel_id":"42"}}""";
        const string chat = """{"type":"message","data":{"channel_id":"42","text":"!test 10"}}""";
        const string pay = """{"type":"payment","data":{"channel_id":"42","amount":"10","message":null,"user_name":"guest"}}""";
        PatchOwner.FailInstall = false;
        var broken = new Plugin();
        broken.Config.Fail = true;
        Invoke(broken, "Awake");
        Check(Plugin.Instance == null && PatchOwner.Calls == 1, "configuration failure before patching");
        var host = new Plugin();
        var channel = host.Config.Bind("", "ChannelId", "42", "");
        var enabled = host.Config.Bind("", "Enable", false, "");
        host.Config.Bind("", "GiftGold", 10, "");
        Invoke(host, "Awake");
        Invoke(host, "Awake");
        var duplicate = new Plugin();
        Invoke(duplicate, "Awake");
        Invoke(duplicate, "OnDestroy");
        Check(Plugin.Instance == host && PatchOwner.Calls == 2 && PatchOwner.Owners.Contains(PluginInfo.PLUGIN_GUID),
            "single active owner after repeated initialization");
        var first = new GameController();
        var second = new GameController();
        void Start(GameController game) => Invoke(null, "HookEveryGameStart", game);
        void Stop(GameController game) => Invoke(null, "HookEveryGameStop", game);
        void Tick() => Invoke(host, "Update");
        Start(first);
        Tick();
        Check(WebsocketClient.Started.IsEmpty && GameBridge.Created == 0, "disabled session stays idle");
        enabled.Value = true;
        channel.Value = " ";
        Tick();
        Check(WebsocketClient.Started.IsEmpty, "invalid channel stays idle");
        channel.Value = "42";
        Tick();
        Start(first);
        Wait(() => WebsocketClient.Started.Count == 1, "first start");
        var ws = WebsocketClient.Started.Single();
        Check(ws.Joins.IsEmpty, "no join before welcome");
        ws.Receive(welcome);
        Wait(() => !ws.Joins.IsEmpty, "join");
        ws.Receive(joined.Replace("42", "43"));
        ws.Receive(pay);
        Tick();
        Check(GameBridge.Awards == 0, "foreign join cannot activate payments");
        ws.Receive(joined);
        ws.Receive(chat);
        ws.Receive(chat.Replace("!test 10", "!test"));
        ws.Receive(welcome);
        ws.Receive(pay);
        ws.Receive("{");
        ws.Receive(null);
        ws.Receive("{}");
        ws.Receive(pay.Replace("42", "43"));
        ws.Receive(pay.Replace("10", "NaN"));
        ws.Receive(pay.Replace("10", "1,0"));
        ws.Receive(pay.Replace("10", "0"));
        ws.Receive(pay);
        Check(GameBridge.Awards == 0, "network does not invoke game actions");
        Tick();
        Check(GameBridge.Awards == 2 && GameBridge.Notifications == 2 && ws.Joins.SequenceEqual(new[] { "42" }),
            "valid payments around bad frames; configured channel only");
        GameBridge.FailNext = true;
        ws.Receive(pay);
        ws.Receive(pay);
        Tick();
        Check(GameBridge.Awards == 3 && GameBridge.Notifications == 3 &&
            host.Logger.Lines.Count(s => s.Contains("award failed") && s.Contains("GiftGold")) == 1,
            "failed action logged once with stack; next action survives");
        ws.Receive(pay);
        WebsocketClient.FailStop = true;
        Stop(first);
        Stop(first);
        Wait(() => ws.Disposals == 1, "first dispose");
        WebsocketClient.FailStop = false;
        Check(!ws.MessageReceived.HasObservers && !ws.DisconnectionHappened.HasObservers,
            "subscriptions released even on stop failure");
        Start(second);
        Stop(first);
        Wait(() => WebsocketClient.Started.Count == 2, "second start");
        var next = WebsocketClient.Started.Last();
        ws.Receive(pay);
        Tick();
        Check(GameBridge.Awards == 3 && next.Disposals == 0, "old queue, callbacks and late stop isolated");
        next.Receive(welcome);
        Wait(() => !next.Joins.IsEmpty, "second join");
        next.Receive(joined);
        next.Receive(pay);
        Tick();
        Check(GameBridge.Awards == 4 && GameBridge.Created == 2, "fresh bridge and subscriptions in second settlement");
        next.Receive(pay);
        enabled.Value = false;
        Tick();
        Wait(() => next.Disposals == 1, "disable");
        Check(GameBridge.Awards == 4, "disable drops pending work");
        enabled.Value = true;
        Tick();
        Wait(() => WebsocketClient.Started.Count == 3, "pending welcome");
        var pending = WebsocketClient.Started.Last();
        PatchOwner.FailRemoval = true;
        Invoke(host, "OnDestroy");
        Wait(() => pending.Disposals == 1, "cancel welcome");
        pending.Receive(welcome);
        Start(first);
        Tick();
        Check(pending.Joins.IsEmpty && WebsocketClient.Started.Count == 3, "failed removal leaves hooks inactive");
        PatchOwner.FailRemoval = false;
        Invoke(host, "OnDestroy");
        Invoke(host, "OnDestroy");
        Check(Plugin.Instance == null && PatchOwner.Owners.SetEquals(new[] { "foreign" }), "retry removes only owned patches");

        var reconnect = new Plugin();
        reconnect.Config.Bind("", "ChannelId", "42", "");
        reconnect.Config.Bind("", "GiftGold", 10, "");
        reconnect.Config.Bind("", "DEBUG", true, "");
        WebsocketClient.FailStart = true;
        Invoke(reconnect, "Awake");
        Start(first);
        Wait(() => WebsocketClient.Started.Count == 4 && WebsocketClient.Started.Last().Disposals == 1, "start failure");
        WebsocketClient.FailStart = false;
        Wait(() => WebsocketClient.Started.Count == 5, "retry");
        var retry = WebsocketClient.Started.Last();
        Check(retry.Joins.IsEmpty && reconnect.Logger.Lines.Count(s => s.Contains("transport start")) == 1,
            "failed attempt logged once and retry awaits own welcome");
        retry.Receive(welcome);
        Wait(() => !retry.Joins.IsEmpty, "join after retry");
        retry.Receive(joined);
        retry.Receive(chat);
        Invoke(reconnect, "Update");
        Check(GameBridge.Awards == 5, "debug command after retry");
        retry.DisconnectionHappened.OnNext(1);
        Wait(() => retry.Disposals == 1 && WebsocketClient.Started.Count == 6, "disconnect retry");
        var recovered = WebsocketClient.Started.Last();
        recovered.Receive(welcome);
        Wait(() => !recovered.Joins.IsEmpty, "rejoin");
        recovered.Receive(joined);
        retry.Receive(pay);
        recovered.Receive(pay);
        Invoke(reconnect, "Update");
        Check(GameBridge.Awards == 6 && !retry.MessageReceived.HasObservers, "rejoin accepts only the new connection");
        Maintenance(reconnect, recovered, pay);
        int total = GameBridge.Awards;
        recovered.Receive(pay);
        first.Destroyed = true;
        Invoke(reconnect, "Update");
        Wait(() => recovered.Disposals == 1, "destroyed controller shutdown");
        Start(first);
        Start(null);
        Check(first == null && !ReferenceEquals(first, null) && GameBridge.Awards == total && GameBridge.Created == 4,
            "destroyed controller drops pending work and cannot restart");
        WebsocketClient.FailSetup = true;
        Start(second);
        Wait(() => reconnect.Logger.Lines.Any(s => s.Contains("transport setup")), "socket setup failure");
        Check(WebsocketClient.FailedClient.Disposals == 1, "socket disposed on configuration failure");
        WebsocketClient.FailSetup = false;
        Invoke(reconnect, "OnDestroy");
    }

    static int Main()
    {
        try
        {
            var plugin = new Plugin();
            PatchOwner.FailInstall = true;
            Invoke(plugin, "Awake");
            Check(PatchOwner.Owners.SetEquals(new[] { "foreign" }) && Plugin.Instance == null,
                "partial patch rollback preserves foreign owner and releases instance");
            Check(plugin.Logger.Lines.Count(s => s.Contains("partial patch")) == 1 &&
                !plugin.Logger.Lines.Any(s => s.Contains("is loaded")), "one failure and no false activation");
            var dispatcher = new MessageDispatcher();
            try { dispatcher.Dispatch("{"); dispatcher.Dispatch("{}"); Check(true, "invalid input isolated"); }
            catch { Check(false, "invalid input isolated"); }
            Sessions();
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        return failures == 0 ? 0 : 1;
    }
}
