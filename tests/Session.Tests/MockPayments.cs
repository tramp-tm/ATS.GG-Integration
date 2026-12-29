#if MOCK_PAYMENTS
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Threading;
using AtS.GGintegration;
using AtS.GGintegration.Game;
using AtS.GGintegration.GoodGame;
using Eremite.Controller;
using Newtonsoft.Json.Linq;

// Run from the repository root. Never connect to a pre-existing server.
internal static class MockPayments
{
    static void Invoke(Plugin plugin, string method, params object[] args) =>
        typeof(Plugin).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
            .Invoke(plugin, args);

    static void Main()
    {
        const string address = "127.0.0.73";
        Environment.SetEnvironmentVariable("ATS_GG_MOCK", "1");
        Environment.SetEnvironmentVariable("ATS_GG_MOCK_HOST", address);
        Environment.SetEnvironmentVariable("NO_PROXY", address);
        // Catch at the entry point so a failed assertion unwinds the server cleanup block.
        try { Run(address); }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            Environment.ExitCode = 1;
        }
    }

    static void Run(string address)
    {
        if (ChatSocket.Endpoint != new Uri($"ws://{address}:18765/chat2/")) throw new InvalidOperationException("Not isolated");
        const string cfg = "tests/GoodGame.Mock/test.cfg";
        var lines = File.ReadAllLines(cfg);
        if (!lines.Contains("DEBUG = false") || !lines.Contains("ChannelId = 42")) throw new InvalidDataException(cfg);
        var host = new Plugin();
        host.Config.Bind("GoodGame", "ChannelId", "42", "");
        host.Config.Bind("GoodGame", "DEBUG", false, "");
        var prices = lines.SkipWhile(s => s != "[Actions]").Skip(1).Where(s => s.Contains("="))
            .Select(s => s.Split(" = ")).ToDictionary(p => p[0], p => int.Parse(p[1]));
        if (prices["RandomBuff"] != 67 || prices["RandomDebuff"] != 68 || prices["RandomMixed"] != 69 ||
            prices["Strike"] != 72 || prices.Values.Distinct().Count() != prices.Count ||
            !prices.Keys.ToHashSet().SetEquals(DonationCatalog.All.Select(a => a.Key.ToString()))) throw new InvalidDataException(cfg);
        foreach (var pair in prices) host.Config.Bind("Actions", pair.Key, pair.Value, "");
        using var server = Process.Start(new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, RedirectStandardOutput = true,
            ArgumentList = { "tests/GoodGame.Mock/bin/Debug/net8.0/GoodGame.Mock.dll", cfg }
        });
        try
        {
            var url = $"http://{MockEndpoint.Host}/";
            var ready = server.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            if (ready != "GoodGame Mock: " + url || server.HasExited) throw new IOException(ready);
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false })
                { BaseAddress = new Uri(url), Timeout = TimeSpan.FromSeconds(3) };
            http.DefaultRequestHeaders.Add("X-Mock", "1");
            Invoke(host, "Awake");
            var game = GameController.Instance = new GameController();
            var services = game.GameServices;
            var queue = services.StateService.HookedEffects;
            var assets = Eremite.Services.Serviceable.Settings;
            var leaves = Doubles.MixedLeaf.Roots(0);
            assets.effects = [.. assets.effects, new Eremite.Model.Effects.GoodsPerMinEffectModel
            {
                name = "Flour 5pm", displayName = new() { key = "Доставка муки" },
                good = new() { amount = 5, good = new() { Name = "[Crafting] Flour" } }
            }, new Eremite.Model.Effects.RemoveGoodsInTimeEffectModel
            {
                name = "Outpost_RemoveFoodOverTime - very hard", displayName = new() { key = "Вороватые рыбники" },
                possibleGoods = ((PeriodicEntry)TemporaryDefinitions.Catalog.Current("PeriodicFoodLoss")).Targets
                    .Select(key => new Eremite.Model.GoodModel { Name = key }).ToArray()
            }, new Eremite.Model.Effects.CompositeEffectModel
            {
                name = "Farming -25 for Wood +1", displayName = new() { key = "Земля корней" },
                description = new() { key = "+1 древесины, посев и сбор урожая медленнее на 25%" },
                overrideIcon = new(), label = new(), rewards = leaves
            }];
            Invoke(null, "RegisterTemporaryEffects", services);
            Invoke(null, "HookEveryGameStart", game);
            if (!SpinWait.SpinUntil(() => (bool)JObject.Parse(http.GetStringAsync("status").GetAwaiter().GetResult())["joined"], 5000))
                throw new TimeoutException("join");

            void Send(string amount)
            {
                var before = GameBridge.Notifications;
                using var response = http.PostAsJsonAsync("send", new { kind = "payment", amount, name = "guest", text = "" })
                    .GetAwaiter().GetResult();
                response.EnsureSuccessStatusCode();
                if (!SpinWait.SpinUntil(() => { Invoke(host, "Update"); return GameBridge.Notifications > before; }, 5000))
                    throw new TimeoutException(amount);
                if (GameBridge.Notifications != before + 1) throw new Exception("duplicate news " + amount);
            }
            Action Pay(string amount, string id, string title, string verb, float expectedBonus)
            {
                Send(amount);
                var key = $"ATS.GG-Integration.{id}.v1";
                var timer = (TemporaryEffectModel)services.GameModelService.GetEffect(key);
                var record = queue.toAdd.Single(r => r.isRemovalHook && r.model == key);
                if (GameBridge.LastNews != $"guest {verb} поселение" ||
                    GameBridge.LastTooltip != $"{title} · 180 с\n{timer.Description}" || timer.DisplayName != title ||
                    GameBridge.LastIcon == null || !ReferenceEquals(GameBridge.LastIcon, timer.GetIcon()) ||
                    !services.PerksService.HasPerk(key) || services.StateService.Effects.globalProductionRateBonus != expectedBonus)
                    throw new Exception(GameBridge.LastNews + ": " + GameBridge.LastTooltip);
                Console.WriteLine($"PASS payment {amount}: {title}, HUD, news");
                return () =>
                {
                    timer.Remove(record.contextType, record.contextModel, record.contextId);
                    queue.toAdd.RemoveAll(r => r.model == key); queue.toRemove.Clear(); Invoke(host, "Update");
                    if (services.PerksService.HasPerk(key)) throw new Exception("cleanup " + id);
                };
            }
            var pool = TemporaryDefinitions.Catalog.Entries.Where(e => e.Random).ToArray();
            const string strike = "ATS.GG-Integration.Strike.v1";
            if (pool.Any(e => e.Definition.Name == strike)) throw new Exception("Strike in lottery");
            Send("72");
            if (GameBridge.LastNews != "guest попытался организовать забастовку" || queue.toAdd.Any(r => r.model == strike))
                throw new Exception("Strike refusal");
            var first = StrikeWorker.Current = new StrikeWorker { Id = 1, DecorationName = "Фонтан" };
            services.StateService.Actors.villagers.Add(new() { id = 1 });
            Send("72.99");
            var clock = queue.toAdd.Single(r => r.model == strike && r.isRemovalHook);
            if (first.Starts != 1 || first.Duty != StrikeDuty.Crowd || GameBridge.LastNews != "guest организовал забастовку!" ||
                !GameBridge.LastTooltip.Contains("guest подговорил 1 из 1 поселенца") || !GameBridge.LastTooltip.Contains("«Фонтан»") ||
                GameBridge.LastIcon?.name != "STRIKE" || services.PerksService.Visible[strike] != 1)
                throw new Exception($"Strike start: {first.Starts} {first.Duty} {GameBridge.LastNews} {GameBridge.LastTooltip} {GameBridge.LastIcon?.name}");
            var second = StrikeWorker.Current = new StrikeWorker { Id = 2 };
            services.StateService.Actors.villagers.Add(new() { id = 2 });
            queue.activeEffects.AddRange(queue.toAdd.Where(r => r.model == strike));
            queue.toAdd.RemoveAll(r => r.model == strike);
            clock.hooks = [new() { currentFloatAmount = 75 }];
            Send("72");
            if (GameBridge.LastNews != "guest поддержал бастующих!" || !GameBridge.LastTooltip.StartsWith("К забастовке присоединились") ||
                second.Starts != 1 || clock.hooks[0].currentFloatAmount != 0) throw new Exception("Strike recruitment");
            Send("72");
            if (GameBridge.LastTooltip != "Продолжительность забастовки обновлена до 3 минут." || first.Starts != 1 || second.Starts != 1 ||
                queue.toAdd.Any(r => r.model == strike) || queue.activeEffects.Count(r => r.model == strike && r.isRemovalHook) != 1)
                throw new Exception("Strike refresh");
            var messages = GameBridge.Notifications;
            ((TemporaryEffectModel)services.GameModelService.GetEffect(strike)).Remove(clock.contextType, clock.contextModel, clock.contextId);
            queue.activeEffects.RemoveAll(r => r.model == strike); queue.toRemove.Clear(); Invoke(host, "Update");
            if (first.Stops != 1 || second.Stops != 1 || services.PerksService.HasPerk(strike) || GameBridge.Notifications != messages)
                throw new Exception("Strike release");
            StrikeWorker.Current = null;
            Console.WriteLine("PASS payment 72: refusal, crowd, recruitment, refresh, one news per command, silent release");
            if (pool.Count(e => e.Category == EffectCategory.Buff) != 182 || pool.Count(e => e.Category == EffectCategory.Debuff) != 28 ||
                pool.Count(e => e.Category == EffectCategory.Mixed) != 10)
                throw new Exception("Incomplete production donation pool");
            // Limit available art, not the picker. Exercise both batches through the same payment path.
            var native = pool.OfType<NativeModifier.CatalogEntry>().ToDictionary(e => e.Number,
                e => (TemporaryEffectModel)services.GameModelService.GetEffect(e.Definition.Name));
            var capacity = native[172];
            var delivery = services.GameModelService.GetEffect("ATS.GG-Integration.PeriodicFlour.v1");
            var deliveryIcon = delivery.overrideIcon;
            delivery.overrideIcon = null;
            var theft = services.GameModelService.GetEffect("ATS.GG-Integration.PeriodicFoodLoss.v1");
            var theftIcon = theft.overrideIcon;
            theft.overrideIcon = null;
            var fuel = native[162];
            var capacityIcon = capacity.overrideIcon;
            var fuelIcon = fuel.overrideIcon;
            foreach (var modifier in native.Values) modifier.overrideIcon = null;
            var endBoost = Pay("67", "ProductionBoost", "Доброе здравие", "благословил", 0.25f);
            var endSlow = Pay("68", "ProductionSlowdown", "Перегрев", "проклял", 0);
            if (services.PerksService.Visible.Count != 2) throw new Exception("missing simultaneous perk");
            endBoost();
            if (services.StateService.Effects.globalProductionRateBonus != -0.25f || services.PerksService.Visible.Count != 1)
                throw new Exception("lost slowdown");
            endSlow();
            if (services.StateService.Effects.globalProductionRateBonus != 0) throw new Exception("residual production modifier");
            Console.WriteLine("PASS simultaneous payments, independent expiry");
            foreach (var e in pool.OfType<TemporaryDefinitions.ProductionEntry>())
                services.GameModelService.GetEffect(e.Definition.Name).overrideIcon = null;
            capacity.overrideIcon = capacityIcon;
            fuel.overrideIcon = fuelIcon;
            var effects = services.StateService.Effects;
            var endCapacity = Pay("67", "CapacityPlus", capacity.DisplayName, "благословил", 0);
            var endFuel = Pay("68", "FuelUsePlus", fuel.DisplayName, "проклял", 0);
            if (effects.globalBonusCapacity != 3 || effects.fuelConsumptionSpeed != 0.2f) throw new Exception("batch signs");
            endCapacity(); endFuel();
            if (effects.globalBonusCapacity != 0 || effects.fuelConsumptionSpeed != 0) throw new Exception("residual batch modifier");
            capacity.overrideIcon = null;
            fuel.overrideIcon = null;
            theft.overrideIcon = theftIcon;
            delivery.overrideIcon = deliveryIcon;
            var stop = Pay("67", "PeriodicFlour", "Доставка муки", "благословил", 0);
            var stopTheft = Pay("68", "PeriodicFoodLoss", "Вороватые рыбники", "проклял", 0);
            if (effects.goodsToRemove.Single().nextTick != 10 || services.PerksService.Visible.Count != 2) throw new Exception("missing theft");
            stopTheft();
            if (effects.goodsToRemove.Count != 0) throw new Exception("remaining theft");
            if (effects.goodsPerMin.Single().model != delivery.Name + ".Tick") throw new Exception("missing delivery");
            stop();
            if (effects.goodsPerMin.Count != 0 || services.StorageService.Grants != 0) throw new Exception("early cancellation");
            Send("69");
            var model = (TemporaryEffectModel)services.GameModelService.GetEffect("ATS.GG-Integration.Mixed01.v1");
            if (!services.PerksService.HasPerk(model.Name) || services.PerksService.Visible.Count != 1 ||
                leaves.Any(leaf => leaf.Current != 1) || model.DisplayName != "Земля корней" ||
                GameBridge.LastNews != "guest провёл древний ритуал" ||
                GameBridge.LastTooltip != $"{model.DisplayName} · 180 с\n{model.Description}" ||
                GameBridge.LastIcon == null || !ReferenceEquals(GameBridge.LastIcon, model.GetIcon()))
                throw new Exception("mixed payment: " + GameBridge.LastNews + ": " + GameBridge.LastTooltip);
            Console.WriteLine($"PASS payment 69: {model.DisplayName}, mixed HUD, news");
        }
        finally
        {
            try { Invoke(host, "OnDestroy"); }
            finally { if (!server.HasExited) server.Kill(); server.WaitForExit(); }
        }
    }
}
#endif
