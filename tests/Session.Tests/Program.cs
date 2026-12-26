using System;
using System.Linq;
using System.Reflection;
using AtS.GGintegration;
using AtS.GGintegration.Game;
using AtS.GGintegration.GoodGame.Protocol;
using AtS.GGintegration.Interaction;
using Doubles;
using AtS.GGintegration.ws_client;
using Eremite.Controller;
using WebsocketClient = AtS.GGintegration.GoodGame.ChatSocket;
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
        Check(actions.ToHashSet().SetEquals(Enum.GetNames<GameAction>().Select(name => "Actions/" + name)),
            "all actions registered");
        Check(actions.SequenceEqual(DonationCatalog.All.Select(item => "Actions/" + item.Key)) &&
            DonationCatalog.All.All(item => config.Descriptions["Actions/" + item.Key] == item.Description),
            "config uses catalog order and descriptions");
        Check(actions.All(key => config.Entries[key] is BepInEx.Configuration.ConfigEntry<int> { Value: 0 } &&
            config.Descriptions[key].Contains("0 = disabled") && !config.Descriptions[key].Contains("Priority")),
            "all actions start disabled and describe the price without priority numbers");
        Check(settings.Channel == "42", "numeric channel trimmed at startup");
        config.Bind("Actions", "GiftGold", 0, "").Value = 10;
        config.Bind("Actions", "GiftFood", 0, "").Value = 10;
        Check(settings.Snapshot.Debug && settings.Snapshot.Rules.Match(new("42", 10, 1, null, null))?.Action == GameAction.GiftGold,
            "price conflict warning cannot overwrite a nested debug update");
        channel.Value = "r128";
        Check(settings.Channel == null, "forum chat rejected");
        channel.Value = "cup:642ab9c7cddb590015abe39f.298fcf07-e5a5-45b9-b325-5cb81eb8f625";
        Check(settings.Channel == null, "tournament chat rejected");
    }

    static string Draw(Plugin plugin, UnityEngine.EventType type = UnityEngine.EventType.Repaint,
        UnityEngine.KeyCode key = UnityEngine.KeyCode.F8, string click = null)
    {
        UnityEngine.Event.current = new() { type = type, keyCode = key };
        UnityEngine.GUI.Lines.Clear();
        UnityEngine.GUI.Click = click;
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
        ws.Receive(pay.Replace("null", "\"Привет, БУРЯ! буря\""));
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
        Invoke(reconnect, "Update");
        GameBridge.AfterAward = null;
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

    static void QueueLimits()
    {
        int warnings = 0;
        var queue = new CommandQueue(_ => warnings++);
        GameCommand Item(int id) => new(GameAction.GiftGold, id.ToString());
        for (int i = 0; i < 1026; i++) queue.Enqueue(Item(i));
        Check(warnings == 1, "queue full warns once per overflow burst");
        var ids = new System.Collections.Generic.List<long?>();
        void Record(GameCommand cmd) => ids.Add(long.Parse(cmd.UserName));
        queue.Drain(() => false, Record);
        Check(ids.Count == 0, "full queue cannot override time lock");
        queue.Drain(() => true, Record);
        Check(ids.Count == 16, "bounded drain after prolonged time lock");
        for (int i = 0; i < 17; i++) queue.Enqueue(Item(1026 + i));
        Check(warnings == 2, "new overflow warns again after space opens");
        for (int i = 0; i < 65; i++) queue.Drain(() => true, Record);
        Check(ids.SequenceEqual(Enumerable.Range(0, 1024).Concat(Enumerable.Range(1026, 16)).Select(i => (long?)i)),
            "retain oldest 1024 and admit new commands once space opens");
        queue.Enqueue(Item(1));
        queue.Enqueue(Item(2));
        queue.Drain(() => true, cmd => { Record(cmd); queue.Close(); });
        queue.Enqueue(Item(3));
        queue.Drain(() => true, Record);
        Check(ids.Count == 1041 && ids.Last() == 1, "close during execution discards backlog and rejects late callbacks");

        var concurrent = new CommandQueue(_ => throw new InvalidOperationException());
        int consumer = Environment.CurrentManagedThreadId;
        ids.Clear();
        concurrent.Enqueue(Item(1));
        concurrent.Drain(() => true, cmd =>
        {
            if (Environment.CurrentManagedThreadId != consumer) throw new InvalidOperationException();
            Record(cmd);
            if (ids.Count == 1 && !System.Threading.Tasks.Task.Run(() => concurrent.Enqueue(Item(2))).Wait(2000))
                throw new TimeoutException("producer blocked by game action");
        });
        Check(ids.SequenceEqual(new long?[] { 1, 2 }), "network can enqueue during an action; only consumer executes FIFO");
    }

    static void PanelSession()
    {
        var journal = new SessionLog("42");
        for (int i = 0; i < 150; i++) journal.Write($"entry {i}");
        var lines = journal.Read().Lines;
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
        Invoke(null, "HookEveryGameStart", game);
        Wait(() => WebsocketClient.Started.Count > started, "panel session");
        var socket = WebsocketClient.Started.Last();
        socket.Receive("""{"type":"welcome","data":{"protocolVersion":2}}""");
        socket.Receive("""{"type":"success_join","data":{"channel_id":"42"}}""");
        socket.Receive("""{"type":"payment","data":{"channel_id":"42","amount":"10"}}""");
        Draw(plugin, UnityEngine.EventType.KeyDown);
        var prices = Draw(plugin, click: "Действия");
        Check(prices.Contains("GiftGold") && prices.Contains("GiftFood") && prices.Contains("конфликт"), "panel identifies price winner and conflict");
        Draw(plugin, click: "Переподключить");
        Wait(() => WebsocketClient.Started.Count == started + 2, "manual reconnect");
        var awards = GameBridge.Awards;
        Invoke(plugin, "Update");
        Check(socket.Disposals == 1 && GameBridge.Awards == awards + 1, "manual reconnect keeps queue and replaces socket");
        Draw(plugin, click: "Выключить");
        Invoke(plugin, "Update");
        Check(Draw(plugin).Contains("Выключено"), "disable from panel");
        Draw(plugin, UnityEngine.EventType.KeyUp);
        plugin.Config.Bind("GoodGame", "PanelKey", UnityEngine.KeyCode.F8, "").Value = UnityEngine.KeyCode.F9;
        Check(Draw(plugin, UnityEngine.EventType.KeyDown) != "" && Draw(plugin, UnityEngine.EventType.KeyDown, UnityEngine.KeyCode.F9) == "", "rebind hotkey without restart");
        Invoke(plugin, "OnDestroy");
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
            Check(Decoder.Decode("{") == null && Decoder.Decode("{}") == null, "invalid input isolated");
            QueueLimits();
            Configuration();
            Sessions();
            PanelSession();
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        return failures == 0 ? 0 : 1;
    }
}
