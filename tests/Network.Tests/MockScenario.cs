using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;
using AtS.GGintegration.GoodGame;
using AtS.GGintegration.GoodGame.Protocol;

internal static class MockScenario
{
    public static async Task Run()
    {
        if (Environment.GetEnvironmentVariable("ATS_GG_MOCK") != "1") throw new Exception("Set ATS_GG_MOCK=1");
        if (!ChatSocket.Endpoint.IsLoopback) throw new InvalidOperationException("Mock scenario requires loopback");
        using var http = new HttpClient { BaseAddress = new Uri($"http://{ChatSocket.Endpoint.Authority}/") };
        http.DefaultRequestHeaders.Add("X-Mock", "1");
        using var timeout = new CancellationTokenSource(25000);
        var ct = timeout.Token;
        var clock = Stopwatch.StartNew();
        var received = new ConcurrentQueue<(long Time, Incoming Event)>();
        var client = new GoodGameClient("42", item => received.Enqueue((clock.ElapsedMilliseconds, item)),
            Console.WriteLine, timeoutMs: 1500, heartbeatMs: 500);
        var worker = client.RunAsync(ct);
        async Task Wait(Func<bool> ready)
        {
            while (!ready()) await Task.Delay(20, ct);
        }
        async Task Post(string route, object body, int expected = 200)
        {
            using var response = await http.PostAsJsonAsync(route, body, ct);
            if ((int)response.StatusCode != expected) throw new Exception(route + ": " + response.StatusCode);
        }
        try
        {
            await Wait(() => client.Pongs > 0);
            await Post("send", new { kind = "message", name = "Тест", text = "!donate 11" });
            await Post("send", new { kind = "payment", name = "Тест", text = "Привет", amount = "10.99" });
            await Wait(() => received.Count == 2);
            if (received.First().Event is not ChatMessage { Text: "!donate 11" } ||
                received.Last().Event is not Payment { Amount: 10.99m, Message: "Привет" }) throw new Exception("manual frames");
            await Post("run", new { actions = new[] { "Disabled" }, count = 3 }, 400);
            await Post("run", new { actions = new[] { "GiftGold" }, count = 0 }, 400);
            var batch = new { actions = new[] { "GiftGold", "GiftFood" }, count = 40, name = "Зритель" };
            await Post("run", batch);
            await Post("run", batch, 409);
            await Post("stop", new { });
            await Task.Delay(150, ct);
            received.Clear();
            clock.Restart();
            await Post("run", batch);
            await Wait(() => received.Count >= batch.count);
            await Task.Delay(250, ct);
            var frames = received.ToArray();
            var gaps = frames.Zip(frames.Skip(1), (a, b) => b.Time - a.Time).ToArray();
            if (frames.Length != batch.count || frames.Any(x => x.Event is not Payment { Amount: 10 or 11, UserName: "Зритель" }) ||
                frames.Last().Time > 10300 || gaps.Distinct().Count() < 3) throw new Exception("batch delivery");
            Console.WriteLine($"PASS {frames.Length} payments, last {frames.Last().Time} ms, gaps {gaps.Min()}..{gaps.Max()} ms");
            await Post("disconnect", new { });
            await Wait(() => client.State == ConnectionState.Backoff);
            await Wait(() => client.State == ConnectionState.Connected);
            Console.WriteLine("PASS reconnect");
            var pongs = client.Pongs;
            await Wait(() => client.Pongs > pongs);
            await Post("pong/false", new { });
            try { await Wait(() => client.State == ConnectionState.Backoff); }
            finally { await Post("pong/true", new { }); }
            pongs = client.Pongs;
            await Wait(() => client.State == ConnectionState.Connected && client.Pongs > pongs);
            Console.WriteLine("PASS pong timeout and recovery");
        }
        finally { timeout.Cancel(); await worker; }
    }
}
