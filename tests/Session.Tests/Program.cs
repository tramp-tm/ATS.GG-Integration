using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AtS.GGintegration;
using AtS.GGintegration.Game;
using AtS.GGintegration.GoodGame.Protocol;
using AtS.GGintegration.Interaction;
using Doubles;
using NativeEffects = Eremite.Model.Effects;
using AtS.GGintegration.ws_client;
using Eremite.Controller;
using WebsocketClient = AtS.GGintegration.GoodGame.ChatSocket;
using System.Threading;

internal static partial class Program
{
    static int failures;
    static int checks;
    static void Check(bool ok, string description)
    {
        checks++;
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
        var channel = host.Config.Bind("GoodGame", "ChannelId", "42", "");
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
        var price = host.Config.Bind("Actions", "GiftGold", 0, "");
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
        Check(GameBridge.Awards == awards + 1, "zero price disables action without reconnecting");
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

    static void Configuration()
    {
        var config = new BepInEx.Configuration.ConfigFile();
        var channel = config.Bind("GoodGame", "ChannelId", " 42 ", "");
        var debug = config.Bind("GoodGame", "DEBUG", false, "");
        using var settings = new PluginConfig(config, warning =>
        {
            if (warning.Contains("GiftFood")) debug.Value = true;
        });
        var actions = config.Entries.Keys.Where(k => k.StartsWith("Actions/")).ToArray();
        Check(string.Join(" ", actions.Select(k => k.Substring(8))) ==
            "GiftGold GiftGoods GiftGoodGoods GiftFuel StealFuel StealGoods StealFood StealAllFood GiftFood DestroyRoads DestroyBuilding TraderArrival NewVillager ExpelVillager BloodFlower UpQueen DownQueen RandomOre SmallCache Riot WanderingTrader Contraband RandomCornerstone Giants RandomBuff RandomDebuff RandomMixed Strike",
            "stable payment priority including random actions");
        Check(actions.ToHashSet().SetEquals(Enum.GetNames<GameAction>().Select(name => "Actions/" + name)),
            "all actions registered");
        Check(actions.SequenceEqual(DonationCatalog.All.Select(item => "Actions/" + item.Key)) &&
            DonationCatalog.All.All(item => config.Descriptions["Actions/" + item.Key] == item.Description),
            "config uses catalog order and descriptions");
        Check(actions.All(key => config.Entries[key] is BepInEx.Configuration.ConfigEntry<int> { Value: 0 } &&
            config.Descriptions[key].Contains("0 = disabled") && !config.Descriptions[key].Contains("Priority")),
            "all actions start disabled and describe the price without priority numbers");
        Check(settings.Channel == "42", "numeric channel trimmed at startup");
        var giants = config.Bind("Actions", "Giants", 0, "");
        var buff = config.Bind("Actions", "RandomBuff", 0, "");
        var debuff = config.Bind("Actions", "RandomDebuff", 0, "");
        var mixed = config.Bind("Actions", "RandomMixed", 0, "");
        string Winner() => settings.Snapshot.Rules.Match(new("42", 67, 1, null, null))?.Action.ToString();
        giants.Value = buff.Value = debuff.Value = mixed.Value = 67;
        Check(Winner() == "Giants", "old prices take priority");
        giants.Value = 0;
        Check(Winner() == "RandomBuff", "buff precedes debuff");
        buff.Value = 0;
        Check(Winner() == "RandomDebuff", "debuff precedes mixed");
        debuff.Value = 0;
        Check(Winner() == "RandomMixed", "mixed has its own price route");
        mixed.Value = 0;
        Check(Winner() == null, "zero disables mixed");
        var strike = config.Bind("Actions", "Strike", 0, "");
        strike.Value = 67;
        Check(Winner() == "Strike", "strike direct price route");
        mixed.Value = 67;
        Check(Winner() == "RandomMixed", "strike does not displace existing prices");
        strike.Value = mixed.Value = 0;
        Check(Winner() == null, "zero disables strike");
        config.Bind("Actions", "GiftGold", 0, "").Value = 10;
        config.Bind("Actions", "GiftFood", 0, "").Value = 10;
        Check(settings.Snapshot.Debug && settings.Snapshot.Rules.Match(new("42", 10, 1, null, null))?.Action == GameAction.GiftGold,
            "price conflict warning cannot overwrite a nested debug update");
        channel.Value = "r128";
        Check(settings.Channel == null, "forum chat rejected");
        channel.Value = "cup:642ab9c7cddb590015abe39f.298fcf07-e5a5-45b9-b325-5cb81eb8f625";
        Check(settings.Channel == null, "tournament chat rejected");
    }

    static void RequestDiagnostic(Plugin plugin, TemporaryProbe probe) =>
        ((TemporaryRegistration)typeof(Plugin).GetField("_activeEffects", BindingFlags.NonPublic | BindingFlags.Instance)
            .GetValue(plugin)).RequestProbe(probe);

    static string Draw(Plugin plugin, UnityEngine.EventType type = UnityEngine.EventType.Repaint,
        UnityEngine.KeyCode key = UnityEngine.KeyCode.F8, string click = null)
    {
        UnityEngine.Event.current = new() { type = type, keyCode = key };
        UnityEngine.GUI.Lines.Clear();
        UnityEngine.GUI.Click = click;
        UnityEngine.GUI.Buttons.Clear();
        Invoke(plugin, "OnGUI");
        return string.Join("\n", UnityEngine.GUI.Lines);
    }

    static void Sessions()
    {
        const string welcome = """{"type":"welcome","data":{"protocolVersion":2}}""";
        const string joined = """{"type":"success_join","data":{"channel_id":"42"}}""";
        const string chat = """{"type":"message","data":{"channel_id":"42","user_id":8,"user_name":"guest","message_id":55,"text":"!donate 10"}}""";
        const string pay = """{"type":"payment","data":{"channel_id":"42","amount":"10","message":null,"userName":"guest"}}""";
        PatchOwner.FailInstall = false;
        var broken = new Plugin();
        broken.Config.Fail = true;
        Invoke(broken, "Awake");
        Check(Plugin.Instance == null && PatchOwner.Calls == 1, "configuration failure before patching");
        var host = new Plugin();
        var channel = host.Config.Bind("GoodGame", "ChannelId", "42", "");
        var enabled = host.Config.Bind("GoodGame", "Enable", false, "");
        host.Config.Bind("Actions", "GiftGold", 10, "");
        host.Config.Bind(PluginInfo.PLUGIN_NAME, "DEBUG", true, "");
        Invoke(host, "Awake");
        Invoke(host, "Awake");
        var duplicate = new Plugin();
        Invoke(duplicate, "Awake");
        Invoke(duplicate, "OnDestroy");
        Check(Plugin.Instance == host && PatchOwner.Calls == 2 && PatchOwner.Owners.Contains(PluginInfo.PLUGIN_GUID),
            "single active owner after repeated initialization");
        var popup = new Eremite.View.HUD.RewardPickPopup { State = true };
        void Rebuild()
        {
            foreach (var name in new[] { "RestoreCornerstoneControls", "LimitCornerstoneControls" })
                Invoke(null, name, popup);
        }
        Rebuild();
        Rebuild();
        Check(!popup.skipButton.activeSelf && !popup.rerollButton.activeSelf && !popup.extendSlot.activeSelf && popup.closeButton.activeSelf,
            "donated stone stays accept-only on reopen with close available");
        popup.State = false;
        Rebuild();
        Check(popup.skipButton.activeSelf && popup.rerollButton.activeSelf && popup.extendSlot.activeSelf,
            "ordinary offer in same popup regains controls");
        popup.extendSlot.SetActive(false);
        popup.State = true;
        Rebuild();
        popup.State = false;
        Rebuild();
        Check(!popup.extendSlot.activeSelf, "do not enable an unavailable native extension");
        var first = new GameController();
        var second = new GameController();
        void Start(GameController game)
        {
            GameController.Instance = game;
            Invoke(null, "HookEveryGameStart", game);
        }
        void Stop(GameController game) => Invoke(null, "HookEveryGameStop", game);
        void Tick() => Invoke(host, "Update");
        Start(first);
        Tick();
        Check(WebsocketClient.Started.IsEmpty && GameBridge.Created == 0, "disabled session stays idle");
        Check(Draw(host) == "" && Draw(host, UnityEngine.EventType.KeyDown).Contains("Выключено"), "panel opens by F8 even when disabled");
        Check(Draw(host, UnityEngine.EventType.KeyDown) != "", "key repeat does not toggle panel");
        Draw(host, UnityEngine.EventType.KeyUp);
        enabled.Value = true;
        channel.Value = " ";
        Tick();
        Check(WebsocketClient.Started.IsEmpty, "invalid channel stays idle");
        foreach (var invalid in new[] { "https://goodgame.ru/channel/name", "4 2", "rX", "cup:", "-5" })
        {
            int before = host.Logger.Lines.Count;
            channel.Value = invalid;
            Tick();
            Tick();
            Check(host.Logger.Lines.Skip(before).Count(s => s.Contains("ChannelId")) == 1 &&
                WebsocketClient.Started.IsEmpty, "invalid channel warns once without connecting: " + invalid);
        }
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
        Check(!Draw(host).Contains("Онлайн"), "panel waits for matching join");
        ws.Receive(joined);
        var online = Draw(host);
        Check(online.Contains("Онлайн") && online.Contains("Вход на канал 42") && online.Contains("Соединение установлено"), "panel tracks handshake");
        ws.Receive(pay.Replace("10", "777").Replace("null", "\"<b>test</b>\""));
        var unmatched = Draw(host);
        Check(unmatched.Contains("777") && unmatched.Contains("нет действия") && unmatched.Contains("test") && !unmatched.Contains("<b>"), "unmatched donation and safe comment");
        var keywords = host.Config.Bind("GoodGame", "InteractionKeywords", "", "");
        keywords.Value = " буря, !ats , ,";
        ws.Receive(pay);
        ws.Receive(pay.Replace("null", "\"буряков\""));
        ws.Receive(pay.Replace("null", "\"супербуря\""));
        Tick();
        Check(GameBridge.Awards == 0 && Draw(host).Contains("нет ключевого слова"),
            "payments without a whole keyword stay in the log only");
        var privateComment = "viewer-only-marker " + new string('x', 130) + " Привет, БУРЯ! буря";
        ws.Receive(pay.Replace("null", $"\"{privateComment}\""));
        var panelPreview = Draw(host);
        Check(panelPreview.Contains("viewer-only-marker") && !panelPreview.Contains("БУРЯ!"), "panel: keyword beyond preview stays hidden");
        ws.Receive(pay.Replace("10", "777").Replace("null", "\"буря\""));
        keywords.Value = "";
        ws.Receive(chat);
        ws.Receive(chat.Replace("!donate 10", "!donate"));
        ws.Receive(welcome);
        ws.Receive("{");
        ws.Receive("");
        ws.Receive("{}");
        ws.Receive(pay.Replace("42", "43"));
        ws.Receive(pay.Replace("10", "NaN"));
        ws.Receive(pay.Replace("10", "1,0"));
        ws.Receive(pay.Replace("10", "0"));
        ws.Receive(pay);
        Check(GameBridge.Awards == 0, "network does not invoke game actions");
        Tick();
        Check(GameBridge.Awards == 2 && GameBridge.Notifications == 2 && ws.Joins.SequenceEqual(new[] { "42" }),
            "keyword and price required once per payment; clearing keywords restores price-only matching");
        Check(!host.Logger.Lines.Any(s => s.Contains("viewer-only-marker") || s.Contains("БУРЯ!")),
            "panel: neither preview nor full comment reaches persistent logger");
        GameBridge.FailNext = true;
        ws.Receive(pay);
        ws.Receive(pay);
        Tick();
        Check(GameBridge.Awards == 3 && GameBridge.Notifications == 3 &&
            host.Logger.Lines.Count(s => s.Contains("award failed") && s.Contains("GiftGold")) == 1,
            "failed action logged once with stack; next action survives");
        var time = (Eremite.Services.TimeScaleService)first.GameServices.TimeScaleService;
        time.Locked = true;
        time.Paused = true;
        ws.Receive(pay);
        Tick();
        Check(GameBridge.Awards == 3, "locked settlement holds pending payment until exit");
        var locked = Draw(host);
        Check(locked.Contains("Очередь: 1") && locked.Contains("заблокировано") && locked.Contains("GiftGold") && locked.Contains("guest"), "panel shows pending work under lock");
        WebsocketClient.FailStop = true;
        Stop(first);
        Stop(first);
        time.Locked = false;
        time.Paused = false;
        Wait(() => ws.Disposals == 1, "first dispose");
        WebsocketClient.FailStop = false;
        Check(ws.PendingReads == 0, "read completed even on stop failure");
        Start(second);
        Stop(first);
        Wait(() => WebsocketClient.Started.Count == 2, "second start");
        var next = WebsocketClient.Started.Last();
        ws.Receive(pay);
        Tick();
        Check(GameBridge.Awards == 3 && next.Disposals == 0, "old queue, callbacks and late stop isolated");
        Check(!Draw(host, UnityEngine.EventType.KeyDown).Contains("guest"), "panel does not transfer donations to next settlement");
        Draw(host, UnityEngine.EventType.KeyUp);
        Check(Draw(host, UnityEngine.EventType.KeyDown) == "", "F8 closes panel");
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
        reconnect.Config.Bind("GoodGame", "ChannelId", "42", "");
        reconnect.Config.Bind("Actions", "GiftGold", 10, "");
        reconnect.Config.Bind("GoodGame", "DEBUG", true, "");
        WebsocketClient.FailStart = true;
        Invoke(reconnect, "Awake");
        Start(first);
        Wait(() => WebsocketClient.Started.Count == 4 && WebsocketClient.Started.Last().Disposals == 1, "start failure");
        Wait(() => Draw(reconnect, UnityEngine.EventType.KeyDown).Contains("Повтор через"), "panel retry countdown");
        Draw(reconnect, UnityEngine.EventType.KeyUp);
        WebsocketClient.FailStart = false;
        Wait(() => WebsocketClient.Started.Count == 5, "retry");
        var retry = WebsocketClient.Started.Last();
        Check(retry.Joins.IsEmpty && reconnect.Logger.Lines.Count(s => s.Contains("Connecting: IOException")) == 1,
            "failed attempt logged once and retry awaits own welcome");
        retry.Receive(welcome);
        Wait(() => !retry.Joins.IsEmpty, "join after retry");
        retry.Receive(joined);
        retry.Receive(chat);
        Invoke(reconnect, "Update");
        Check(GameBridge.Awards == 5, "debug command after retry");
        Check(Draw(reconnect).Contains("GiftGold: выполнено"), "panel includes debug donation outcome");
        Check(GameBridge.LastNews == "guest передал янтарь" && GameBridge.LastTooltip == "1 amber", "gift details without viewer");
        time.Paused = true;
        time.Locked = true;
        retry.Receive(chat);
        Invoke(reconnect, "Update");
        Check(GameBridge.Awards == 5, "debug waits under menu lock at zero speed");
        retry.Disconnect();
        Wait(() => retry.Disposals == 1 && WebsocketClient.Started.Count == 6, "disconnect retry");
        var recovered = WebsocketClient.Started.Last();
        recovered.Receive(welcome);
        Wait(() => !recovered.Joins.IsEmpty, "rejoin");
        recovered.Receive(joined);
        retry.Receive(pay);
        recovered.Receive(pay);
        Invoke(reconnect, "Update");
        Check(GameBridge.Awards == 5 && retry.PendingReads == 0, "reconnect while paused does not drain");
        time.Locked = true;
        time.Paused = false;
        Invoke(reconnect, "Update");
        Check(GameBridge.Awards == 5, "time lock blocks even with nonzero speed");
        time.Paused = true;
        time.Locked = false;
        first.GameServices.TimeScaleService = null;
        Invoke(reconnect, "Update");
        Check(GameBridge.Awards == 5, "missing time service defers commands");
        first.GameServices.TimeScaleService = time;
        GameBridge.AfterAward = () => time.Locked = true;
        Invoke(reconnect, "Update");
        GameBridge.AfterAward = null;
        Check(GameBridge.Awards == 6 && time.Paused && time.Locked, "menu closes to zero speed; new lock stops the same frame");
        time.Locked = false;
        Invoke(reconnect, "Update");
        Check(GameBridge.Awards == 7 && time.Paused, "unlocked zero speed processes amber without resuming time");
        time.Paused = false;
        Invoke(reconnect, "Update");
        Check(GameBridge.Awards == 7, "resume keeps pre-disconnect debug and post-rejoin payment exactly once");
        Maintenance(reconnect, recovered, pay);
        var filter = reconnect.Config.Bind("GoodGame", "InteractionKeywords", "", "");
        var beforeFilter = GameBridge.Awards;
        filter.Value = " буря, !ats , ,";
        recovered.Receive(chat);
        recovered.Receive(chat.Replace("!donate 10", "!donate 10.99 !ATS подарок"));
        filter.Value = "новое";
        recovered.Receive(pay.Replace("null", "\"буря\""));
        Invoke(reconnect, "Update");
        Check(GameBridge.Awards == beforeFilter + 1, "debug uses comment keyword at admission and live edits affect only future payments");
        filter.Value = "";
        var beforeFraction = GameBridge.Awards;
        recovered.Receive(pay.Replace("10", "10.99"));
        Invoke(reconnect, "Update");
        Check(GameBridge.Awards == beforeFraction + 1, "v2 payment reaches existing controller without rounding up");
        recovered.Receive(chat.Replace("message_id", "missing"));
        recovered.Receive(chat.Replace("!donate", "!other"));
        Invoke(reconnect, "Update");
        Check(GameBridge.Awards == beforeFraction + 1, "invalid v2 chat and unrelated commands cannot trigger an action");
        recovered.Receive(pay);
        var gold = reconnect.Config.Bind("Actions", "GiftGold", 0, "");
        gold.Value = 20;
        Invoke(reconnect, "Update");
        Check(GameBridge.Awards == beforeFraction + 2, "queued command keeps the action selected at admission");
        gold.Value = 10;
        var debug = reconnect.Config.Bind("GoodGame", "DEBUG", false, "");
        debug.Value = false;
        recovered.Receive(chat);
        debug.Value = true;
        Invoke(reconnect, "Update");
        Check(GameBridge.Awards == beforeFraction + 2, "enabling debug cannot revive discarded messages");
        var destroy = reconnect.Config.Bind("Actions", "DestroyBuilding", 0, "");
        destroy.Value = 10;
        Check(reconnect.Logger.Lines.Any(s => s.StartsWith("WARN ") && s.Contains("GiftGold") && s.Contains("DestroyBuilding") && s.Contains("10")), "price conflict identifies both actions");
        GameBridge.FailNext = true;
        recovered.Receive(pay);
        Invoke(reconnect, "Update");
        Check(!GameBridge.FailNext && GameBridge.Destroyed.Count == 0, "failed first action does not fall through");
        destroy.Value = 50;
        recovered.Receive(chat.Replace("10", "50.99 ignored"));
        destroy.Value = 300;
        recovered.Receive(pay.Replace("10", "300"));
        Invoke(reconnect, "Update");
        Check(GameBridge.Destroyed.SequenceEqual(new[] { 1, 1 }), "debug and payment destroy one building regardless of price");
        var beforeBurst = GameBridge.Awards;
        for (int i = 0; i < 16; i++) recovered.Receive(chat.Replace("10", "unmatched"));
        for (int i = 0; i < 15; i++) recovered.Receive(pay);
        recovered.Receive(chat.Replace("10", "300"));
        recovered.Receive(pay);
        debug.Value = false;
        Invoke(reconnect, "Update");
        Check(GameBridge.Awards == beforeBurst + 15 && GameBridge.Destroyed.Count == 3,
            "one FIFO budget for both sources; invalid chat costs no slots");
        Invoke(reconnect, "Update");
        Check(GameBridge.Awards == beforeBurst + 16, "later payment waits behind admitted debug command");
        time.Paused = true;
        recovered.Receive(pay);
        recovered.Receive(pay.Replace("10", "300"));
        recovered.Receive(pay);
        Invoke(reconnect, "Update");
        Check(GameBridge.Awards == beforeBurst + 18 && GameBridge.Destroyed.Count == 4,
            "zero speed processes demolition and both surrounding gifts in the same frame");
        time.Paused = false;
        Invoke(reconnect, "Update");
        Check(GameBridge.Awards == beforeBurst + 18 && GameBridge.Destroyed.Count == 4,
            "resume never replays zero speed actions");
        reconnect.Config.Bind("Actions", "StealFood", 0, "").Value = 30;
        reconnect.Config.Bind("Actions", "StealAllFood", 0, "").Value = 31;
        time.Paused = true;
        time.Locked = true;
        recovered.Receive(pay.Replace("10", "30"));
        recovered.Receive(pay.Replace("10", "31"));
        Invoke(reconnect, "Update");
        Check(GameBridge.Thefts.Count == 0, "time lock blocks both theft actions");
        Invoke(reconnect, "Update");
        Check(GameBridge.Thefts.Count == 0, "continued lock preserves pending commands");
        time.Locked = false;
        Invoke(reconnect, "Update");
        Check(GameBridge.Thefts.SequenceEqual(new[] { GameAction.StealFood, GameAction.StealAllFood }),
            "both theft actions execute at unlocked zero speed without opt-in");
        reconnect.Config.Bind("Actions", "BloodFlower", 0, "").Value = 60;
        time.Locked = true;
        for (int i = 0; i < 5; i++) recovered.Receive(pay.Replace("10", "60"));
        Invoke(reconnect, "Update");
        Check(SpawnActions.Flowers == 0, "time lock defers flower spawns");
        time.Locked = false;
        Invoke(reconnect, "Update");
        Check(SpawnActions.Flowers == 5 && GameBridge.LastNews == "guest вырастил багряный цветок" &&
            GameBridge.LastTooltip == "Багряный цветок (дубль)", "one flower per payment at zero speed without a cap");
        reconnect.Config.Bind("Actions", "RandomOre", 0, "").Value = 61;
        recovered.Receive(pay.Replace("10", "61"));
        Invoke(reconnect, "Update");
        Check(GameBridge.LastNews == "guest выкопал шахту" && GameBridge.LastTooltip == "Залежи (1): Уголь",
            "configured ore payment at zero speed");
        reconnect.Config.Bind("Actions", "WanderingTrader", 0, "").Value = 63;
        recovered.Receive(pay.Replace("10", "63"));
        Invoke(reconnect, "Update");
        Check(GameBridge.LastNews == "guest привёл бродячего торговца" && GameBridge.LastTooltip == "Шаман",
            "configured wandering trader payment at zero speed");
        reconnect.Config.Bind("Actions", "Contraband", 0, "").Value = 64;
        recovered.Receive(pay.Replace("10", "64"));
        Invoke(reconnect, "Update");
        Check(GameBridge.LastNews == "guest доставил контрабанду" && GameBridge.LastTooltip == "Выберите один из доступных чертежей.",
            "configured Contraband payment grants a blueprint choice");
        reconnect.Config.Bind("Actions", "RandomCornerstone", 0, "").Value = 65;
        recovered.Receive(pay.Replace("10", "65"));
        Invoke(reconnect, "Update");
        Check(GameBridge.LastNews == "guest принёс краеугольный камень" && GameBridge.LastTooltip == "Сети",
            "configured RandomCornerstone payment offers one named stone");
        reconnect.Config.Bind("Actions", "SmallCache", 0, "").Value = 62;
        recovered.Receive(pay.Replace("10", "62"));
        Invoke(reconnect, "Update");
        Check(GameBridge.LastNews == "guest нашел клад" && GameBridge.LastTooltip == "Малый позабытый тайник",
            "configured cache payment at zero speed");
        reconnect.Config.Bind("Actions", "Riot", 0, "").Value = 42;
        time.Locked = true;
        recovered.Receive(pay.Replace("10", "42"));
        Invoke(reconnect, "Update");
        Check(GameBridge.LastNews == "guest нашел клад", "time lock defers riot");
        time.Locked = false;
        Invoke(reconnect, "Update");
        Check(GameBridge.LastNews == "guest устроил бунт" && GameBridge.LastTooltip == "Освобождено рабочих мест: 2",
            "configured riot payment at zero speed");
        reconnect.Config.Bind("Actions", "UpQueen", 0, "").Value = 70;
        reconnect.Config.Bind("Actions", "DownQueen", 0, "").Value = 71;
        time.Locked = true;
        recovered.Receive(pay.Replace("10", "70.99"));
        recovered.Receive(pay.Replace("10", "71"));
        Invoke(reconnect, "Update");
        Check(QueenActions.Changes.Count == 0, "time lock defers impatience changes");
        time.Locked = false;
        Invoke(reconnect, "Update");
        Check(QueenActions.Changes.SequenceEqual(new[] { 1, -1 }) && GameBridge.LastNews == "guest успокоил Королеву",
            "configured impatience payments run in order at zero speed");
        reconnect.Config.Bind("Actions", "TraderArrival", 0, "").Value = 32;
        GameBridge.NoTarget = true;
        int beforeTrader = GameBridge.Notifications;
        recovered.Receive(pay.Replace("10", "32"));
        Invoke(reconnect, "Update");
        Check(GameBridge.Notifications == beforeTrader + 1 && GameBridge.LastNews == "guest попытался призвать торговца" &&
            GameBridge.LastTooltip == "Основной торговец уже назначен или находится в поселении.",
            "trader already present is announced immediately at zero speed");
        time.Paused = false;
        Invoke(reconnect, "Update");
        Check(GameBridge.Notifications == beforeTrader + 1, "resume does not duplicate trader notification");
        var notifications = GameBridge.Notifications;
        recovered.Receive(pay);
        recovered.Receive(pay);
        Invoke(reconnect, "Update");
        GameBridge.NoTarget = false;
        Check(GameBridge.Notifications == notifications + 2 && GameBridge.LastTooltip == "Янтарь недоступен." &&
            GameBridge.Awards == beforeBurst + 18 &&
            reconnect.Logger.Lines.Count(s => s.Contains("GiftGold execution: NoTarget")) == 1,
            "no target informs player for each attempt, logs once, never compensates");
        GameBridge.FailNews = true;
        recovered.Receive(pay);
        Invoke(reconnect, "Update");
        GameBridge.FailNews = false;
        Invoke(reconnect, "Update");
        Check(GameBridge.Awards == beforeBurst + 19 && reconnect.Logger.Lines.Any(s =>
            s.Contains("notification") && s.Contains("GiftGold") && s.Contains("news failed")),
            "notification failure is distinct and never replays an applied award");
        GameBridge.FailAfterRemoval = true;
        int removed = GameBridge.Destroyed.Count;
        notifications = GameBridge.Notifications;
        recovered.Receive(pay.Replace("10", "300"));
        recovered.Receive(pay);
        Invoke(reconnect, "Update");
        GameBridge.FailAfterRemoval = false;
        Invoke(reconnect, "Update");
        Check(GameBridge.Destroyed.Count == removed + 1 && GameBridge.Notifications == notifications + 2 &&
            GameBridge.Awards == beforeBurst + 20 && reconnect.Logger.Lines.Any(s =>
                s.Contains("DestroyBuilding execution: ruin creation failed")),
            "partial failure logged and published without replay; next payment still runs");
        int total = GameBridge.Awards;
        recovered.Receive(pay);
        recovered.Receive(pay);
        GameBridge.AfterAward = () => GameController.Instance = second;
        notifications = GameBridge.Notifications;
        Invoke(reconnect, "Update");
        GameBridge.AfterAward = null;
        Check(GameBridge.Notifications == notifications, "no news crosses a settlement change during execution");
        Check(GameBridge.Awards == total + 1, "settlement identity rechecked between commands");
        total = GameBridge.Awards;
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
        Wait(() => WebsocketClient.FailedClient?.Disposals == 1, "socket setup failure");
        Check(WebsocketClient.FailedClient.Disposals == 1, "socket disposed on configuration failure");
        WebsocketClient.FailSetup = false;
        int starts = WebsocketClient.Started.Count;
        Start(new GameController());
        Wait(() => WebsocketClient.Started.Count == starts + 1, "session before quit");
        var quitting = WebsocketClient.Started.Last();
        quitting.Receive(welcome);
        Wait(() => !quitting.Joins.IsEmpty, "join before quit");
        quitting.Receive(joined);
        quitting.Receive(pay);
        int lines = reconnect.Logger.Lines.Count;
        Invoke(reconnect, "OnApplicationQuit");
        Check(SpinWait.SpinUntil(() => quitting.Disposals == 1, 1000) && quitting.PendingReads == 0,
            "quit stops connected socket before destruction");
        Invoke(reconnect, "Update");
        Start(second);
        Invoke(reconnect, "Update");
        Invoke(reconnect, "OnDestroy");
        Check(quitting.Disposals == 1 && WebsocketClient.Started.Count == starts + 1 &&
            GameBridge.Awards == total && Plugin.Instance == null &&
            !reconnect.Logger.Lines.Skip(lines).Any(s => s.Contains("retry in")),
            "quit discards pending work, prevents restart and allows destroy cleanup without retry");
    }

    static void PanelSession()
    {
        var journal = new SessionLog("42");
        string Preview(string sender, string comment)
        {
            journal.Donation(new("42", 10, null, sender, comment), "ok");
            return journal.Read().Lines[0].Split("Донат 10 · ").Last();
        }
        var nick = new string('x', 34);
        var body = new string('y', 118);
        Check(Preview(nick + "😀", body + "е́") == nick + "😀 → ok · " + body + "е́", "preview: exact UTF-16 limits");
        Check(Preview(nick + "😀!", body + "е́!") == nick + "… → ok · " + body + "…", "preview: reserve ellipsis before complete text elements");
        var longElement = "а" + new string((char)0x301, 150);
        Check(Preview(longElement, longElement) == "… → ok · …", "preview: oversized first element");
        var spaces = new string(' ', 150);
        Check(Preview(spaces + "<A>", spaces + "<b>\r\nX\t!") == "‹A› → ok · ‹b›  X !", "preview: trim before shortening and neutralize markup");
        var snapshot = journal.Read().Lines;
        for (int i = 0; i < 150; i++) journal.Write($"entry {i}");
        var lines = journal.Read().Lines;
        Check(snapshot.Length == 4 && snapshot[0].Contains("‹A›") && ReferenceEquals(lines, journal.Read().Lines), "preview: burst preserves previous snapshot and caches new one");
        Check(lines.Length == 100 && lines[0].EndsWith("entry 149") && lines.Last().EndsWith("entry 50"), "session log is bounded and newest first");
        journal.Close();
        journal.Write("late", true);
        Check(journal.Read().Lines[0].Contains("отключён") && journal.Read().Error == "", "closed log ignores late writes");
        journal.Clear();
        Check(journal.Read().Lines.Length == 0, "clear removes journal entries");
        var plugin = new Plugin();
        plugin.Config.Bind("GoodGame", "ChannelId", "42", "");
        plugin.Config.Bind("Actions", "GiftGold", 10, "");
        plugin.Config.Bind("Actions", "GiftFood", 10, "");
        Invoke(plugin, "Awake");
        var game = new GameController();
        GameController.Instance = game;
        int started = WebsocketClient.Started.Count;
        Invoke(null, "RegisterTemporaryEffects", game.GameServices);
        Invoke(null, "HookEveryGameStart", game);
        var binding = (TemporaryEffectModel)game.GameServices.GameModelService.LastRegistered;
        var originalSession = binding.Session;
        Wait(() => WebsocketClient.Started.Count > started, "panel session");
        var socket = WebsocketClient.Started.Last();
        socket.Receive("""{"type":"welcome","data":{"protocolVersion":2}}""");
        socket.Receive("""{"type":"success_join","data":{"channel_id":"42"}}""");
        socket.Receive("""{"type":"payment","data":{"channel_id":"42","amount":"10"}}""");
        Draw(plugin, UnityEngine.EventType.KeyDown);
        var tint = UnityEngine.GUI.color;
        var prices = Draw(plugin, click: "Действия");
        Check(UnityEngine.GUI.backdrop is { r: < .2f, g: < .2f, b: < .2f, a: >= .95f } && UnityEngine.GUI.color == tint,
            "panel dark backdrop leaves GUI tint unchanged");
        Check(prices.Contains("GiftGold") && prices.Contains("GiftFood") && prices.Contains("конфликт"), "panel identifies price winner and conflict");
        Draw(plugin, click: "Переподключить");
        Wait(() => WebsocketClient.Started.Count == started + 2, "manual reconnect");
        var awards = GameBridge.Awards;
        Invoke(plugin, "Update");
        Check(socket.Disposals == 1 && GameBridge.Awards == awards + 1, "manual reconnect keeps queue and replaces socket");
        Draw(plugin, click: "Выключить");
        Invoke(plugin, "Update");
        Check(Draw(plugin).Contains("Выключено"), "disable from panel");
        Check(originalSession != null && binding.Session == originalSession && binding.DestroyCount == 0,
            "temporary: reconnect and channel disable preserve bindings");
        Draw(plugin, UnityEngine.EventType.KeyUp);
        plugin.Config.Bind("GoodGame", "PanelKey", UnityEngine.KeyCode.F8, "").Value = UnityEngine.KeyCode.F9;
        Check(Draw(plugin, UnityEngine.EventType.KeyDown) != "" && Draw(plugin, UnityEngine.EventType.KeyDown, UnityEngine.KeyCode.F9) == "", "rebind hotkey without restart");
        Invoke(plugin, "OnDestroy");
    }

    static void TemporaryRegistration()
    {
        const string name = "ATS.GG-Integration.Probe.v1";
        var host = new Plugin();
        host.Config.Bind("GoodGame", "Enable", false, "");
        Invoke(host, "Awake");
        void Create(GameController game)
        {
            GameController.Instance = game;
            Invoke(null, "RegisterTemporaryEffects", game.GameServices);
        }
        var native = new GameController();
        Eremite.Services.Serviceable.Settings.Native.Add(name);
        Create(native);
        var total = TemporaryDefinitions.Catalog.Entries.Count;
        Check(native.GameServices.GameModelService.Registrations == total - 1 && !native.GameServices.GameModelService.dynamicEffects.ContainsKey(name) &&
            Eremite.Services.Serviceable.Settings.Native.Remove(name),
            "temporary: native model not shadowed");
        var conflict = new GameController();
        var foreign = new Eremite.Model.EffectModel { name = name };
        conflict.GameServices.GameModelService.dynamicEffects.Add(name, foreign);
        Create(conflict);
        Create(conflict);
        Check(conflict.GameServices.GameModelService.Registrations == total - 1 &&
            conflict.GameServices.GameModelService.GetEffect(name) == foreign && foreign.DestroyCount == 0,
            "temporary: foreign dynamic name is not our repeat");
        var mismatch = new GameController();
        var bad = mismatch.GameServices.GameModelService;
        bad.Substitute = foreign;
        Create(mismatch);
        Check(bad.LastRegistered.DestroyCount == 1 && bad.dynamicEffects.Count == 0 && foreign.DestroyCount == 0 &&
            host.Logger.Lines.Count(s => s.StartsWith("ERROR ") && s.Contains(name)) == 3,
            "temporary: reject wrong lookup identity and clean only our model");
        var first = new GameController();
        var models = first.GameServices.GameModelService;
        int logStart = host.Logger.Lines.Count;
        Create(first);
        Create(first);
        var registration = host.Logger.Lines.Skip(logStart).ToArray();
        Check(registration.Count(s => s == $"INFO Temporary catalog: registered {total}/{total}") == 1 &&
            registration.Count(s => s.StartsWith("DEBUG Temporary registered ")) == total &&
            !registration.Any(s => s.StartsWith("INFO Temporary registered ")), "catalog: one summary, details only at Debug");
        Check(host.Logger.Lines.Contains($"INFO Temporary catalog: registered {total - 1}/{total}") &&
            host.Logger.Lines.Contains($"INFO Temporary catalog: registered 0/{total}"), "catalog: summary counts only confirmed registrations");
        Check(models.Registrations == total && models.Lookups >= total && models.dynamicEffects.Count == total &&
            ReferenceEquals(models.GetEffect(name), models.LastRegistered) && !models.LastRegistered.IsPerk &&
            ((Eremite.Services.State)first.GameServices.StateService).LastId == 0 &&
            !Eremite.Services.Serviceable.Settings.ContainsEffect(name), "temporary: registered and verified once before StartGame without chat");
        var a = (TemporaryEffectModel)models.LastRegistered;
        var catalog = TemporaryDefinitions.Catalog;
        var mixed = catalog.Entries.Where(e => e.Category == EffectCategory.Mixed && e.Random).ToArray();
        Check(mixed.Select(e => e.Definition.Id).SequenceEqual(new[] { "Mixed01", "Mixed02", "Mixed03", "Mixed04", "Mixed05", "Mixed07", "Mixed12", "Mixed13", "Mixed16", "Mixed18" }) &&
            mixed.All(e => e.Definition.Seconds == 180 && e.Repeat == EffectRepeat.Extend && e.Presentation.Frame == EffectFrame.Gold),
            "mixed: only approved native pairs, no Giants or M10");
        Check(catalog.Current("CacheHostility") is MixedEntry { Number: 239, Category: EffectCategory.Buff, Random: true } &&
            catalog.Current("LossHostility") is MixedEntry { Number: 240, Category: EffectCategory.Buff, Random: true } &&
            catalog.Current("Mixed14") == null && catalog.Current("Mixed15") == null, "events: both rewards only in buff pool, no preview or rescue");
        Check(catalog.Entries.Count == 255 && catalog.Errors.Count == 0 &&
            catalog.Entries.All(e => e.Random == (e.Definition.Id is "ProductionBoost" or "ProductionSlowdown" || e is NativeModifier.CatalogEntry { Number: > 0 } || e.Definition.Id.StartsWith("Periodic") || e is MixedEntry && e.Definition.CanStart) && catalog.Saved(e.Definition.Name) == e &&
                (catalog.Current(e.Definition.Id) == e) == (e.Definition.CanStart && e.Category != EffectCategory.Diagnostic)) &&
            catalog.Current("Giants") is { Category: EffectCategory.Mixed, Repeat: EffectRepeat.Extend,
                Presentation: { Icon: "GIANT.png", Frame: EffectFrame.Gold }, Conflicts: ["Giant"] },
            "catalog: approved A/B/P/M only, Giants direct only, no retired entries");
        foreach (var id in new[] { "Giants", "Giant", "Production", "Probe" })
        {
            var key = $"ATS.GG-Integration.{id}.v1";
            var registered = (TemporaryEffectModel)models.GetEffect(key);
            Check(registered.name == key && !registered.IsPerk && registered.instantEffects[0] == registered.ImpactModel &&
                registered.ImpactModel.name == key + ".Impact" && registered.instantEffects.Length == (id == "Production" ? 2 : 1) &&
                (id != "Production" || (registered.instantEffects[1] == registered.Production && registered.Production.name == key + ".Rate")) &&
                registered.hasRemovalDynamicStatePreview == (id == "Giants"), "v1 registration, child order and HUD: " + id);
        }
        Check(!typeof(DonationCatalog).GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Any(field => field.Name is "GiantsSeconds" or "GiantsDetail"), "effect data is not owned by the price catalog");
        Check(a.hooks is { Length: 0 } && a.hookedEffects is { Length: 0 } && a.hasRemovalHooks && !a.fireAndRemove &&
            a.showInstantRewardsAsPerks && a.instantEffects is [{ IsPerk: false }] &&
            a.removalHooks is [Eremite.Model.Effects.GameTimePassedHook
                { seconds: 30, startWithCurrentValue: false, limit: 1, isStaticLimit: true }],
            "timer: one static game-time removal hook and non-perk instant impact");
        Check(a.Session == null, "temporary: registration is not activation");
        Invoke(null, "HookEveryGameStart", first);
        var session = a.Session;
        Invoke(null, "HookEveryGameStart", first);
        Create(first);
        Check(session != null && session == a.Session && models.Registrations == total && a.DestroyCount == 0,
            "temporary: repeated start and registration preserve active model");
        const Eremite.Model.Effects.EffectContextType context = Eremite.Model.Effects.EffectContextType.None;
        Check(session.Restore(name, context, 17).Owner == first.GameServices.StateService &&
            ((Eremite.Services.State)first.GameServices.StateService).LastId == 0,
            "temporary: restore does not start a timer");
        var state = (Eremite.Services.State)first.GameServices.StateService;
        var queue = state.HookedEffects;
        var time = (Eremite.Services.TimeScaleService)first.GameServices.TimeScaleService;
        void Launch()
        {
            RequestDiagnostic(host, TemporaryProbe.Timer);
            Invoke(host, "Update");
        }
        Draw(host, click: "Тест таймера · 30 с");
        Invoke(host, "Update");
        Check(state.LastId == 0, "timer: hidden panel cannot start a probe");
        Draw(host, UnityEngine.EventType.KeyDown);
        Draw(host, UnityEngine.EventType.KeyUp);
        time.Locked = true;
        Launch();
        time.Locked = false;
        models.Substitute = foreign;
        Launch();
        models.Substitute = null;
        Check(state.LastId == 0 && a.Applies == 0, "timer: require unlocked time and exact registration before allocating");
        time.Paused = true;
        var nested = TimerResult.Started;
        a.BeforeImpact = () => { a.BeforeImpact = null; nested = a.TryStart(context); };
        RequestDiagnostic(host, TemporaryProbe.Timer);
        Check(a.Applies == 0, "timer: no mutation before Update");
        Invoke(host, "Update");
        Draw(host);
        Invoke(host, "Update");
        Check(a.Applies == 1 && nested == TimerResult.Unchanged, "timer: one launch per request, no repaint or nested launch");
        Launch();
        Check(a.Applies == 2 && state.LastId == 2 && queue.toAdd.Count == 4 &&
            queue.toAdd.Where(x => x.isRemovalHook).Select(x => x.contextId).SequenceEqual(new[] { 1, 2 }) &&
            host.Logger.Lines.Count(s => s.StartsWith("DEBUG Temporary started ") && s.Contains(name)) == 2,
            "timer: two local launches at zero speed without chat, no reentry");
        a.BeforeImpact = () => throw new InvalidOperationException("before impact");
        Check(a.TryStart(context) == TimerResult.Unchanged && session.Find(name, 3) == null,
            "timer: exception before impact releases reservation");
        a.BeforeImpact = null;
        a.AfterImpact = () => throw new InvalidOperationException("after impact");
        Check(a.TryStart(context) == TimerResult.Partial && a.Applies == 4 && session.Find(name, 4) != null,
            "timer: exception after impact is partial and never retried");
        a.AfterImpact = null;
        a.SkipTimer = true;
        Check(a.TryStart(context) == TimerResult.Partial && a.Applies == 5 && queue.toAdd.Count == 5,
            "timer: ordinary state without removal state is not success");
        a.SkipTimer = false;
        queue.toRemove.Add(new(name, 6));
        Check(a.TryStart(context) == TimerResult.Unchanged && a.Applies == 5 &&
            a.TryStart(Eremite.Model.Effects.EffectContextType.Villager, 1) == TimerResult.Unchanged && state.LastId == 6,
            "timer: reject native pending removal and wrong context");
        Check(System.Threading.Tasks.Task.Run(() => a.TryStart(context)).Result == TimerResult.Unchanged && state.LastId == 6,
            "timer: no game access or ID allocation from background thread");
        var timer = a.removalHooks.Single();
        queue.activeEffects.AddRange(queue.toAdd);
        queue.toAdd.Clear();
        a.Remove(Eremite.Model.Effects.EffectContextType.ParentEffect, name, 1);
        a.Remove(Eremite.Model.Effects.EffectContextType.ParentEffect, name, 1);
        Invoke(host, "Update");
        Check(a.Removes == 1 && session.Find(name, 1) is { PendingRemoval: true } &&
            queue.toRemove.Count(x => x.Key == name && x.Value == 1) == 1,
            "timer: one removal, binding held while queued");
        queue.toRemove.RemoveAll(x => x.Value == 1);
        Invoke(host, "Update");
        Check(session.Find(name, 1) != null, "timer: native states still own the key");
        queue.activeEffects.RemoveAll(x => x.contextId == 1);
        Invoke(host, "Update");
        Check(session.Find(name, 1) == null && session.Find(name, 2) is { PendingRemoval: false } &&
            a.removalHooks.Single() == timer && queue.toRemove.Single().Value == 6,
            "timer: release after queue drains without changing other timers");

        var cancelled = new GameController();
        var assets = Eremite.Services.Serviceable.Settings.effects;
        Eremite.Services.Serviceable.Settings.effects = [];
        Create(cancelled);
        Eremite.Services.Serviceable.Settings.effects = assets;
        Check(cancelled.GameServices.GameModelService.Registrations == total && catalog.Errors.Count == 0 &&
            host.Logger.Lines.Any(line => line.Contains("No native HUD icon and label for ATS.GG-Integration.Giants.v1")),
            "catalog: missing game art is a runtime warning, not a lost save model");
        var orphan = cancelled.GameServices.GameModelService.LastRegistered;
        Invoke(null, "HookEveryGameStop", cancelled);
        Check(orphan.DestroyCount == 1 && cancelled.GameServices.GameModelService.dynamicEffects.Count == 0 && a.Session == session,
            "temporary: cancelled load releases pending models only");

        var second = new GameController();
        Create(second);
        var b = (TemporaryEffectModel)second.GameServices.GameModelService.LastRegistered;
        Check(a.TryStart(context) == TimerResult.Unchanged && state.LastId == 6, "timer: stale owner rejected");
        Check(b != a && b.Session == null && a.Session == session, "temporary: preparing B does not tear down A");
        Invoke(null, "HookEveryGameStart", second);
        Invoke(null, "HookEveryGameStop", first);
        Check(a.Session == null && a.DestroyCount == 1 && models.dynamicEffects.Count == 0 &&
            a.Removes == 1 && a.instantEffects.Single().DestroyCount == 1 && queue.activeEffects.Any(x => x.contextId == 2) &&
            session.Restore(name, context, 17) == null && b.Session != null && b.Session != session &&
            b.Session.Restore(name, context, 17).Owner == second.GameServices.StateService && b.DestroyCount == 0,
            "temporary: A to B with identical keys and late A destruction");
        var pending = new GameController();
        Create(pending);
        Invoke(null, "RegisterTemporaryEffects", first.GameServices);
        Invoke(null, "HookEveryGameStart", first);
        Check(models.Registrations == total && b.Session != null && pending.GameServices.GameModelService.LastRegistered.DestroyCount == 0,
            "temporary: stale callbacks cannot recreate A or discard B and the pending load");
        second.GameServices.GameModelService.dynamicEffects[name] = foreign;
        Invoke(host, "OnApplicationQuit");
        Create(new GameController());
        Invoke(host, "OnDestroy");
        Check(b.Session == null && b.DestroyCount == 1 && pending.GameServices.GameModelService.LastRegistered.DestroyCount == 1 &&
            second.GameServices.GameModelService.GetEffect(name) == foreign && foreign.DestroyCount == 0 &&
            GameController.Instance.GameServices.GameModelService.Registrations == 0,
            "temporary: quit releases both owners once and preserves replacement");
    }

    // Use a valid donor: a missing asset must not be the reason a retired entry cannot start.
    static void RetiredMixedTimer(MixedEntry entry, int expectedLeaves, bool missingParent = false)
    {
        var previous = GameController.Instance;
        try
        {
            var game = GameController.Instance = new GameController();
            var services = game.GameServices;
            var state = services.StateService;
            var queue = state.HookedEffects;
            var name = entry.Definition.Name;
            var id = entry.Definition.Id;
            var label = $"retired mixed {entry.Number}: ";
            using var registration = new TemporaryRegistration(services.GameModelService, new TemporaryEffectCatalog(() => entry));
            registration.Register();
            registration.Bind(state);
            var timer = (TemporaryEffectModel)services.GameModelService.GetEffect(name);
            var session = timer.Session;
            registration.RequestNative(id);
            registration.Update();
            Check(timer.ImpactModel.Mixed?.RestoreOnly == missingParent && (missingParent || timer.overrideIcon != null && timer.label != null) &&
                registration.NativeLabel(id) == (missingParent ? "Эффект недоступен" : string.Empty) && registration.StartRandom(EffectCategory.Mixed).Status == ActionStatus.NoTarget &&
                !timer.CanOffer(session, null) && timer.TryStart(entry.Definition.Context) == TimerResult.Unchanged &&
                (entry.Definition.CanStart || session.Reserve(name, entry.Definition.Context, null, _ => false) == null) &&
                queue.toAdd.Count == 0 && timer.Applies == 0,
                label + "restore without F8, random or direct grant");

            var saved = new NativeEffects.HookedEffectState { model = name, contextModel = name, contextId = 37,
                isRemovalHook = true, hooks = [new() { currentFloatAmount = -30 }] };
            queue.activeEffects.Add(new() { model = name, contextModel = name, contextId = 37 });
            queue.activeEffects.Add(saved);
            timer.RestoreSaved();
            var binding = session.Find(name, 37);
            Check(binding != null && !timer.CanOffer(session, null) && timer.TryStart(entry.Definition.Context) == TimerResult.Unchanged &&
                saved.hooks.Single().currentFloatAmount == -30 && timer.Applies == 0 && queue.toAdd.Count == 0,
                label + "saved extension survives without replay or further extension");
            timer.Remove(saved.contextType, name, 37);
            timer.Remove(saved.contextType, name, 37);
            Check(binding?.Removal == RemovalState.Confirmed && binding.Progress.Children.Length == expectedLeaves &&
                binding.Progress.Children.All(child => child == RemovalState.Confirmed) && timer.Removes == 1 &&
                queue.toRemove.Single().Equals(new KeyValuePair<string, int>(name, 37)), label + "one undo per instant component");
            queue.activeEffects.Clear();
            queue.toRemove.Clear();
            registration.Update();
            Check(session.Find(name, 37) == null && !services.PerksService.HasPerk(name), label + "released after drain");
        }
        finally { GameController.Instance = previous; }
    }

    static void MixedCatalog()
    {
        RemovalFailures();
        var settings = Eremite.Services.Serviceable.Settings;
        var original = settings.effects;
        var game = GameController.Instance = new GameController();
        var services = game.GameServices;
        var models = services.GameModelService;
        var state = services.StateService;
        var entry = (MixedEntry)TemporaryDefinitions.Catalog.Current("Mixed01");
        var leaves = MixedLeaf.Roots(1);
        var source = new Eremite.Model.Effects.CompositeEffectModel { name = entry.Presentation.Icon,
            displayName = new() { key = "roots" }, description = new() { key = "native details" },
            overrideIcon = new(), label = new(), rewards = leaves };
        settings.effects = [source];
        var catalog = new TemporaryEffectCatalog(() => entry, () => TemporaryDefinitions.Catalog.Current("Mixed02"),
            () => TemporaryDefinitions.Catalog.Current("Giants"));
        try
        {
            using (var reg = new TemporaryRegistration(models, catalog))
            {
                reg.Register();
                reg.Bind(state);
                var timer = (TemporaryEffectModel)models.GetEffect(entry.Definition.Name);
                ActionResult DrawMixed() => reg.StartRandom(EffectCategory.Mixed, () => throw new Exception("unexpected second candidate"));
                leaves[1].Fail = true;
                Check(DrawMixed().Status == ActionStatus.Partial && leaves.All(x => x.Current == 1) && state.HookedEffects.toAdd.Count == 0,
                    "mixed: middle failure rolls back only completed leaves");
                leaves[1].Fail = false;
                timer.SkipTimer = true;
                Check(DrawMixed().Status == ActionStatus.Partial && leaves.All(x => x.Current == 1) && state.HookedEffects.toAdd.Count == 0,
                    "mixed: missing timer rolls back full bundle");
                timer.SkipTimer = false;
                var first = DrawMixed();
                Check(first.Status == ActionStatus.Applied && first.Subject.Contains("native details") && first.Icon == source.overrideIcon &&
                    DrawMixed().Status == ActionStatus.Applied && leaves.All(x => x.Current == 2) && services.PerksService.Visible.Count == 1 &&
                    state.HookedEffects.toAdd.Single(r => r.isRemovalHook).hooks[0].currentFloatAmount == -180,
                    "mixed: one HUD, native text, no duplicate impact on extension");
                if (first.Status != ActionStatus.Applied) return;
            }
            using var restored = new TemporaryRegistration(models, catalog);
            restored.Register();
            restored.Bind(state);
            var active = (TemporaryEffectModel)models.GetEffect(entry.Definition.Name);
            var record = state.HookedEffects.toAdd.Single(r => r.isRemovalHook);
            Check(leaves.All(x => x.Current == 2) && active.Session.Active(active.Name) != null, "mixed: restore without applying twice");
            active.Remove(record.contextType, record.contextModel, record.contextId);
            Check(leaves.All(x => x.Current == 1) && services.PerksService.Visible.Count == 0, "mixed: foreign contribution survives expiry");
            var wood = ((NativeEffects.GoodsRawProductionEffectModel)leaves[2]).good;
            wood.amount = 2;
            Check(MixedParts.Create(entry, new TemporaryEffectModel()) == null, "donor: changed wood magnitude blocks new grants");
            wood.amount = 1;
            wood.good.Name = "[Crafting] Flour";
            Check(MixedParts.Create(entry, new TemporaryEffectModel()) == null, "donor: changed wood target blocks new grants");
            wood.good.Name = "[Mat Raw] Wood";
            var renumbered = new MixedEntry(235, entry.Definition.Id, entry.Category, true, source.Name, entry.Children.ToArray());
            Check(MixedParts.Create(renumbered, new TemporaryEffectModel()) != null, "donor: F8 number cannot select a trigger");
            foreach (var trade in new[] { true, false })
            {
                var pair = catalogForRestore(trade ? 227 : 228);
                var flat = new NativeEffects.HostilityEffectModel { name = pair.Children[0], amount = trade ? 110 : 120 };
                var bonus = new NativeEffects.HostilityEffectModel { amount = trade ? -40 : -15 };
                var nested = new NativeEffects.HookedEffectModel { name = pair.Children[1], instantEffects = [],
                    hooks = [trade ? new NativeEffects.ActiveTradeRoutesHook { amount = 1 } : new NativeEffects.NeedFulfilledHook { amount = 1, need = new() { Name = "Religion" } }],
                    hookedEffects = [bonus] };
                var wrapper = new TemporaryEffectModel();
                settings.effects = [new NativeEffects.CompositeEffectModel { name = pair.Presentation.Icon,
                    displayName = source.displayName, description = source.description, rewards = [flat, nested],
                    label = new(), overrideIcon = new() }];
                RetiredMixedTimer(pair, 1);
                var parts = MixedParts.Create(pair, wrapper);
                Check(parts != null && wrapper.hooks.Single() == nested.hooks.Single() && wrapper.hookedEffects.Single() == bonus &&
                    wrapper.clearEffectsOnRemove && !wrapper.showHookedRewardsAsPerks, $"mixed: own reversible hook {pair.Number}");
                bonus.amount = 0;
                Check(MixedParts.Create(pair, new TemporaryEffectModel()) == null, $"mixed: no standalone penalty {pair.Number}");
                bonus.amount = trade ? -40 : -15;
                if (trade) ((NativeEffects.ActiveTradeRoutesHook)nested.hooks[0]).amount = 2;
                else ((NativeEffects.NeedFulfilledHook)nested.hooks[0]).need.Name = "Education";
                Check(MixedParts.Create(pair, new TemporaryEffectModel()) == null, $"donor: {pair.Number} original meter and threshold required");
            }
            static MixedEntry catalogForRestore(int number) => TemporaryDefinitions.Catalog.Entries.OfType<MixedEntry>().Single(e => e.Number == number);
            foreach (var number in new[] { 221, 222, 223, 224, 225, 226, 231 })
            {
                var rule = catalogForRestore(number);
                settings.effects = [new NativeEffects.CompositeEffectModel { name = rule.Presentation.Icon,
                    displayName = source.displayName, description = source.description,
                    rewards = rule.Children.Select(name => new MixedLeaf { name = name }).ToArray() }];
                Check(MixedParts.Create(rule, new TemporaryEffectModel()) == null, $"donor: {number} names alone are not a contract");
            }
            var tradeRule = catalogForRestore(223);
            var speed = new NativeEffects.GlobalProductionRateEffectModel { name = tradeRule.Children[1], amount = 0.33f };
            settings.effects = [new NativeEffects.CompositeEffectModel { name = tradeRule.Presentation.Icon, displayName = source.displayName,
                description = source.description, rewards = [new NativeEffects.TraderIntervalEffectModel { name = tradeRule.Children[0], amount = -0.5f }, speed] }];
            Check(MixedParts.Create(tradeRule, new TemporaryEffectModel()) != null, "donor: v1 trade and production accepted");
            var tradeSource = (NativeEffects.CompositeEffectModel)settings.effects[0];
            settings.effects = [speed, tradeSource.rewards[0]];
            RetiredMixedTimer(tradeRule, 2, missingParent: true);
            settings.effects = [speed, tradeSource.rewards[0], new NativeEffects.GlobalProductionRateEffectModel { name = speed.name, amount = 0.33f }];
            Check(MixedParts.Restore(tradeRule, new TemporaryEffectModel()) == null, "donor: ambiguous trade child rejected");
            settings.effects = [speed, tradeSource.rewards[0]];
            speed.amount = 0.34f;
            Check(MixedParts.Restore(tradeRule, new TemporaryEffectModel()) == null, "donor: invalid loose child rejected");
            settings.effects = [tradeSource];
            Check(MixedParts.Create(tradeRule, new TemporaryEffectModel()) == null, "donor: changed production rejected");
            foreach (var number in new[] { 225, 227, 228, 230 })
            {
                var retired = catalogForRestore(number);
                Check(!retired.Definition.CanStart && !retired.Random && TemporaryDefinitions.Catalog.Current(retired.Definition.Id) == null &&
                    TemporaryDefinitions.Catalog.Saved(retired.Definition.Name) == retired, $"mixed: {number} restore only");
            }
            var consumption = catalogForRestore(225);
            settings.effects = [new NativeEffects.CompositeEffectModel { name = consumption.Presentation.Icon,
                displayName = source.displayName, description = source.description, label = new(), overrideIcon = new(),
                rewards = [new NativeEffects.ConsumptionControlBlockEffectModel { name = consumption.Children[0] },
                    new NativeEffects.GlobalExtraProductionChanceEffectModel { name = consumption.Children[1], amount = 0.1f }] }];
            RetiredMixedTimer(consumption, 2);
            var engine = catalogForRestore(230);
            var replacements = engine.Children.Take(3).Select((name, i) => new NativeEffects.ReplaceRainpunkEngineEffectModel
                { name = name, level = new[] { 1, 3, 2 }[i], perk = new MixedLeaf { name = i == 2 ? "[R] Extra Production Chance - Cathode" : "[R] Production Rate Core - Cathode" } }).ToArray();
            settings.effects = [new NativeEffects.CompositeEffectModel { name = engine.Presentation.Icon,
                displayName = source.displayName, description = source.description, label = new(), overrideIcon = new(),
                rewards = [.. replacements, new NativeEffects.EnginesBlightRateEffectModel { name = engine.Children.Last(), amount = 0.2f }] }];
            RetiredMixedTimer(engine, 4);
            var engineTimer = new TemporaryEffectModel();
            var engineParts = MixedParts.Create(engine, engineTimer);
            services.ConditionsService.Blight = true;
            Check(engineParts?.Available(engineTimer) == true, "mixed: engine before any workshop");
            state.Effects.rainpunkEnginePerkReplacementsGlobal.Add(new() { level = 2, perks = [replacements[2].perk.Name, "Rods"] });
            Check(engineParts?.Available(engineTimer) == false, "mixed: protect permanent replacement order");
            foreach (var number in new[] { 232, 235, 237, 239, 240 })
            {
                var rule = catalogForRestore(number);
                NativeEffects.HookLogic trigger = number switch
                {
                    232 => new NativeEffects.GoodProducedHook { good = new() { amount = 5, good = new() { Name = "[Mat Raw] Wood" } } },
                    235 => new NativeEffects.ReputationPenaltyGainedHook { amount = 2, startWithCurrentValue = true },
                    237 => new NativeEffects.TraderValueSoldHook { amount = 30 },
                    239 => new NativeEffects.RelicResolvedHook { amount = 1, label = new() { name = "Label_Relic_Chests" } },
                    _ => new NativeEffects.VillagerDeathHook { amount = 2 }
                };
                Eremite.Model.EffectModel reward = number switch
                {
                    232 => new NativeEffects.GoodsEffectModel { good = new() { amount = 1, good = new() { Name = "[Metal] Copper Ore" } } },
                    235 => new NativeEffects.GlobalResolveEffectEffectModel { effect = new() { resolve = 1, stacks = true, removedByStack = true } },
                    _ => new NativeEffects.HostilityEffectModel { amount = -15 }
                };
                var donor = new NativeEffects.HookedEffectModel { name = rule.Presentation.Icon, displayName = source.displayName,
                    label = new(), overrideIcon = new(), description = source.description, hooks = [trigger], hookedEffects = [reward], instantEffects = [] };
                settings.effects = [donor];
                if (number == 232)
                {
                    donor.name = rule.Children[0];
                    settings.effects = [new NativeEffects.CompositeEffectModel { name = rule.Presentation.Icon, displayName = source.displayName,
                        label = new(), description = source.description, overrideIcon = new(), rewards = [donor,
                            new NativeEffects.GoodsRawProductionEffectModel { name = rule.Children[1], good = new() { amount = -1, good = new() { Name = "[Metal] Crystalized Dew" } } }] }];
                }
                if (number == 235) donor.instantEffects = [new NativeEffects.AdditionalDeathEffectModel { name = rule.Children[0],
                    effect = new NativeEffects.ReputationPenaltyEffectModel { amount = 0.2f } }];
                if (number == 237) donor.instantEffects = rule.Children.Select((n, i) => new NativeEffects.ResolveEffectBonusResolveEffectModel
                    { name = n, amount = -1, model = new() { Name = new[] { "Jerky", "Pie", "Skewer", "Biscuits", "Porridge", "Paste", "Picked Goods" }[i] + " Effect" } }).ToArray();
                var wrapper = new TemporaryEffectModel();
                var bound = MixedParts.Create(rule, wrapper);
                Check(bound != null && wrapper.hooks.Single() == trigger && wrapper.clearEffectsOnRemove == (number == 235) &&
                    (number == 235 ? !wrapper.hookedEffects.Single().IsPerk && reward.IsPerk : wrapper.hookedEffects.Single() == reward),
                    $"events: {number} preserve earned rewards, revert current resolve only");
                if (number == 237 && bound != null)
                {
                    services.TradeService.Blocked = true;
                    Check(!bound.Available(wrapper), "events: no sales penalty on trade ban");
                    services.TradeService.Blocked = false;
                    ((NativeEffects.ResolveEffectBonusResolveEffectModel)donor.instantEffects[0]).model.Name = "Pie Effect";
                    var rejected = new TemporaryEffectModel { hooks = [], hookedEffects = [] };
                    Check(MixedParts.Create(rule, rejected) == null && rejected.hooks.Length == 0 && rejected.hookedEffects.Length == 0,
                        "donor: rejected sales must not attach a live reward");
                }
                trigger.startWithCurrentValue = !trigger.startWithCurrentValue;
                Check(MixedParts.Create(rule, new TemporaryEffectModel()) == null, $"events: {number} reject unexpected retroactivity");
            }
        }
        finally { settings.effects = original; }
    }

    static void NativeCatalog()
    {
        var entries = TemporaryDefinitions.Catalog.Entries.Where(e => e.Definition.Seconds == 180 && e.Definition.CanStart &&
            e.Definition.Name != StrikeState.Key && e.Category is EffectCategory.Buff or EffectCategory.Debuff).ToArray();
        Check(entries.Count(e => e.Category == EffectCategory.Buff) == 182 && entries.Count(e => e.Category == EffectCategory.Debuff) == 28 &&
            entries.All(e => e.Random && e.Repeat == EffectRepeat.Extend && e.Presentation.Frame ==
                (e.Category == EffectCategory.Buff ? EffectFrame.Green : EffectFrame.Red) &&
                !e.Definition.Id.Contains("Sparkdew") && !e.Presentation.Detail.Contains("Искроса")), "batch: approved A+B+P without Sparkdew");
        Check(entries.All(e => e.Presentation.Title.All(c => c < 128) && e.Presentation.Detail.All(c => c < 128)) &&
            entries.Any(e => e.Presentation.Title == "Reward_CrystalizedDewRawProd_Name" &&
                e.Presentation.Detail == "Reward_Generic_GoodsRawProduction_Description"), "batch: game localization keys, not Russian literals");
        var host = new Plugin();
        host.Config.Bind("GoodGame", "Enable", false, "");
        Invoke(host, "Awake");
        var game = GameController.Instance = new GameController();
        var services = game.GameServices;
        var settings = Eremite.Services.Serviceable.Settings;
        const string gear = "[Needs] Training Gear";
        settings.Goods = [new() { Name = gear, displayName = new Eremite.Model.OverriddenLocaText { key = "Тренировочное снаряжение" } }, new() { Name = "Blight Fuel" }];
        var originals = settings.effects;
        var flour = new Eremite.Model.Effects.GoodsPerMinEffectModel { name = "Flour 5pm", displayName = new() { key = "FlourTitle" },
            good = new() { amount = 5, good = new() { Name = "[Crafting] Flour" } } };
        // A stable donor name must not redirect a saved schedule.
        var periodic = (PeriodicEntry)TemporaryDefinitions.Catalog.Current("PeriodicFlour");
        var periodicTargets = entries.OfType<PeriodicEntry>().OrderBy(e => e.Number).Select(e => string.Join("|", e.Targets));
        string[] v1Targets = ["[Crafting] Coal", "[Crafting] Flour", "[Crafting] Oil", "[Crafting] Sea Marrow", "[Valuable] Amber",
            "[Food Processed] Biscuits", "[Food Processed] Jerky", "[Food Processed] Pickled Goods", "[Food Processed] Pie", "[Food Processed] Skewers",
            "[Food Raw] Berries", "[Food Raw] Eggs", "[Food Raw] Fish", "[Food Raw] Grain", "[Food Raw] Herbs", "[Food Raw] Insects",
            "[Food Raw] Meat", "[Food Raw] Mushrooms", "[Food Raw] Roots", "[Food Raw] Vegetables", "[Mat Raw] Clay", "[Mat Raw] Leather",
            "[Mat Raw] Plant Fibre", "[Mat Raw] Reeds", "[Mat Raw] Stone", "[Metal] Copper Bar", "[Metal] Copper Ore", "[Needs] Ale",
            "[Needs] Boots", "[Needs] Coats", "[Needs] Incense", "[Needs] Scrolls", "[Needs] Tea", "[Needs] Training Gear", "[Needs] Wine",
            "[Vessel] Barrels", "[Vessel] Pottery", "[Vessel] Waterskin", "[Mat Raw] Resin", "[Tools] Simple Tools",
            "[Water] Clearance Water", "[Water] Drizzle Water", "[Water] Storm Water",
            "[Food Raw] Berries|[Food Raw] Eggs|[Food Raw] Insects|[Food Raw] Meat|[Food Raw] Mushrooms|[Food Raw] Roots|[Food Raw] Vegetables|" +
            "[Food Processed] Biscuits|[Food Processed] Jerky|[Food Processed] Pickled Goods|[Food Processed] Pie|[Food Processed] Skewers|[Food Processed] Porridge|[Food Raw] Fish|[Food Processed] Paste",
            "[Mat Raw] Wood|[Crafting] Coal|[Crafting] Oil|[Crafting] Sea Marrow", "[Water] Clearance Water|[Water] Drizzle Water|[Water] Storm Water"];
        Check(periodicTargets.SequenceEqual(v1Targets), "donor: exact v1 supply, water and loss target snapshot");
        PeriodicChild Child() => PeriodicChild.Create(periodic, new TemporaryEffectModel());
        settings.effects = [];
        Check(Child() == null, "donor: missing source");
        settings.effects = [new NativeEffects.CompositeEffectModel { name = flour.name }];
        Check(Child() == null, "donor: incompatible source type");
        settings.effects = [new NativeEffects.GoodsPerMinEffectModel { name = flour.name, displayName = flour.displayName,
            good = new() { amount = 99, good = new() { Name = gear } } }];
        Check(Child() == null, "donor: no replacement with another good when flour is missing");
        settings.effects = [new NativeEffects.GoodsPerMinEffectModel { name = "other", good = flour.good }];
        Check(Child() is { RestoreOnly: true, Model: NativeEffects.GoodsPerMinEffectModel supply } &&
            supply.good.good == flour.good.good && supply.good.amount == 5, "donor: original good via independent reference");
        settings.effects = [.. settings.effects, new NativeEffects.GoodsPerMinEffectModel { name = "another",
            good = new() { good = new() { Name = flour.good.good.Name } } }];
        Check(Child() == null, "donor: ambiguous good rejected");
        settings.effects = [new NativeEffects.GoodsPerMinEffectModel { name = flour.name, displayName = flour.displayName,
            good = new() { amount = 99, good = new() { Name = gear } } }];
        settings.Goods = [.. settings.Goods, flour.good.good];
        var changed = (NativeEffects.GoodsPerMinEffectModel)Child().Model;
        Check(changed.Name == periodic.Definition.Name + ".Tick" && changed.good.amount == 5 && changed.good.good == flour.good.good,
            "donor: restore Tick uses original target and amount");
        settings.effects = [];
        Check(Child()?.Model is NativeEffects.GoodsPerMinEffectModel saved && saved.good.good == flour.good.good,
            "donor: restore-only Tick without source");
        var drizzleRule = (PeriodicEntry)TemporaryDefinitions.Catalog.Current("PeriodicDrizzleWater");
        var fuelRule = (PeriodicEntry)TemporaryDefinitions.Catalog.Current("PeriodicFuelLoss");
        var fuel = new[] { "[Mat Raw] Wood", "[Crafting] Coal", "[Crafting] Oil", "[Crafting] Sea Marrow" }
            .Select(key => new Eremite.Model.GoodModel { Name = key }).ToArray();
        settings.effects = [new NativeEffects.WaterPerMinEffectModel { name = drizzleRule.Presentation.Icon,
            water = new() { good = new() { Name = "[Water] Storm Water" } } },
            new NativeEffects.RemoveGoodsInTimeEffectModel { name = fuelRule.Presentation.Icon, possibleGoods = fuel.Reverse().ToArray() }];
        Check(PeriodicChild.Create(drizzleRule, new TemporaryEffectModel()) == null && PeriodicChild.Create(fuelRule, new TemporaryEffectModel()) == null,
            "donor: no wrong water or reordered loss list without stock models");
        var priorGoods = settings.Goods;
        var wrongSources = settings.effects;
        settings.effects = [new NativeEffects.WaterPerMinEffectModel { name = "other water",
            water = new() { good = new() { Name = "[Water] Drizzle Water" } } },
            new NativeEffects.RemoveGoodsInTimeEffectModel { name = "other loss", possibleGoods = fuel.Reverse().ToArray() }];
        Check(PeriodicChild.Create(drizzleRule, new TemporaryEffectModel()) is { RestoreOnly: true, Model: NativeEffects.WaterPerMinEffectModel
            { interval: 1.2f, water.good.Name: "[Water] Drizzle Water" } } &&
            PeriodicChild.Create(fuelRule, new TemporaryEffectModel()) is { RestoreOnly: true, Model: NativeEffects.RemoveGoodsInTimeEffectModel recovered } &&
            recovered.possibleGoods.SequenceEqual(fuel), "donor: independent water and fuel references preserve v1 order");
        settings.effects = wrongSources;
        settings.Goods = [.. priorGoods, .. fuel];
        settings.Waters = [new() { good = new() { Name = "[Water] Drizzle Water" } }];
        Check(PeriodicChild.Create(drizzleRule, new TemporaryEffectModel())?.Model is NativeEffects.WaterPerMinEffectModel
            { amount: 1, interval: 1.2f, water.good.Name: "[Water] Drizzle Water" } &&
            PeriodicChild.Create(fuelRule, new TemporaryEffectModel())?.Model is NativeEffects.RemoveGoodsInTimeEffectModel
            { amount: 2, interval: 10 } loss && loss.possibleGoods.SequenceEqual(fuel), "donor: water and fuel v1 targets recovered in original order");
        settings.Waters = [];
        settings.Goods = priorGoods;
        settings.effects = [flour];
        var partial = new Eremite.Services.GameModelService { Substitute = flour };
        using (var attempt = new TemporaryRegistration(partial, new TemporaryEffectCatalog(() => periodic)))
        {
            attempt.Register();
            Check(partial.Registrations == 1 && partial.LastRegistered.Name == changed.Name && partial.dynamicEffects.Count == 0 &&
                partial.LastRegistered.DestroyCount == 1 && flour.DestroyCount == 0, "donor: partial Tick registration cleaned before parent");
        }
        settings.effects = [.. originals, flour, new Eremite.Model.Effects.WaterPerMinEffectModel
        {
            name = "Drizzle water 50 pm", water = new() { good = new() { Name = "[Water] Drizzle Water" } }
        }];
        settings.Buildings = [new() { Name = "Mine", dlc = Eremite.Model.DLCType.Frogs }];
        Invoke(null, "RegisterTemporaryEffects", services);
        Invoke(null, "HookEveryGameStart", game);
        var state = services.StateService;
        var output = services.EffectsService.Output;
        var queue = state.HookedEffects;
        var models = services.GameModelService.dynamicEffects.Values.OfType<TemporaryEffectModel>();
        TemporaryEffectModel Timer(string key) => models.Single(m => m.Name.EndsWith(key + ".v1"));
        var model = Timer("OutputNeedsTrainingGearPlus");
        var delivery = Timer("PeriodicFlour");
        var missing = Timer("PeriodicOil");
        queue.toAdd.Add(new() { model = missing.Name, contextModel = missing.Name, contextId = 987, isRemovalHook = true });
        missing.RestoreSaved();
        Check(missing.Session.Find(missing.Name, 987) == null && queue.toAdd.Count == 1, "donor: unresolved saved Tick is not restored or discarded");
        queue.toAdd.Clear();
        var stock = state.Effects.goodsPerMin;
        Check(delivery.TryStart(Eremite.Model.Effects.EffectContextType.None) == TimerResult.Started &&
            services.PerksService.HasPerk(delivery.Name) && stock.Single().model == delivery.Name + ".Tick" &&
            delivery.TryStart(Eremite.Model.Effects.EffectContextType.None) == TimerResult.Extended && stock.Single().nextTick == 60 &&
            !Timer("PeriodicOil").CanOffer(delivery.Session, null), "periodic: one schedule on repeat, no absent donor");
        var end = queue.toAdd.Single(r => r.model == delivery.Name && r.isRemovalHook);
        end.hooks[0].currentFloatAmount = 180;
        services.GameTimeService.Time = 59;
        delivery.Remove(end.contextType, end.contextModel, end.contextId);
        delivery.Remove(end.contextType, end.contextModel, end.contextId);
        Check(stock.Count == 0 && services.StorageService.Grants == 1 && !services.PerksService.HasPerk(delivery.Name) &&
            flour.Name == "Flour 5pm" && flour.good.amount == 5, "periodic: native last tick, no duplicate, donor unchanged");
        queue.toAdd.Clear(); queue.toRemove.Clear(); delivery.UpdateBindings();
        var drizzle = Timer("PeriodicDrizzleWater");
        drizzle.SkipTimer = true;
        Check(drizzle.TryStart(Eremite.Model.Effects.EffectContextType.None) == TimerResult.Partial &&
            state.Effects.waterPerMinute.Count == 0 && queue.toAdd.Count == 0, "periodic: no rain schedule without timer");
        drizzle.SkipTimer = false;
        Check(drizzle.TryStart(Eremite.Model.Effects.EffectContextType.None) == TimerResult.Started &&
            state.Effects.waterPerMinute.Single().nextTick == 60.2f, "periodic: water uses game time");
        var rainEnd = queue.toAdd.Single(r => r.isRemovalHook);
        drizzle.Remove(rainEnd.contextType, rainEnd.contextModel, rainEnd.contextId);
        queue.toAdd.Clear(); queue.toRemove.Clear(); drizzle.UpdateBindings();
        Check(state.Effects.waterPerMinute.Count == 0, "periodic: cancel removes rain schedule");
        settings.effects = originals;
        var locale = Eremite.Model.LocaText.Locale;
        var original = locale[model.description.key];
        locale[model.description.key] = "{0} {1}";
        Check(model.Description == "<sprite name=\"[needs] training gear\"> Тренировочное снаряжение +3", "batch: live template with stock good and signed amount");
        locale[model.description.key] = original;
        var fire = Timer("OutputBlightFuelPlus");
        var none = Eremite.Model.Effects.EffectContextType.None;
        var waterKeys = new[] { "[Water] Clearance Water", "[Water] Drizzle Water", "[Water] Storm Water" };
        settings.Goods = [.. settings.Goods, .. waterKeys.Select(key => new Eremite.Model.CatalogTarget { Name = key,
            displayName = new Eremite.Model.OverriddenLocaText { key = key } })];
        var water = Timer("OutputRainWaterPlus");
        var groups = entries.OfType<NativeModifier.CatalogEntry>().Where(e => e.Modifier.Keys.Length > 1).ToArray();
        var breweries = groups.Where(e => e.Number is 68 or 69).Select(e => e.Modifier).ToArray();
        Check(breweries is [{ Stat: NativeStat.BuildingOutput }, { Stat: NativeStat.BuildingSpeed }] &&
            breweries.All(m => m.Amount == 50 && m.Keys is ["Brewery", "Flawless Brewery"]),
            "batch: distinct output and speed buffs cover both breweries");
        Check(groups.Select(e => e.Number).SequenceEqual(new[] { 59, 68, 69, 79, 80, 86, 90, 103, 118, 119, 122, 123 }) &&
            groups.All(group => group.Modifier.Keys.Length == group.Conflicts.Count && group.Conflicts.All(id =>
                TemporaryDefinitions.Catalog.Saved($"ATS.GG-Integration.{id}.v1") is NativeModifier.CatalogEntry old &&
                !old.Definition.CanStart && old.Definition.Seconds == (group.Number is 68 or 69 ? 180 : 120) &&
                old.Modifier.Amount == group.Modifier.Amount &&
                old.Modifier.Stat == group.Modifier.Stat && group.Modifier.Keys.Contains(old.Modifier.Key))),
            "batch: merged targets match the signed stat and original saved definitions");
        services.EffectsService.FailGood = waterKeys[1];
        Check(water.TryStart(none) == TimerResult.Partial && waterKeys.All(k => output.GetValueOrDefault(k) == 0) &&
            !queue.toAdd.Any(r => r.model == water.Name), "batch: second grant failure rolls back the first water");
        services.EffectsService.FailGood = null;
        Check(Timer("OutputWaterStormWaterPlus").TryStart(none) == TimerResult.Unchanged &&
            water.TryStart(none) == TimerResult.Started && water.TryStart(none) == TimerResult.Extended &&
            waterKeys.All(k => output[k] == 1 && water.Description.Contains(k)) && services.PerksService.Visible.Count == 1,
            "batch: three waters share one timer, one icon and one extension");
        var waterRecord = queue.toAdd.Single(r => r.model == water.Name && r.isRemovalHook);
        Check(waterRecord.hooks.Single().currentFloatAmount == -180, "batch: group adds 180 seconds");
        water.Remove(waterRecord.contextType, waterRecord.contextModel, waterRecord.contextId);
        Check(waterKeys.All(k => output[k] == 0), "batch: water expires together");
        queue.toAdd.Clear(); queue.toRemove.Clear(); water.UpdateBindings();
        foreach (var key in waterKeys) output[key] = 4;
        water.TryStart(none);
        var failed = queue.toAdd.Single(r => r.model == water.Name && r.isRemovalHook);
        output[gear] = 4;
        model.TryStart(none);
        var parallel = queue.toAdd.Single(r => r.model == model.Name && r.isRemovalHook);
        services.EffectsService.FailGood = waterKeys[1];
        water.Remove(failed.contextType, failed.contextModel, failed.contextId);
        model.Remove(parallel.contextType, parallel.contextModel, parallel.contextId);
        water.Remove(failed.contextType, failed.contextModel, failed.contextId);
        services.EffectsService.FailGood = null;
        Check(output[gear] == 4 && model.Session.Find(model.Name, parallel.contextId).Removal == RemovalState.Confirmed &&
            queue.toRemove.Count == 2, "batch: another expiry in the same frame succeeds independently");
        Check(waterKeys.Select(k => output[k]).SequenceEqual(new[] { 4, 5, 4 }) && queue.toRemove.Contains(new(water.Name, failed.contextId)),
            "batch: partial undo continues siblings and queues removal once");
        queue.toAdd.Clear(); queue.toRemove.Clear(); water.UpdateBindings(); model.UpdateBindings();
        Check(water.Session.Find(water.Name, failed.contextId) == null, "batch: failed undo releases after drain");
        Check(!fire.CanOffer(fire.Session, null) && fire.TryStart(none) == TimerResult.Unchanged &&
            Timer("BuildingOutputMinePlus").TryStart(none) == TimerResult.Unchanged &&
            Timer("OutputMatRawWoodPlus").TryStart(none) == TimerResult.Unchanged, "batch: map, DLC and missing asset gate");
        services.ConditionsService.Blight = true;
        Check(fire.CanOffer(fire.Session, null), "batch: map allows blight");
        output[gear] = 4;
        model.SkipTimer = true;
        Check(model.TryStart(none) == TimerResult.Partial && output[gear] == 4 && !queue.toAdd.Any(r => r.model == model.Name),
            "batch: missing timer rolls back just our delta");
        model.SkipTimer = false;
        Draw(host, UnityEngine.EventType.KeyDown);
        Draw(host, UnityEngine.EventType.KeyUp);
        Draw(host, click: "Каталог A/B/P/M");
        Draw(host, click: "1. Деревообрабатывающие инструменты\nПроизводство: +3 — Тренировочное снаряжение (собирательство, посевы, рыбалка, производство).");
        Invoke(host, "Update");
        Check(services.PerksService.HasPerk(model.Name) && output[gear] == 7 && model.GetIcon() == settings.Goods[0].icon &&
            model.TryStart(none) == TimerResult.Extended && output[gear] == 7, "batch: no workshop, extend without stacking");
        var record = queue.toAdd.SingleOrDefault(r => r.model == model.Name && r.isRemovalHook);
        if (record != null)
        {
            output[gear] += 2;
            settings.Goods = [];
            var next = GameController.Instance = new GameController();
            services = next.GameServices;
            services.StateService.HookedEffects.toAdd.AddRange(queue.toAdd);
            services.EffectsService.Output[gear] = output[gear];
            output = services.EffectsService.Output;
            var savedName = model.Name;
            Invoke(null, "RegisterTemporaryEffects", services);
            Invoke(null, "HookEveryGameStart", next);
            Invoke(null, "HookEveryGameStop", game);
            model = (TemporaryEffectModel)services.GameModelService.GetEffect(savedName);
            Check(output[gear] == 9 && services.PerksService.HasPerk(savedName) && !model.CanOffer(model.Session, null),
                "batch: restore HUD without asset or duplicate bonus");
            model.Remove(record.contextType, record.contextModel, record.contextId);
            model.Remove(record.contextType, record.contextModel, record.contextId);
            Check(output[gear] == 6 && !services.PerksService.HasPerk(model.Name), "batch: target lost, preserve permanent delta on expiry");
        }
        settings.Goods = []; settings.Buildings = [];
        Invoke(host, "OnDestroy");
    }

    static void RandomDonations(bool debug)
    {
        // Isolate A01 for deterministic repeat, missing icon and failure scenarios.
        static void IsolatePair(GameController game)
        {
            foreach (var e in TemporaryDefinitions.Catalog.Entries.Where(e => e is NativeModifier.CatalogEntry or PeriodicEntry))
                game.GameServices.GameModelService.GetEffect(e.Definition.Name).overrideIcon = null;
        }
        const string payment = """{"type":"payment","data":{"channel_id":"42","amount":"67","userName":"guest","message":"буря"}}""";
        const string command = """{"type":"message","data":{"channel_id":"42","user_id":8,"user_name":"guest","message_id":55,"text":"!donate 67 буря"}}""";
        var host = new Plugin();
        host.Config.Bind("GoodGame", "ChannelId", "42", "");
        host.Config.Bind("GoodGame", "DEBUG", debug, "");
        host.Config.Bind("GoodGame", "InteractionKeywords", "буря", "");
        var price = host.Config.Bind("Actions", "RandomBuff", 67, "");
        host.Config.Bind("Actions", "RandomDebuff", 68, "");
        Invoke(host, "Awake");
        var game = GameController.Instance = new GameController();
        var services = game.GameServices;
        var clock = (Eremite.Services.TimeScaleService)services.TimeScaleService;
        var queue = services.StateService.HookedEffects;
        var count = WebsocketClient.Started.Count;
        Invoke(null, "RegisterTemporaryEffects", services);
        Invoke(null, "HookEveryGameStart", game);
        IsolatePair(game);
        Wait(() => WebsocketClient.Started.Count > count, "random chat");
        var socket = WebsocketClient.Started.Last();
        socket.Receive("""{"type":"welcome","data":{"protocolVersion":2}}""");
        socket.Receive("""{"type":"success_join","data":{"channel_id":"42"}}""");
        var before = GameBridge.Notifications;
        void Tick() => Invoke(host, "Update");
        var up = debug ? command : payment;
        var down = up.Replace("67", "68");
        if (!debug) socket.Receive(command);
        socket.Receive(up.Replace("буря", "буряков"));
        Tick();
        Check(GameBridge.Notifications == before && queue.toAdd.Count == 0, "random: DEBUG and keyword gate");
        clock.Locked = clock.Paused = true;
        socket.Receive(up); socket.Receive(up); Tick();
        Check(GameBridge.Notifications == before && queue.toAdd.Count == 0, "random: blocked");
        price.Value = 0;
        clock.Locked = false; Tick();
        price.Value = 67;
        var boost = (TemporaryEffectModel)services.GameModelService.GetEffect("ATS.GG-Integration.ProductionBoost.v1");
        Check(GameBridge.Notifications == before + 2 && boost.Applies == 1 &&
            GameBridge.LastNews == "guest благословил поселение" && ReferenceEquals(GameBridge.LastIcon, boost.GetIcon()) &&
            GameBridge.LastTooltip == "Доброе здравие · добавлено 180 с\nРегулярные ванны улучшают самочувствие. Скорость производства увеличена: 25%.",
            "random: payment pair retains admitted action at x0, single contribution and extension");
        if (queue.toAdd.Count == 0) { Invoke(host, "OnDestroy"); return; }
        var record = queue.toAdd.Single(r => r.isRemovalHook);
        Check(record.hooks[0].currentFloatAmount == -180, "random: exactly 180 added");
        const string name = "ATS.GG-Integration.ProductionSlowdown.v1";
        var slow = (TemporaryEffectModel)services.GameModelService.GetEffect(name);
        var icon = slow.overrideIcon;
        slow.overrideIcon = null;
        socket.Receive(down); Tick();
        Check(GameBridge.LastNews == "guest попытался проклясть поселение" &&
            GameBridge.LastTooltip == "Сейчас нет доступных отрицательных эффектов.", "random: empty negative pool");
        clock.Locked = true;
        socket.Receive(down); Tick();
        slow.overrideIcon = icon;
        clock.Locked = false; Tick();
        Check(GameBridge.Notifications == before + 4 && GameBridge.LastNews == "guest проклял поселение" &&
            GameBridge.LastTooltip == "Перегрев · 180 с\nПроизводство замедляется: 25%." &&
            ReferenceEquals(GameBridge.LastIcon, slow.GetIcon()) && services.PerksService.Visible.Count == 2 &&
            services.StateService.Effects.globalProductionRateBonus == 0, "random: restored art allows simultaneous opposite payment");
        boost.Remove(record.contextType, record.contextModel, record.contextId);
        socket.Receive(up); Tick();
        Check(GameBridge.LastNews == "guest попытался благословить поселение" &&
            GameBridge.LastTooltip == "Сейчас нет доступных положительных эффектов.", "random: empty positive pool");
        queue.toAdd.RemoveAll(r => r.model == boost.Name); queue.toRemove.Clear(); Tick();
        record = queue.toAdd.Single(r => r.isRemovalHook);
        GameBridge.FailNews = true;
        socket.Receive(down); Tick();
        GameBridge.FailNews = false;
        clock.Locked = true;
        socket.Receive(down); Tick();
        host.Config.Bind("GoodGame", "Enable", true, "").Value = false;
        clock.Locked = false; Tick();
        Check(record.hooks[0].currentFloatAmount == -180 && slow.Applies == 1 && GameBridge.Notifications == before + 5,
            "random: news failure does not retry, disabling drops pending command only");
        Invoke(host, "OnDestroy");
        host = new Plugin();
        host.Config.Bind("GoodGame", "Enable", false, "");
        Invoke(host, "Awake");
        game = GameController.Instance = new GameController();
        services = game.GameServices;
        services.StateService.Effects.globalProductionRateBonus = -0.25f;
        services.StateService.HookedEffects.activeEffects.Add(record);
        Invoke(null, "RegisterTemporaryEffects", services);
        Invoke(null, "HookEveryGameStart", game); Tick();
        Check(services.PerksService.Visible.GetValueOrDefault(name) == 1 && GameBridge.Notifications == before + 5 &&
            services.StateService.Effects.globalProductionRateBonus == -0.25f, "random: restore HUD without payment or news");
        slow = (TemporaryEffectModel)services.GameModelService.GetEffect(name);
        slow.Remove(record.contextType, record.contextModel, record.contextId);
        services.StateService.HookedEffects.activeEffects.Clear();
        services.StateService.HookedEffects.toRemove.Clear(); Tick();
        IsolatePair(game);
        slow.SkipTimer = true;
        var partial = DonationCatalog.Get(GameAction.RandomDebuff).Execute(host.SettlementCommands());
        Check(partial.Status == ActionStatus.Partial && GameNotifications.Publish(GameAction.RandomDebuff, partial, "guest") &&
            GameBridge.LastNews == "guest попытался проклясть поселение" &&
            GameBridge.LastTooltip == "Перегрев. Не удалось подтвердить действие эффекта целиком." &&
            slow.Applies == 1 && !services.PerksService.HasPerk(name), "random: partial is not an empty pool or a second draw");
        Invoke(host, "OnDestroy");
    }

    static void GiantsDonation(bool debug)
    {
        const string name = "ATS.GG-Integration.Giants.v1";
        const string command = """{"type":"message","data":{"channel_id":"42","user_id":8,"user_name":"guest","message_id":55,"text":"!donate 66"}}""";
        const string payment = """{"type":"payment","data":{"channel_id":"42","amount":"66","userName":"guest"}}""";
        var host = new Plugin();
        host.Config.Bind("GoodGame", "ChannelId", "42", "");
        host.Config.Bind("GoodGame", "DEBUG", debug, "");
        host.Config.Bind("Actions", "Giants", 66, "");
        Invoke(host, "Awake");
        var game = GameController.Instance = new GameController();
        var services = game.GameServices;
        var clock = (Eremite.Services.TimeScaleService)services.TimeScaleService;
        var queue = services.StateService.HookedEffects;
        Eremite.Characters.Villagers.Villager Spawn(int id, bool alive = true)
        {
            var v = services.VillagersService.Villagers[id] = new() { state = new() { id = id, isAlive = alive } };
            services.StateService.Actors.villagers.Add(v.state);
            v.view.animator.transform.parent = v.transform;
            return v;
        }
        var a = Spawn(1);
        var b = Spawn(2);
        var dead = Spawn(3, false);
        float Size(Eremite.Characters.Villagers.Villager v) => v.view.animator.transform.localScale.x;
        var count = WebsocketClient.Started.Count;
        Invoke(null, "RegisterTemporaryEffects", services);
        Invoke(null, "HookEveryGameStart", game);
        Wait(() => WebsocketClient.Started.Count > count, "giants chat");
        var socket = WebsocketClient.Started.Last();
        socket.Receive("""{"type":"welcome","data":{"protocolVersion":2}}""");
        socket.Receive("""{"type":"success_join","data":{"channel_id":"42"}}""");
        if (!debug)
        {
            socket.Receive(command);
            Invoke(host, "Update");
            Check(queue.toAdd.Count == 0 && Size(a) == 1, "giants: chat cannot simulate payment with DEBUG off");
        }
        clock.Locked = clock.Paused = true;
        socket.Receive(debug ? command : payment);
        Invoke(host, "Update");
        Check(queue.toAdd.Count == 0 && Size(a) == 1, "giants: locked time defers donation");
        clock.Locked = false;
        Invoke(host, "Update");
        Check(queue.toAdd.Count == 2 && queue.toAdd.All(x => x.model == name) && Size(a) == 2 && Size(b) == 2 &&
            Size(dead) == 1 && GameBridge.LastNews == "guest превратил жителей в великанов" && GameBridge.LastTooltip.Contains("180"),
            "giants: unlocked pause, settlement timer, all living villagers and news");
        var timer = (TemporaryEffectModel)services.GameModelService.GetEffect(name);
        var record = queue.toAdd.Single(x => x.isRemovalHook);
        Check(services.PerksService.Visible.GetValueOrDefault(name) == 1, "giants HUD: visible on confirmed start");
        Check(timer.GetIcon() != null && timer.label != null && timer.displayName?.key == "Великаны" &&
            timer.description?.key == "Все жители, включая новоприбывших, становятся вдвое больше. Они ходят на 20% быстрее и переносят на 50% больше груза, но скорость производства снижается на 10%." &&
            timer.hasRemovalDynamicStatePreview &&
            timer.removalDynamicPreviewText?.key == "Effect_RemovalStatePreview_Generic_TimeLeft" &&
            timer.removalStatePreviewArgs is [{ asTime: true, sourceIndex: 0,
                source: Eremite.Model.Effects.HookedStateTextArg.HookedStateTextSource.RemovalProgressLeftFloat }],
            "giants HUD: icon, text and timed removal preview");
        var icon = timer.GetIcon();
        Check(ReferenceEquals(icon, GameBridge.LastIcon), "giants: donation news uses the HUD icon");
        Check(icon?.texture is { width: 128, height: 128 } && icon.name == "GIANT", "giants HUD: embedded GIANT.png");
        Check(timer.rarity == Eremite.Model.EffectRarity.None && !timer.frameColorByPositive &&
            timer.GetTypeColor() == new UnityEngine.Color(1, 215f / 255, 0), "giants HUD: gold frame");
        T Stat<T>(string method, Eremite.Characters.Actor actor, T value, Eremite.Services.EffectsService service = null)
        {
            object[] args = [service ?? services.EffectsService, actor, value];
            Invoke(null, method, args);
            return (T)args[2];
        }
        var c = Spawn(4);
        Invoke(host, "Update");
        Check(Size(c) == 2 && Stat("GiantsSpeed", c, 10f) == 12 && Stat("GiantsCapacity", a, 5) == 8 &&
            Stat("GiantsCapacity", b, 8) == 12 && Stat("GiantsProduction", b, 10f) == 9,
            "giants: newcomers, movement +20%, capacity +50% rounded up, production -10%");
        Check(Stat("GiantsSpeed", dead, 10f) == 10 && Stat("GiantsCapacity", new(), 5) == 5 &&
            Stat("GiantsProduction", null, 10f) == 10 && Stat("GiantsSpeed", a, 10f, new()) == 10,
            "giants: not dead, non-villager, vacant or foreign settlement");
        queue.activeEffects.AddRange(queue.toAdd); queue.toAdd.Clear();
        record.hooks = [new() { currentFloatAmount = 45 }];
        GameBridge.FailNews = debug;
        socket.Receive(payment);
        Invoke(host, "Update");
        GameBridge.FailNews = false;
        if (!debug)
            Check(GameBridge.LastTooltip.StartsWith("Добавлено 180 с.") && ReferenceEquals(icon, GameBridge.LastIcon),
                "giants: repeated payment with DEBUG off publishes extension and icon");
        Check(record.hooks[0].currentFloatAmount == -135 && queue.toAdd.Count == 0 && Size(c) == 2 && timer.Applies == 1,
            "giants: payment extends 135 remaining seconds to 315 without stacking or replay on news failure");
        Check(services.PerksService.Visible.GetValueOrDefault(name) == 1, "giants HUD: extension does not stack");
        record.hooks[0].currentFloatAmount += 5;
        host.Config.Bind("GoodGame", "ChannelId", "42", "").Value = "43";
        b.state.isAlive = false;
        Invoke(host, "Update");
        Check(Size(a) == 2 && Size(b) == 1 && record.hooks[0].currentFloatAmount == -130 && Stat("GiantsCapacity", c, 6) == 9,
            "giants: channel change keeps timer; death restores only one villager");
        timer.Remove(record.contextType, record.contextModel, record.contextId);
        Check(!services.PerksService.HasPerk(name), "giants HUD: removed on expiry");
        var previous = host.SettlementCommands();
        Check(previous.StartGiants().Status == ActionStatus.NoTarget && queue.toAdd.Count == 0,
            "giants: pending removal cannot start a second timer");
        Check(Size(a) == 1 && Size(c) == 1 && Stat("GiantsCapacity", c, 6) == 6 && Stat("GiantsSpeed", a, 10f) == 10 &&
            Stat("GiantsProduction", c, 10f) == 10 && queue.toRemove.Count == 1, "giants: expiry restores visuals and stats");
        Invoke(host, "OnDestroy");
        Check(icon?.DestroyCount == 1 && icon.texture?.DestroyCount == 1 &&
            Eremite.Services.Serviceable.Settings.effects[0].overrideIcon.DestroyCount == 0, "giants HUD: release only owned art");
        Check(DonationCatalog.Get(GameAction.Giants).Execute(previous).Status == ActionStatus.Unavailable, "giants: no stale settlement");
        Check(DonationCatalog.Get(GameAction.Strike).Execute(previous).Status == ActionStatus.Unavailable, "strike: no stale settlement");

        host = new Plugin();
        host.Config.Bind("GoodGame", "Enable", false, "");
        Invoke(host, "Awake");
        game = GameController.Instance = new GameController();
        services = game.GameServices;
        queue = services.StateService.HookedEffects;
        queue.activeEffects.Add(record);
        a = Spawn(1);
        var notices = GameBridge.Notifications;
        Invoke(null, "RegisterTemporaryEffects", services);
        Invoke(null, "HookEveryGameStart", game);
        timer = (TemporaryEffectModel)services.GameModelService.GetEffect(name);
        Check(Size(a) == 2 && Stat("GiantsSpeed", a, 10f) == 12 && timer.Applies == 0 && record.hooks[0].currentFloatAmount == -130 &&
            notices == GameBridge.Notifications, "giants: restore active roster and stats without chat, news or reapplication");
        Check(services.PerksService.Visible.GetValueOrDefault(name) == 1, "giants HUD: old save without perk repaired");
        timer.Remove(record.contextType, record.contextModel, record.contextId);
        queue.activeEffects.Clear(); queue.toRemove.Clear();
        Invoke(host, "Update");
        a.state.isAlive = false;
        var current = host.SettlementCommands();
        Check(previous.StartGiants().Status == ActionStatus.Unavailable && previous.StartRandom(EffectCategory.Buff).Status == ActionStatus.Unavailable,
            "routing: previous owner cannot grant in replacement settlement");
        Check(current.StartGiants().Status == ActionStatus.NoTarget, "giants: no live residents");
        a.state.isAlive = true;
        timer.SkipTimer = true;
        Check(current.StartGiants().Status == ActionStatus.Partial && Size(a) == 1 && Stat("GiantsSpeed", a, 10f) == 10,
            "giants: partial native launch cannot strand modifiers");
        Check(!services.PerksService.HasPerk(name), "giants HUD: partial start leaves no icon");
        queue.toAdd.Clear(); timer.SkipTimer = false;
        Draw(host, UnityEngine.EventType.KeyDown);
        Draw(host, UnityEngine.EventType.KeyUp);
        Check(UnityEngine.GUI.Buttons.Count == 6 && UnityEngine.GUI.Buttons.Contains("Каталог A/B/P/M"), "panel: only catalog beside session controls");
        Draw(host, click: "Каталог A/B/P/M");
        Check(!UnityEngine.GUI.Buttons.Any(b => b.EndsWith("· 30 с")), "panel: no legacy probes inside catalog");
        Draw(host, click: "Великаны (180 с)");
        Invoke(host, "Update");
        Check(Size(a) == 2 && queue.toAdd.Count == 2 && current.StartGiants().Status == ActionStatus.Applied && queue.toAdd.Count == 2,
            "giants: offline test button and same-frame repeat share a single queued timer");
        Check(current.StartGiants().Status == ActionStatus.Applied && queue.toAdd.Single(x => x.isRemovalHook).hooks?[0].currentFloatAmount == -360,
            "giants: three same-frame starts grant 540 seconds");
        Invoke(host, "OnDestroy");
        Check(Size(a) == 1, "giants: unload restores all scales");
    }

    static void GiantTimer()
    {
        const string name = "ATS.GG-Integration.Giant.v1";
        const Eremite.Model.Effects.EffectContextType context = Eremite.Model.Effects.EffectContextType.Villager;
        var host = new Plugin();
        host.Config.Bind("GoodGame", "Enable", false, "");
        Invoke(host, "Awake");
        var game = GameController.Instance = new GameController();
        var services = game.GameServices;
        var state = services.StateService;
        var actors = state.Actors.villagers;
        var villagers = services.VillagersService.Villagers;
        var queue = state.HookedEffects;
        var scale = new UnityEngine.Vector3(1, 0.75f, 1.5f);
        var target = new Eremite.Characters.Villagers.VillagerState { id = 42, profession = "worker", carriedGood = "wood" };
        Eremite.Characters.Villagers.Villager Spawn(Eremite.Characters.Villagers.VillagerState actor)
        {
            var villager = villagers[actor.id] = new() { state = actor };
            villager.view.animator.transform.parent = villager.transform;
            villager.view.animator.transform.localScale = scale;
            return villager;
        }
        actors.Add(new() { id = 1, isAlive = false });
        var dead = Spawn(actors[0]);
        actors.Add(target);
        var first = Spawn(target);
        var visual = first.view.animator.transform;
        first.view.animator.transform = first.transform;
        Invoke(null, "RegisterTemporaryEffects", services);
        Invoke(null, "HookEveryGameStart", game);
        Draw(host, UnityEngine.EventType.KeyDown);
        Draw(host, UnityEngine.EventType.KeyUp);
        void Start() { RequestDiagnostic(host, TemporaryProbe.Giant); Invoke(host, "Update"); }
        Start();
        Check(queue.toAdd.Count == 0, "giant: reject dead and root animators");
        first.view.animator.transform = visual;
        Start();
        Start();
        Check(queue.toAdd.Count == 2 && queue.toAdd.All(x => x.contextId == 42 && x.contextType == context && x.model == name) &&
            visual.localScale == scale * 2 && dead.view.animator.transform.localScale == scale &&
            first.transform.localScale == new UnityEngine.Vector3(1, 1, 1) && ((Eremite.Services.State)state).LastId == 0,
            "giant: scale only a living visual once; native Villager ID, no repeat");
        var timer = (TemporaryEffectModel)services.GameModelService.GetEffect(name);
        first.view = null;
        Invoke(host, "Update");
        Check(visual.localScale == scale, "giant: release old visual while hidden");
        var replacement = Spawn(target).view.animator.transform;
        Invoke(host, "Update");
        Invoke(host, "Update");
        Check(replacement.localScale == scale * 2 && target.carriedGood == "wood" && target.profession == "worker",
            "giant: rebind replacement for same state, preserve cargo and profession");
        replacement.localScale = scale * 3;
        Invoke(host, "Update");
        timer.Remove(context, "", 42);
        Check(replacement.localScale == scale * 3 && queue.toRemove.Count == 1, "giant: preserve later external scale");
        queue.toAdd.Clear(); queue.toRemove.Clear();
        Invoke(host, "Update");
        Start();
        Check(replacement.localScale == scale * 6, "giant: new timer takes current nonuniform scale as baseline");
        timer.Remove(context, "", 42);
        Check(replacement.localScale == scale * 3, "giant: normal expiry restores owned scale immediately");
        queue.toAdd.Clear(); queue.toRemove.Clear();
        Invoke(host, "Update");
        timer.SkipTimer = true;
        Start();
        Check(replacement.localScale == scale * 3 && timer.Session.Find(name, 42) == null,
            "giant: no stranded scale when native timer creation fails");
        timer.SkipTimer = false;
        queue.toAdd.Clear();
        Start();
        Check(replacement.localScale == scale * 6, "giant: visual active before death");
        target.isAlive = false;
        Invoke(host, "Update");
        var other = Spawn(new() { id = 42 }).view.animator.transform;
        Invoke(host, "Update");
        Check(replacement.localScale == scale * 3 && other.localScale == scale, "giant: death releases visual without retargeting");
        Invoke(host, "OnDestroy");

        host = new Plugin();
        Invoke(host, "Awake");
        game = GameController.Instance = new GameController();
        services = game.GameServices;
        villagers = services.VillagersService.Villagers;
        actors = services.StateService.Actors.villagers;
        actors.Add(new() { id = 42 });
        actors.Add(new() { id = 43 });
        var bystander = Spawn(actors[1]).view.animator.transform;
        queue = services.StateService.HookedEffects;
        queue.activeEffects.Add(new() { model = name, contextId = 42, contextType = context, contextModel = "",
            isRemovalHook = true, hooks = [new() { currentFloatAmount = 12 }] });
        Invoke(null, "RegisterTemporaryEffects", services);
        Invoke(null, "HookEveryGameStart", game);
        var restored = Spawn(actors[0]).view.animator.transform;
        Invoke(host, "Update"); Invoke(host, "Update");
        Check(restored.localScale == scale * 2 && bystander.localScale == scale && queue.activeEffects.Single().hooks[0].currentFloatAmount == 12,
            "giant: delayed view on reload resumes original ID and progress");
        actors.RemoveAt(0);
        villagers.Remove(42);
        Invoke(host, "Update");
        Check(restored.localScale == scale && bystander.localScale == scale, "giant: departure leaves other villagers untouched");
        var savedTimer = (TemporaryEffectModel)services.GameModelService.GetEffect(name);
        Check(savedTimer.TryStart(context, 43) == TimerResult.Started && bystander.localScale == scale * 2,
            "giant: explicit new start for another actor");
        Invoke(host, "OnDestroy");
        Check(bystander.localScale == scale, "giant: session teardown restores owned visuals");
    }

    static void RandomEffects()
    {
        const Eremite.Model.Effects.EffectContextType villager = Eremite.Model.Effects.EffectContextType.Villager;
        var source = TemporaryDefinitions.Catalog;
        var plus = source.Current("ProductionBoost");
        var minus = source.Current("ProductionSlowdown");
        var calls = 0;
        double Roll() { calls++; return 0.6; }
        var game = GameController.Instance = new GameController();
        var services = game.GameServices;
        var models = services.GameModelService;
        var state = (Eremite.Services.State)services.StateService;
        var queue = state.HookedEffects;
        using (var live = new TemporaryRegistration(models, new TemporaryEffectCatalog(() => plus, () => minus)))
        {
            live.Register();
            Check(live.StartRandom(EffectCategory.Buff, Roll).Status == ActionStatus.Unavailable, "draw: missing session");
            live.Bind(state);
            Check(live.StartRandom(EffectCategory.Mixed, Roll).Status == ActionStatus.NoTarget && state.LastId == 0,
                "draw: no mixed fallback");
            var first = live.StartRandom(EffectCategory.Buff, Roll);
            Check(first.Status == ActionStatus.Applied && first.Subject.Contains("Доброе здравие") && first.Icon != null &&
                state.Effects.globalProductionRateBonus == 0.25f && queue.toAdd.Count == 2, "draw: live buff only");
            if (first.Status != ActionStatus.Applied) return;
            var timer = (TemporaryEffectModel)models.GetEffect(plus.Definition.Name);
            var record = queue.toAdd.Single(r => r.isRemovalHook);
            Check(live.StartRandom(EffectCategory.Buff, Roll).Status == ActionStatus.Applied && timer.Applies == 1 &&
                record.hooks[0].currentFloatAmount == -180 && state.LastId == 1, "draw: exact single extension");
            record.hooks[0].currentFloatAmount = 180;
            Check(live.StartRandom(EffectCategory.Buff, Roll).Status == ActionStatus.NoTarget, "draw: expired is not extendable");
            timer.Remove(record.contextType, record.contextModel, record.contextId);
            Check(live.StartRandom(EffectCategory.Buff, Roll).Status == ActionStatus.NoTarget, "draw: pending removal of same ID");
            Check(live.StartRandom(EffectCategory.Debuff, Roll).Status == ActionStatus.Applied &&
                state.Effects.globalProductionRateBonus == -0.25f && calls == 0, "draw: debuff during buff cleanup");
        }

        game = GameController.Instance = new GameController();
        services = game.GameServices; models = services.GameModelService;
        state = (Eremite.Services.State)services.StateService;
        queue = state.HookedEffects;
        var impact = new CountImpact();
        var ready = true;
        int? appliedTo = null;
        TemporaryEffectEntry Custom(string id, int version, bool enabled, EffectCategory category) => new(
            new(id, version, 30, villager, (_, _) => ready ? TargetAvailability.Ready : TargetAvailability.Gone,
                (_, target) => { appliedTo = target; return impact; }, enabled), category, EffectRepeat.Exclude,
            new(id, "detail", "Workers carry more for Tablets", source: EffectIconSource.Native), random: enabled);
        var current = Custom("Custom", 2, true, EffectCategory.Buff);
        var catalog = new TemporaryEffectCatalog(() => Custom("Custom", 1, false, EffectCategory.Buff), () => current,
            () => Custom("Mixed", 1, true, EffectCategory.Mixed), () => Custom("Missing", 1, true, EffectCategory.Buff),
            () => plus, () => minus, () => source.Saved("ATS.GG-Integration.Production.v1"), () => source.Current("WorkshopTempo"));
        models.dynamicEffects.Add("ATS.GG-Integration.Missing.v1", new Eremite.Model.EffectModel());
        using var reg = new TemporaryRegistration(models, catalog);
        reg.Register(); reg.Bind(state);
        foreach (var id in new[] { 11, 12, 13 }) state.Actors.villagers.Add(new() { id = id });
        var native = (TemporaryEffectModel)models.GetEffect(plus.Definition.Name);
        Check(reg.StartRandom(EffectCategory.Buff, () => throw new InvalidOperationException("draw")).Status == ActionStatus.Failed &&
            state.LastId == 0 && queue.toAdd.Count == 0, "draw: source failure releases guard without launching");
        var afterTarget = new Queue<double>([0, 0.1]);
        var lost = reg.StartRandom(EffectCategory.Buff, () =>
        {
            var value = afterTarget.Dequeue();
            if (afterTarget.Count == 0) state.Actors.villagers[0].isAlive = false;
            return value;
        });
        Check(lost.Status == ActionStatus.NoTarget && afterTarget.Count == 0 && queue.toAdd.Count == 0 && impact.Applies == 0,
            "draw: lost chosen villager not replaced by surviving targets");
        state.Actors.villagers[0].isAlive = true;
        var result = reg.StartRandom(EffectCategory.Buff, () => { calls++; ready = false; return 0; });
        Check(result.Status == ActionStatus.NoTarget && calls == 1 && state.LastId == 0 && queue.toAdd.Count == 0 &&
            impact.Applies == 0 && native.Applies == 0, "draw: lost target cannot reroll another effect");
        ready = true; calls = 0;
        native.AfterImpact = () => throw new InvalidOperationException("after native impact");
        Check(reg.StartRandom(EffectCategory.Buff, Roll).Status == ActionStatus.Partial && calls == 1 && native.Applies == 1 &&
            impact.Applies == 0 && state.Effects.globalProductionRateBonus == 0, "draw: three targets still one ticket, no retry after partial");
        native.AfterImpact = null;
        var rolls = new Queue<double>([0.49, 0.99]);
        Check(reg.StartRandom(EffectCategory.Buff, rolls.Dequeue).Status == ActionStatus.Applied && rolls.Count == 0 &&
            appliedTo == 13 && impact.Applies == 1 && queue.toAdd.All(x => x.model == current.Definition.Name),
            "draw: current custom version, target chosen after ID");
        state.Actors.villagers.RemoveAll(x => x.id != 13);
        calls = 0;
        Check(reg.StartRandom(EffectCategory.Buff, Roll).Status == ActionStatus.Applied && calls == 0 && native.Applies == 2 &&
            impact.Applies == 1, "draw: occupied target excluded before weight normalization");
        var pending = queue.toAdd.Single(r => r.model == plus.Definition.Name && r.isRemovalHook);
        state.Actors.villagers.Add(new() { id = 14 });
        Check(reg.StartRandom(EffectCategory.Buff, () => 0).Status == ActionStatus.Applied && appliedTo == 14 &&
            pending.hooks == null && native.Applies == 2, "draw: losing extendable candidate does not change progress");
    }

    static void ProductionPair()
    {
        const Eremite.Model.Effects.EffectContextType none = Eremite.Model.Effects.EffectContextType.None;
        var assets = Eremite.Services.Serviceable.Settings.effects;
        var up = new Eremite.Model.EffectModel { name = "Institution Global Production Rate", overrideIcon = new(), label = new() };
        var down = new Eremite.Model.EffectModel { name = "TEST Plague of Mosquito", overrideIcon = new(), label = new() };
        foreach (bool positive in new[] { true, false })
        {
            var game = GameController.Instance = new GameController();
            var services = game.GameServices;
            var models = services.GameModelService;
            using var registration = new TemporaryRegistration(models);
            Eremite.Services.Serviceable.Settings.effects = [assets[0], up, down];
            try { registration.Register(); } finally { Eremite.Services.Serviceable.Settings.effects = assets; }
            registration.Bind(services.StateService);
            string Key(bool buff) => "ATS.GG-Integration." + (buff ? "ProductionBoost" : "ProductionSlowdown") + ".v1";
            var key = Key(positive);
            Check(models.dynamicEffects.ContainsKey(key), "pair: registered " + key);
            if (!models.dynamicEffects.ContainsKey(key)) continue;
            TemporaryEffectModel Get(string name) => (TemporaryEffectModel)models.GetEffect(name);
            var model = Get(key);
            var opposite = Get(Key(!positive));
            var queue = services.StateService.HookedEffects;
            var effects = services.StateService.Effects;
            var perks = services.PerksService.Visible;
            var art = positive ? up : down;
            var color = model.GetTypeColor();
            Check(model.GetIcon() == art.overrideIcon && (positive ? color.g > color.r : color.r > color.g) &&
                model.DisplayName == (positive ? "Доброе здравие" : "Перегрев") && model.isPositive == positive,
                "pair: named art, title and frame " + key);
            model.overrideIcon = null;
            Check(model.TryStart(none) == TimerResult.Unchanged && queue.toAdd.Count == 0 && model.Applies == 0,
                "pair: no invisible launch " + key);
            model.overrideIcon = art.overrideIcon;
            registration.RequestProbe(Enum.Parse<TemporaryProbe>(positive ? "ProductionBoost" : "ProductionSlowdown"));
            registration.Update();
            var delta = positive ? 0.25f : -0.25f;
            Check(model.TryStart(none) == TimerResult.Extended && effects.globalProductionRateBonus == delta &&
                model.removalHooks.Single() is Eremite.Model.Effects.GameTimePassedHook { seconds: 180 } && queue.toAdd.Single(r => r.isRemovalHook).hooks[0].currentFloatAmount == -180 &&
                perks.Single().Key == key && perks[key] == 1, "pair: panel and queued extension " + key);
            var record = queue.toAdd.Single(r => r.isRemovalHook);
            var giants = Get("ATS.GG-Integration.Giants.v1");
            Check(giants.TryStart(none) == TimerResult.Started && perks.Count == 2 &&
                Math.Abs(registration.Giants.Production(1 + delta) - (positive ? 1.125f : 0.675f)) < 0.00001f, "pair: Giants " + key);
            effects.globalProductionRateBonus += 0.125f;
            Check(opposite.TryStart(none) == TimerResult.Started && perks.Count == 3 &&
                effects.globalProductionRateBonus == 0.125f, "pair: both signs and Giants preserve permanent bonus " + key);
            if (!perks.ContainsKey(opposite.Name)) return;
            model.Remove(record.contextType, record.contextModel, record.contextId);
            Check(effects.globalProductionRateBonus == 0.125f - delta && perks.Count == 2 && perks.ContainsKey(giants.Name) &&
                opposite.TryStart(none) == TimerResult.Extended, "pair: surviving effect extends independently " + key);
            queue.toAdd.RemoveAll(r => r.model == key); queue.toRemove.Clear(); registration.Update();
            Check(opposite.Applies == 1 && effects.globalProductionRateBonus == 0.125f - delta,
                "pair: no duplicate after expiry " + key);
            registration.Dispose();
            using var missing = new TemporaryRegistration(models);
            Eremite.Services.Serviceable.Settings.effects = [];
            try { missing.Register(); } finally { Eremite.Services.Serviceable.Settings.effects = assets; }
            missing.Bind(services.StateService);
            var restored = Get(Key(!positive));
            var saved = queue.toAdd.Single(r => r.model == restored.Name && r.isRemovalHook);
            Check(restored.TryStart(none) == TimerResult.Unchanged && restored.Applies == 0 && !perks.ContainsKey(restored.Name),
                "pair: absent game art prevents extension " + key);
            restored.Remove(saved.contextType, saved.contextModel, saved.contextId);
            Check(effects.globalProductionRateBonus == 0.125f, "pair: saved delta expires without art " + key);
        }
    }

    static void CompositeTimers()
    {
        HudFailures();
        const Eremite.Model.Effects.EffectContextType none = Eremite.Model.Effects.EffectContextType.None;
        var game = GameController.Instance = new GameController();
        var services = game.GameServices;
        var models = services.GameModelService;
        using var registration = new TemporaryRegistration(models);
        registration.Register();
        registration.Bind(services.StateService);
        TemporaryEffectModel Get(string id) => (TemporaryEffectModel)models.GetEffect($"ATS.GG-Integration.{id}.v1");
        var rate = services.StateService.Effects;
        rate.globalProductionRateBonus = 0.5f;
        var old = Get("Production");
        old.BetweenImpacts = () => throw new InvalidOperationException("between children");
        Check(old.TryStart(none) == TimerResult.Partial && rate.globalProductionRateBonus == 0.5f && old.Session.Active(old.Name) == null,
            "parts: never subtract an unapplied native contribution");
        old.BetweenImpacts = null;
        old.AfterImpact = () => { rate.globalProductionRateBonus += 0.125f; throw new InvalidOperationException("after rate"); };
        Check(old.TryStart(none) == TimerResult.Partial && rate.globalProductionRateBonus == 0.625f && old.Session.Active(old.Name) == null,
            "parts: compensate only our delta and preserve concurrent bonus");
        var tempo = Get("WorkshopTempo");
        var giants = Get("Giants");
        var perks = services.PerksService.Visible;
        var art = Eremite.Services.Serviceable.Settings.effects[0];
        perks[art.Name] = 1;
        var queue = services.StateService.HookedEffects;
        tempo.Production.amount = 0.5f;
        Check(tempo.TryStart(none) == TimerResult.Unchanged && tempo.Applies == 0 && queue.toAdd.Count == 0,
            "parts: reject modified child before any impact");
        tempo.Production.amount = 0.25f;
        tempo.SkipTimer = true;
        Check(tempo.TryStart(none) == TimerResult.Partial && rate.globalProductionRateBonus == 0.625f && perks.Count == 1 && queue.toAdd.Count == 0,
            "parts: missing removal hook leaves neither bonus nor HUD");
        tempo.SkipTimer = false;
        Check(tempo.TryStart(none) == TimerResult.Started && giants.TryStart(none) == TimerResult.Started &&
            tempo.TryStart(none) == TimerResult.Extended && giants.TryStart(none) == TimerResult.Extended &&
            tempo.GetIcon() == art.overrideIcon && tempo.GetIcon() != giants.GetIcon() && tempo.GetTypeColor() == giants.GetTypeColor() &&
            tempo.DisplayName == "Доброе здравие" && tempo.hasRemovalDynamicStatePreview && rate.globalProductionRateBonus == 0.875f,
            "HUD: independent sprites, frames, titles and extensions");
        var saved = queue.toAdd.ToArray();
        registration.Dispose();
        perks.Remove(tempo.Name);
        using var restored = new TemporaryRegistration(models);
        restored.Register();
        restored.Bind(services.StateService);
        tempo = Get("WorkshopTempo"); giants = Get("Giants");
        tempo.RestoreSaved(); giants.RestoreSaved();
        Check(perks.Count == 3 && perks[tempo.Name] == 1 && perks[giants.Name] == 1 && perks[art.Name] == 1 &&
            rate.globalProductionRateBonus == 0.875f && tempo.Applies == 0 && art.overrideIcon.DestroyCount == 0,
            "HUD: saved and absent perk reconciled once without replay or original stacks");
        foreach (var timer in new[] { tempo, giants })
        {
            var record = saved.Single(x => x.model == timer.Name && x.isRemovalHook);
            timer.Remove(record.contextType, record.contextModel, record.contextId);
            timer.Remove(record.contextType, record.contextModel, record.contextId);
            Check(!perks.ContainsKey(timer.Name) && perks.ContainsKey(giants.Name) == (timer == tempo) &&
                perks[art.Name] == 1 && rate.globalProductionRateBonus == 0.625f, "HUD: independent removal " + timer.Name);
        }
        restored.Dispose();
        var fallback = new TemporaryEffectModel();
        fallback.Art.Configure(fallback, new("Test", "Test", "missing.png"));
        fallback.Art.Dispose();
        Check(fallback.overrideIcon == art.overrideIcon && art.overrideIcon.DestroyCount == 0, "HUD: missing PNG borrows native art");
        var created = new List<UnityEngine.ScriptableObject>();
        UnityEngine.ScriptableObject.Created = created.Add;
        UnityEngine.ScriptableObject.BeforeCreate = type => { if (type == typeof(TemporaryProductionModel)) throw new InvalidOperationException("child"); };
        using var broken = new TemporaryRegistration(models);
        try { broken.Register(); }
        finally { UnityEngine.ScriptableObject.BeforeCreate = null; UnityEngine.ScriptableObject.Created = null; }
        Check(models.dynamicEffects.Count == TemporaryDefinitions.Catalog.Entries.Count - 4 && Get("Giants") != null && art.overrideIcon.DestroyCount == 0 &&
            created.Count(x => x.DestroyCount == 1) == 8 && created.All(x => x.DestroyCount <= 1),
            "parts: failed child creation isolates only affected entries");
    }

    static void ProductionTimer()
    {
        const string name = "ATS.GG-Integration.ProductionBoost.v1";
        const string button = "Доброе здравие (180 с)";
        var host = new Plugin();
        host.Config.Bind("GoodGame", "Enable", false, "");
        Invoke(host, "Awake");
        var game = GameController.Instance = new GameController();
        var services = game.GameServices;
        Invoke(null, "RegisterTemporaryEffects", services);
        Invoke(null, "HookEveryGameStart", game);
        Draw(host, UnityEngine.EventType.KeyDown);
        Draw(host, UnityEngine.EventType.KeyUp);
        Draw(host, click: "Каталог A/B/P/M");
        Draw(host, click: button);
        var clock = (Eremite.Services.TimeScaleService)services.TimeScaleService;
        clock.Locked = true;
        Invoke(host, "Update");
        clock.Locked = false;
        var queue = services.StateService.HookedEffects;
        Check(queue.toAdd.Count == 0, "production: recheck lock after panel click");
        Draw(host, click: button);
        Invoke(host, "Update");
        var timer = (TemporaryEffectModel)services.GameModelService.GetEffect(name);
        Check(queue.toAdd.Count == 2 && queue.toAdd.All(x => x.model == name) &&
            timer.instantEffects is [{ IsPerk: false }, TemporaryProductionModel { IsPerk: false, amount: 0.25f }],
            "production: panel starts a distinct non-perk timer without chat");
        Check(services.PerksService.Visible.Single().Key == name, "HUD: visible production boost");
        Draw(host, click: "Перегрев (180 с)");
        Invoke(host, "Update");
        Check(services.PerksService.Visible.Count == 2 && queue.toAdd.Count == 4,
            "HUD: panel shows both signs");
        RequestDiagnostic(host, TemporaryProbe.WorkshopTempo);
        Invoke(host, "Update");
        Check(services.PerksService.Visible.Count == 3 && services.StateService.Effects.globalProductionRateBonus == 0.25f,
            "HUD: additional buff can coexist with both signs");
        var image = new UnityEngine.UI.Image { sprite = new(), type = UnityEngine.UI.Image.Type.Sliced };
        var other = new Eremite.Model.EffectModel();
        var original = image.sprite;
        void BindFrame(Eremite.Model.EffectModel effect, bool disabled = false)
        {
            if (!disabled) image.color = effect.GetTypeColor();
            Invoke(null, "SetTemporaryFrame", effect, image, disabled);
        }
        BindFrame(other);
        Check(image.overrideSprite == original && image.type == UnityEngine.UI.Image.Type.Sliced, "frame: untouched native slot");
        BindFrame(timer);
        var frame = image.overrideSprite;
        Check(frame is { name: "Frame", texture: { width: 128, height: 128 } } && image.sprite == original &&
            image.type == UnityEngine.UI.Image.Type.Simple && image.color == new UnityEngine.Color(.25f,.82f,.32f), "frame: embedded green");
        BindFrame(services.GameModelService.GetEffect("ATS.GG-Integration.ProductionSlowdown.v1"));
        Check(image.overrideSprite == frame && image.color == new UnityEngine.Color(.95f,.22f,.18f), "frame: shared red");
        BindFrame(other);
        Check(image.overrideSprite == original && image.type == UnityEngine.UI.Image.Type.Sliced && image.color == other.GetTypeColor(), "frame: restore on reuse");
        var custom = image.overrideSprite = new UnityEngine.Sprite();
        BindFrame(services.GameModelService.GetEffect("ATS.GG-Integration.WorkshopTempo.v1"), true);
        Check(image.overrideSprite == frame && image.color == new UnityEngine.Color(1,215f/255,0), "frame: unspecified tint is gold");
        Invoke(host, "OnDestroy");
        Check(image.overrideSprite == custom && image.color == other.GetTypeColor() && image.type == UnityEngine.UI.Image.Type.Sliced &&
            frame.DestroyCount == 1 && frame.texture.DestroyCount == 1 && original.DestroyCount == 0, "frame: restore and free only shared art");
        Check(timer.Production.DestroyCount == 1 && timer.DestroyCount == 1, "production: dispose owned assets on exit");
    }

    sealed class TargetImpact : ITemporaryImpact
    {
        public int Restores;
        public void Apply() => throw new InvalidOperationException();
        public void Restore() => Restores++;
        public void Remove() { }
        public void Dispose() { }
    }

    sealed class CountImpact : ITemporaryImpact
    {
        public int Applies, Restores, Removes;
        public void Apply() => Applies++;
        public void Restore() => Restores++;
        public void Remove() => Removes++;
        public void Dispose() { }
    }

    static void RepeatPolicy()
    {
        const Eremite.Model.Effects.EffectContextType none = Eremite.Model.Effects.EffectContextType.None;
        var game = GameController.Instance = new GameController();
        var services = game.GameServices;
        var state = (Eremite.Services.State)services.StateService;
        var queue = state.HookedEffects;
        var ready = true;
        var impact = new CountImpact();
        var def = new TemporaryEffectDefinition("Other", 2, 15, none,
            (_, _) => ready ? TargetAvailability.Ready : TargetAvailability.Waiting, (_, _) => impact);
        var old = new TemporaryEffectDefinition("Other", 1, 10, none, (_, _) => TargetAvailability.Waiting, (_, _) => new CountImpact(), false);
        var rival = new TemporaryEffectDefinition("Rival", 1, 30, none, (_, _) => TargetAvailability.Ready, (_, _) => new CountImpact());
        var hud = new EffectPresentation("Test", "Detail", "test.png");
        var catalog = new TemporaryEffectCatalog(() => new(def, EffectCategory.Buff, EffectRepeat.Extend, hud),
            () => new(old, EffectCategory.Buff, EffectRepeat.Exclude, hud),
            () => new(rival, EffectCategory.Debuff, EffectRepeat.Exclude, hud, conflicts: [def.Id]));
        using var session = new TemporaryEffects(state, def, old, rival);
        TemporaryEffectModel Model(TemporaryEffectDefinition definition)
        {
            var model = new TemporaryEffectModel { name = definition.Name, label = new(), overrideIcon = new() };
            model.Configure(definition, new TemporaryImpactModel(), catalog);
            services.GameModelService.Register(model);
            model.Session = session;
            return model;
        }
        var timer = Model(def);
        var other = Model(rival);
        var retired = Model(old);
        var waiting = new Eremite.Model.Effects.HookedEffectState { model = old.Name, contextModel = old.Name,
            contextId = 99, isRemovalHook = true, hooks = [new() { currentFloatAmount = 1 }] };
        queue.activeEffects.Add(waiting);
        retired.RestoreSaved();
        Check(timer.TryStart(none) == TimerResult.Conflict && state.LastId == 0, "repeat: waiting older version blocks new launch");
        queue.activeEffects.Clear(); retired.UpdateBindings();
        queue.toRemove.Add(new(rival.Name, 55));
        Check(timer.TryStart(none) == TimerResult.Conflict && state.LastId == 0, "repeat: reverse conflict in removal queue");
        queue.toRemove.Clear();
        if (state.LastId != 0) return;
        var nested = TimerResult.Started;
        timer.BeforeImpact = () => nested = other.TryStart(none);
        Check(timer.TryStart(none) == TimerResult.Started && other.TryStart(none) == TimerResult.Conflict &&
            timer.TryStart(none) == TimerResult.Extended && timer.TryStart(none) == TimerResult.Extended &&
            impact.Applies == 1 && state.LastId == 1 && queue.toAdd.Count == 2, "repeat: second model uses one timer before drain");
        Check(nested == TimerResult.Unchanged, "repeat: nested launch of another model rejected before reserve");
        if (queue.toAdd.Count != 2) return;
        var record = queue.toAdd.Single(x => x.isRemovalHook);
        var copy = new Eremite.Model.Effects.HookedEffectState { model = def.Name, contextModel = def.Name,
            contextId = 1, isRemovalHook = true, hooks = record.hooks };
        Check(timer.HasQueuedExtension(record) && !timer.HasQueuedExtension(copy) && record.hooks[0].currentFloatAmount == -30,
            "repeat: only the exact queued removal state bypasses PrepareState");
        queue.activeEffects.AddRange(queue.toAdd); queue.toAdd.Clear();
        Check(!timer.HasQueuedExtension(record), "repeat: active record is not a queued extension");
        ready = false;
        Check(timer.TryStart(none) != TimerResult.Extended && record.hooks[0].currentFloatAmount == -30,
            "repeat: extension rechecks availability");
        ready = true;
        queue.activeEffects.Add(copy);
        Check(timer.TryStart(none) != TimerResult.Extended && record.hooks[0].currentFloatAmount == -30,
            "repeat: ambiguous removal states are untouched");
        queue.activeEffects.Remove(copy);
        queue.activeEffects.Remove(record);
        queue.activeEffects.Add(copy);
        Check(timer.TryStart(none) != TimerResult.Extended && record.hooks[0].currentFloatAmount == -30,
            "repeat: same key cannot transfer a binding to a replacement record");
        queue.activeEffects.Remove(copy);
        queue.activeEffects.Add(record);
        foreach (var value in new[] { -float.MaxValue, float.NaN, float.NegativeInfinity, 15f })
        {
            record.hooks[0].currentFloatAmount = value;
            Check(timer.TryStart(none) != TimerResult.Extended && record.hooks[0].currentFloatAmount.Equals(value) && state.LastId == 1,
                "repeat: reject non-progressing or invalid extension " + value);
        }
        record.hooks[0].currentFloatAmount = -30;
        using var reload = new TemporaryEffects(state, def, rival);
        timer.Session = reload;
        timer.RestoreSaved();
        Check(impact.Restores == 1 && impact.Applies == 1 && timer.TryStart(none) == TimerResult.Extended &&
            record.hooks[0].currentFloatAmount == -45, "repeat: second model restores negative offset without reapplying");
        timer.Remove(record.contextType, "not the owner", record.contextId);
        Check(impact.Removes == 0 && queue.toRemove.Count == 0, "repeat: wrong removal context cannot consume our timer");
        timer.Remove(record.contextType, record.contextModel, record.contextId);
        queue.activeEffects.Clear(); queue.toRemove.Clear();
        Check(timer.TryStart(none) == TimerResult.Conflict && impact.Removes == 1, "repeat: binding pending release blocks launch");
        timer.UpdateBindings();
        other.Session = reload;
        copy.model = copy.contextModel = rival.Name;
        queue.activeEffects.Add(copy);
        other.RestoreSaved();
        Check(reload.Find(rival.Name, 1) == null && !other.HasQueuedExtension(copy), "repeat: non-extendable negative offset rejected");
        queue.activeEffects.Clear();
        waiting.model = waiting.contextModel = "ATS.GG-Integration.Other.v99";
        queue.toAdd.Add(waiting);
        Check(timer.TryStart(none) == TimerResult.Conflict && state.LastId == 1, "repeat: unknown saved version cannot overlap");
    }

    static void SavedTargets()
    {
        var game = GameController.Instance = new GameController();
        var state = game.GameServices.StateService;
        var queue = state.HookedEffects;
        var ready = false;
        var created = 0;
        const Eremite.Model.Effects.EffectContextType context = Eremite.Model.Effects.EffectContextType.Villager;
        var definition = new TemporaryEffectDefinition("Target", 1, 30, context,
            (_, id) => ready ? TargetAvailability.Ready : id == 2 ? TargetAvailability.Gone : TargetAvailability.Waiting,
            (_, _) => { created++; return new TargetImpact(); });
        var model = new TemporaryEffectModel { name = definition.Name };
        model.Configure(definition, new TemporaryImpactModel());
        game.GameServices.GameModelService.Register(model);
        using var session = new TemporaryEffects(state, definition);
        model.Session = session;
        Eremite.Model.Effects.HookedEffectState Entry(int id) => new()
        {
            model = definition.Name, contextId = id, contextType = context, contextModel = "",
            isRemovalHook = true, hooks = [new() { currentFloatAmount = 9 }]
        };
        queue.activeEffects.AddRange([Entry(1), Entry(2), Entry(3), Entry(4)]);
        model.RestoreSaved();
        model.UpdateBindings();
        Check(created == 0, "reload: wait without creating a replacement target");
        queue.toRemove.Add(new(definition.Name, 3));
        queue.activeEffects[3] = Entry(4);
        ready = true;
        model.UpdateBindings();
        model.UpdateBindings();
        var restored = session.Find(definition.Name, 1);
        Check(created == 1 && restored?.TargetId == 1 && ((TargetImpact)restored.Impact).Restores == 1 &&
            queue.activeEffects.Count == 4 && queue.toRemove.Count == 1,
            "reload: restore original target once, skip gone, expired and reused IDs");
    }

    static void SavedTimers()
    {
        const string name = "ATS.GG-Integration.Probe.v1";
        var host = new Plugin();
        host.Config.Bind("GoodGame", "Enable", false, "");
        Invoke(host, "Awake");
        var game = GameController.Instance = new GameController();
        var state = (Eremite.Services.State)game.GameServices.StateService;
        var queue = state.HookedEffects;
        Eremite.Model.Effects.HookedEffectState Entry(int id, bool removal = true) => new()
        {
            model = name, contextId = id, contextModel = name, isRemovalHook = removal,
            hooks = removal ? [new() { currentFloatAmount = 11 }] : []
        };
        var queued = Entry(8);
        queued.hooks = null;
        var wrong = Entry(12);
        wrong.contextModel = "different parent";
        var version = Entry(13);
        version.model = "ATS.GG-Integration.Probe.v2";
        var malformed = Entry(15);
        malformed.hooks = [];
        queue.activeEffects.AddRange([Entry(7, false), Entry(7), Entry(9), Entry(10), Entry(11, false), wrong, version,
            Entry(14), Entry(14), malformed, Entry(16)]);
        queue.toAdd.AddRange([queued, Entry(8, false), Entry(10)]);
        queue.toRemove.Add(new(name, 9));
        queue.toRemove.Add(new("Foreign", 7));
        var before = Newtonsoft.Json.JsonConvert.SerializeObject(queue);
        Invoke(null, "RegisterTemporaryEffects", game.GameServices);
        var model = (TemporaryEffectModel)game.GameServices.GameModelService.LastRegistered;
        Invoke(null, "HookEveryGameStart", game);
        Invoke(null, "HookEveryGameStart", game);
        Invoke(host, "Update");
        var session = model.Session;
        Check(Enumerable.Range(7, 10).Where(id => session.Find(name, id) != null).SequenceEqual(new[] { 7, 8, 16 }),
            "reload: exact removal records only, excluding queued removals, duplicates and wrong contexts");
        Check(host.Logger.Lines.Count(s => s.Contains("Temporary restored")) == 3 &&
            !host.Logger.Lines.Any(s => s.Contains("Temporary started")) && model.Applies == 0 && state.LastId == 0 &&
            before == Newtonsoft.Json.JsonConvert.SerializeObject(queue), "reload: no Apply, new ID, announcement or queue mutation");
        model.Remove(Eremite.Model.Effects.EffectContextType.ParentEffect, name, 16);
        model.Remove(Eremite.Model.Effects.EffectContextType.ParentEffect, name, 14);
        Check(model.Removes == 1 && queue.toRemove.Last().Value == 16, "reload: single removal record expires, ambiguous pair untouched");
        Invoke(host, "OnDestroy");
    }

    static void Startup()
    {
        var plugin = new Plugin();
        PatchOwner.FailInstall = true;
        Invoke(plugin, "Awake");
        Check(PatchOwner.Owners.SetEquals(new[] { "foreign" }) && Plugin.Instance == null,
            "partial patch rollback preserves foreign owner and releases instance");
        Check(plugin.Logger.Lines.Count(s => s.Contains("partial patch")) == 1 &&
            !plugin.Logger.Lines.Any(s => s.Contains("is loaded")), "one failure and no false activation");
        Check(Decoder.Decode("{") == null && Decoder.Decode("{}") == null, "invalid input isolated");
    }

    static void Run(Action scenario, string id = null)
    {
        var before = checks;
        scenario();
        if (checks == before) throw new InvalidOperationException("Empty scenario: " + scenario.Method.Name);
        Console.WriteLine("GROUP " + (id ?? scenario.Method.Name));
    }

    static void StrikeSnapshot()
    {
        const string key = "ATS.GG-Integration.Strike.v1";
        Check(TemporaryDefinitions.Catalog.Current("Strike") is
            { Category: EffectCategory.Debuff, Random: false, Repeat: EffectRepeat.Refresh,
              Presentation: { Frame: EffectFrame.Red, Icon: "STRIKE.png" }, Definition: { Name: key, Seconds: 180 } },
            "strike direct command, shared visible timer, refresh without lottery");
        var fields = new Dictionary<string, string> { ["other"] = "keep", [key + "0"] = "future" };
        var timers = new NativeEffects.GameHookedEffectsState();
        var timer = new NativeEffects.HookedEffectState
        {
            model = key, contextId = 19, isRemovalHook = true,
            contextType = NativeEffects.EffectContextType.ParentEffect, contextModel = key
        };
        timers.toAdd.Add(timer);
        var entry = new StrikeState(19, 71, false, 42, -2.25f, 4.5f, StrikePhase.Pending);
        entry.Save(fields);
        StrikeState Read() => StrikeState.Read(fields, 71, timers);
        Check(Read() is { Phase: StrikePhase.Pending } && fields.ContainsKey(key), "strike queued before taking over a walk");
        timers.toAdd.Clear();
        timers.activeEffects.Add(timer);
        Check(Read() == null, "strike active without hooks rejected");
        timer.hooks = [new NativeEffects.HookState { currentFloatAmount = 41.5f }];
        Check(Read() is { ContextId: 19, VillagerId: 71, Hearth: false, TargetId: 42, X: -2.25f, Z: 4.5f },
            "strike active marker round trip");
        Check(StrikeState.Read(fields, 72, timers) == null, "strike foreign villager rejected");
        timer.contextId++;
        Check(Read() == null, "strike stale context rejected");
        timer.contextId--;
        timers.toAdd.Add(timer);
        Check(Read() == null, "strike ambiguous timer rejected");
        timers.toAdd.Clear();
        timer.contextModel = "other";
        Check(Read() == null, "strike foreign parent rejected");
        timer.contextModel = key;
        timer.hooks[0].type++;
        Check(Read() == null, "strike wrong hook rejected");
        timer.hooks[0].type--;
        foreach (var progress in new[] { -1f, 180f, float.NaN, float.PositiveInfinity })
        {
            timer.hooks[0].currentFloatAmount = progress;
            Check(Read() == null, "strike invalid or expired progress " + progress);
        }
        timer.hooks[0].currentFloatAmount = 1;
        timers.toRemove.Add(new(key, 19));
        Check(Read() == null, "strike pending removal never resumes");
        timers.toRemove.Clear();
        foreach (var bad in new[] { "", "19:71", "19:71:0:42:NaN:2:1", "19:71:0:42:1:2:99", "19:71:2:42:1:2:1" })
        {
            fields[key] = bad;
            Check(Read() == null && fields[key] == bad, "strike invalid marker is inert: " + bad);
        }
        var next = new StrikeState(20, 71, true, 5, 1, 2, StrikePhase.Gathered);
        next.Save(fields);
        entry.Remove(fields);
        timer.contextId = 20;
        Check(Read() is { Hearth: true, Phase: StrikePhase.Gathered }, "strike late cleanup preserves successor");
        next.Remove(fields);
        next.Remove(fields);
        Check(Read() == null && fields.Count == 2 && fields["other"] == "keep" && fields[key + "0"] == "future",
            "strike cleanup is scoped and repeatable");
        var game = GameController.Instance = new GameController();
        var services = game.GameServices;
        var queue = services.StateService.HookedEffects;
        var lost = new Eremite.Characters.Villagers.VillagerState { id = 2 };
        services.StateService.Actors.villagers.Add(lost);
        foreach (var id in new[] { 1, 3, 4, 5 }) services.StateService.Actors.villagers.Add(new() { id = id });
        lost.tasksStringStates[key] = "19:2:0:42:1:2:1";
        lost.tasksStringStates["foreign"] = "untouched";
        using var registration = new TemporaryRegistration(services.GameModelService);
        registration.Register();
        registration.Bind(services.StateService);
        void Request(string name)
        {
            registration.RequestProbe(Enum.Parse<TemporaryProbe>(name));
            registration.Update();
        }
        var worker = new StrikeWorker();
        try
        {
            Check(!lost.tasksStringStates.ContainsKey(key) && lost.tasksStringStates["foreign"] == "untouched",
                "strike loading after removal prunes orphan marker without touching other data");
            var traces = StrikeWorker.Traces;
            Check(registration.NativeLabel("StrikeDuty").Contains("50–100%"), "strike defaults to random crowd");
            var labels = new HashSet<string>();
            foreach (var _ in Enum.GetNames(typeof(StrikeDuty)))
            {
                labels.Add(registration.NativeLabel("StrikeDuty"));
                Request("NextStrikeDuty");
            }
            Check(labels.Count == Enum.GetNames(typeof(StrikeDuty)).Length && new[] { "Стройматериалы", "Ингредиенты в мастерскую",
                "Вынос продукции: за товаром", "Вынос продукции: с товаром", "Грузчик: за товаром", "Грузчик: с товаром" }
                .All(label => labels.Contains(label + " →")), "strike F8 distinguishes workplace export from hauler and construction");
            Request("NextStrikeDuty");
            Check(registration.NativeLabel("StrikeDuty").Contains("Все"), "strike F8 allows every eligible resident");
            var group = Enumerable.Range(1, 5).Select(id => new StrikeWorker { Id = id }).ToList();
            StrikeWorker.Population = [..group, group[0], new StrikeWorker { Id = 6, Eligible = false }];
            var half = StrikeImpact.Select(services.StateService, StrikeDuty.Crowd, _ => 0);
            var everyone = StrikeImpact.Select(services.StateService, StrikeDuty.Crowd, max => max - 1);
            Check(half.Count == 3 && half.Distinct().Count() == 3 && everyone.Count == 5 && everyone[0] == group[4],
                "strike random inclusive 50 to 100 percent, round up, sample without replacement");
            StrikeWorker.Current = worker;
            var population = StrikeWorker.Population;
            StrikeWorker.Population = null;
            Check(StrikeImpact.Select(services.StateService, StrikeDuty.Crowd, _ => 0).Single() == worker,
                "strike half of one is one");
            StrikeWorker.Current = null;
            StrikeWorker.Population = population;
            var messages = GameBridge.Notifications;
            Request("Strike");
            Check(GameBridge.Notifications == messages + 1 && GameBridge.LastNews == "Зритель организовал забастовку!" &&
                GameBridge.LastTooltip.Contains("5 из 5") && GameBridge.LastTooltip.Contains("Древнего очага"), "strike start news once");
            var strikeHud = (TemporaryEffectModel)services.GameModelService.GetEffect(key);
            Check(strikeHud.overrideIcon?.name == "STRIKE" && strikeHud.overrideIcon.texture is { width: 128, height: 128 } &&
                ReferenceEquals(GameBridge.LastIcon, strikeHud.overrideIcon) && strikeHud.hasRemovalDynamicStatePreview &&
                strikeHud.description.key == "Часть поселенцев прекращают работу и устраивают забастовку. " +
                    "При повторе к ним присоединяются остальные, а время забастовки обновляется до 3 минут.",
                "strike dedicated sprite shared with news, independent timer and description");
            Check(group.All(w => w.Starts == 1) && StrikeWorker.Population.Last().Starts == 0 &&
                queue.toAdd.Count(r => r.isRemovalHook) == 1 && services.PerksService.Visible[key] == 1,
                "strike all selects each eligible ID once under one timer");
            var clockRecord = queue.toAdd.Single(r => r.isRemovalHook);
            Request("Strike");
            Check(GameBridge.LastNews == "Зритель поддержал бастующих!" &&
                GameBridge.LastTooltip == "Продолжительность забастовки обновлена до 3 минут.", "strike full roster refresh does not claim new participants");
            Check(queue.toAdd.Count == 2 && (clockRecord.hooks?[0].currentFloatAmount ?? 0) == 0 && group.All(w => w.Starts == 1),
                "strike queued repeat never accumulates or restarts participants");
            queue.activeEffects.AddRange(queue.toAdd);
            queue.toAdd.Clear();
            clockRecord.hooks = [new() { currentFloatAmount = 179.5f }];
            Request("Strike");
            Check(clockRecord.hooks[0].currentFloatAmount == 0 && group.All(w => w.Starts == 1) &&
                queue.toAdd.Count == 0 && services.PerksService.Visible[key] == 1, "strike refresh full group before expiry");
            clockRecord.hooks[0].currentFloatAmount = 180;
            messages = GameBridge.Notifications;
            Request("Strike");
            Check(GameBridge.Notifications == messages, "strike no success news on expired repeat");
            Check(clockRecord.hooks[0].currentFloatAmount == 180, "strike expired timer cannot be revived");
            clockRecord.hooks[0].currentFloatAmount = 35;
            queue.toRemove.Add(new(key, clockRecord.contextId));
            Request("Strike");
            Check(clockRecord.hooks[0].currentFloatAmount == 35 && queue.toAdd.Count == 0, "strike removal blocks repeat");
            queue.toRemove.Clear();
            var newcomer = new StrikeWorker { Id = 7 };
            StrikeWorker.Population.Add(newcomer);
            group[1].Available = false;
            registration.Update();
            Check(lost.tasksStringStates.ContainsKey(key + ".Excluded"), "strike departed resident is recorded in the same actor snapshot");
            Check(group[1].Stops == 1 && newcomer.Starts == 0 && group[0].Stops == 0 &&
                services.PerksService.Visible.ContainsKey(key), "strike loss does not replace participant or release others");
            group[1].Available = true;
            StrikeWorker.Population.Add(newcomer);
            Request("Strike");
            Check(GameBridge.LastTooltip == "К забастовке присоединились остальные поселенцы. Продолжительность забастовки обновлена до 3 минут.",
                "strike recruitment news");
            Request("Strike");
            Check(newcomer.Starts == 1 && group.All(w => w.Starts == 1) && clockRecord.hooks[0].currentFloatAmount == 0 &&
                queue.toAdd.Count == 0 && services.PerksService.Visible[key] == 1, "strike repeat recruits newcomers once under the original timer");
            group[3].ThrowStop = true;
            var armedDuringStop = false;
            foreach (var member in group)
                member.BeforeStop = () => armedDuringStop |= group.Any(w => w.Stops == 0 && !w.Disarmed);
            messages = GameBridge.Notifications;
            Request("StopStrike");
            Check(!armedDuringStop, "strike disarms all participants before the first native stack rebuild");
            Check(GameBridge.Notifications == messages, "strike manual finish is silent");
            Check(!lost.tasksStringStates.ContainsKey(key + ".Excluded"), "strike cleanup removes exclusion with the group");
            Check(group.All(w => w.Stops == 1) && newcomer.Stops == 1 && !services.PerksService.Visible.ContainsKey(key),
                "strike one failed cleanup cannot strand the group");
            queue.activeEffects.Clear();
            StrikeWorker.Population = null;
            queue.toAdd.Clear();
            queue.toRemove.Clear();
            registration.Update();
            traces = StrikeWorker.Traces;
            Request("NextStrikeDuty");
            Request("NextStrikeDuty");
            Check(registration.NativeLabel("StrikeDuty").Contains("Стройка") && queue.toAdd.Count == 0,
                "strike F8 changes duty without starting timer");
            Request("Strike");
            Check(queue.toAdd.Count == 0, "strike no production: no timer");
            Check(GameBridge.LastNews == "Зритель попытался организовать забастовку", "strike no-target news");
            registration.Update();
            Check(StrikeWorker.Traces == traces + 1, "strike trace once even without candidate");
            StrikeWorker.Current = worker;
            var clock = (Eremite.Services.TimeScaleService)services.TimeScaleService;
            clock.Locked = true;
            Request("Strike");
            clock.Locked = false;
            Check(queue.toAdd.Count == 0, "strike blocked while locked");
            var model = (TemporaryEffectModel)services.GameModelService.GetEffect(key);
            model.SkipTimer = true;
            messages = GameBridge.Notifications;
            Request("Strike");
            Check(GameBridge.Notifications == messages + 1 && GameBridge.LastNews == "Зритель попытался организовать забастовку" &&
                GameBridge.LastTooltip == "Нет подходящих участников или места для митинга.", "strike partial launch uses the same refusal");
            Check(worker.Starts == 0 && worker.Stops == 0 && !services.PerksService.Visible.ContainsKey(key),
                "strike unconfirmed timer never interrupts production");
            model.SkipTimer = false;
            queue.toAdd.Clear();
            queue.toRemove.Clear();
            worker.DecorationName = "Фонтан";
            Request("Strike");
            Check(GameBridge.LastTooltip.Contains("возле украшения «Фонтан»"), "strike localized rally in news");
            Check(worker.Duty == StrikeDuty.Construction && registration.NativeLabel("Strike").Contains(worker.Name),
                "strike identifies worker from selected duty on F8");
            Request("Strike");
            Check(queue.toAdd.Count == 2 && worker.Starts == 1 && services.PerksService.Visible[key] == 1,
                "strike one takeover after timer confirmation and one HUD slot");
            Request("StopStrike");
            Request("StopStrike");
            Check(StrikeWorker.Traces == traces + 4, "strike trace includes repeat but not stop or locked requests");
            Check(worker.Stops == 1 && queue.toRemove.Single().Key == key && !services.PerksService.Visible.ContainsKey(key),
                "strike manual stop once even before queue drain");
            queue.toAdd.Clear();
            queue.toRemove.Clear();
            registration.Update();
            Request("Strike");
            var removal = queue.toAdd.Single(r => r.isRemovalHook);
            messages = GameBridge.Notifications;
            model.Remove(removal.contextType, removal.contextModel, removal.contextId);
            Check(GameBridge.Notifications == messages, "strike expiry is silent");
            Check(worker.Stops == 2 && !services.PerksService.Visible.ContainsKey(key), "strike native expiry releases worker");
            queue.toAdd.Clear();
            queue.toRemove.Clear();
            registration.Update();
            worker.Available = false;
            Request("Strike");
            Check(worker.Starts == 3 && worker.Stops == 3 && queue.toRemove.Single().Key == key &&
                !services.PerksService.Visible.ContainsKey(key), "strike failed takeover releases timer and participant");
            queue.toAdd.Clear();
            queue.toRemove.Clear();
            registration.Update();
            worker.Available = true;
            Request("Strike");
            messages = GameBridge.Notifications;
            registration.Dispose();
            using var restored = new TemporaryRegistration(services.GameModelService);
            restored.Register();
            restored.Bind(services.StateService);
            restored.Update();
            Check(worker.Starts == 4 && worker.Stops == 3 && restored.NativeLabel("Strike").Contains(worker.Name),
                "strike rebind without cancellation or second takeover");
            Check(GameBridge.Notifications == messages, "strike restore does not announce a second start");
            worker.Available = false;
            restored.Update();
            Check(GameBridge.Notifications == messages, "strike restored group ends silently");
            Check(worker.Stops == 4 && queue.toRemove.Single().Key == key && !services.PerksService.Visible.ContainsKey(key),
                "strike ends on loss of participant after restore");
            restored.Dispose();
            foreach (var giantsFirst in new[] { true, false })
            {
                const string giants = "ATS.GG-Integration.Giants.v1";
                var world = new GameController();
                GameController.Instance = world;
                var s = world.GameServices;
                var actor = s.VillagersService.Villagers[1] = new() { state = new() { id = 1, isAlive = true } };
                actor.view.animator.transform.parent = actor.transform;
                s.StateService.Actors.villagers.Add(actor.state);
                var participant = StrikeWorker.Current = new StrikeWorker();
                using var pair = new TemporaryRegistration(s.GameModelService);
                pair.Register();
                pair.Bind(s.StateService);
                if (giantsFirst) pair.StartGiants();
                GameBridge.FailNews = giantsFirst;
                pair.RequestProbe(TemporaryProbe.Strike);
                pair.Update();
                GameBridge.FailNews = false;
                if (!giantsFirst) pair.StartGiants();
                float Scale() => actor.view.animator.transform.localScale.x;
                Check(Scale() == 2 && participant.Starts == 1 && s.PerksService.HasPerk(key) && s.PerksService.HasPerk(giants),
                    "strike and giants coexist in either order");
                void ExpireGiants()
                {
                    var hook = s.StateService.HookedEffects.toAdd.Single(r => r.model == giants && r.isRemovalHook);
                    ((TemporaryEffectModel)s.GameModelService.GetEffect(giants)).Remove(hook.contextType, hook.contextModel, hook.contextId);
                }
                if (giantsFirst) ExpireGiants();
                Check(participant.Stops == 0 && s.PerksService.HasPerk(key), "giants expiry keeps strike");
                pair.RequestProbe(TemporaryProbe.StopStrike);
                pair.Update();
                Check(participant.Stops == 1 && Scale() == (giantsFirst ? 1 : 2), "strike cleanup leaves giant scale alone");
                if (!giantsFirst) ExpireGiants();
                Check(Scale() == 1 && !s.PerksService.HasPerk(key) && !s.PerksService.HasPerk(giants), "both effects released");
            }
        }
        finally { StrikeWorker.Current = null; StrikeWorker.Population = null; }
    }

    static int Main()
    {
        try
        {
            Run(Startup);
            Run(QueueLimits);
            Run(Configuration);
            Run(Sessions);
            Run(PanelSession);
            Run(TemporaryRegistration);
            Run(SavedTimers);
            Run(StrikeSnapshot);
            Run(SavedTargets);
            Run(RepeatPolicy);
            Run(RandomEffects);
            Run(ProductionPair);
            Run(CompositeTimers);
            Run(ProductionTimer);
            Run(GiantTimer);
            Run(() => GiantsDonation(false), "GiantsPayment");
            Run(() => GiantsDonation(true), "GiantsDebug");
            Run(() => RandomDonations(false), "RandomPayment");
            Run(() => RandomDonations(true), "RandomDebug");
            Run(NativeCatalog);
            Run(MixedCatalog);
            Run(LifecycleFailures);
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        return failures == 0 ? 0 : 1;
    }
}
