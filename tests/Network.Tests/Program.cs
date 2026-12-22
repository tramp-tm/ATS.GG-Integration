using System.Net.WebSockets;
using AtS.GGintegration.GoodGame;
using AtS.GGintegration.GoodGame.Protocol;
using Newtonsoft.Json.Linq;

const string welcome = """{"type":"welcome","data":{"protocolVersion":2}}""";
const string joined = """{"type":"success_join","data":{"channel_id":"42"}}""";
const string pay = """{"type":"payment","data":{"channel_id":42,"amount":"9.99"}}""";
const string chat = """{"type":"message","data":{"channel_id":42,"user_id":1,"user_name":"viewer","message_id":5,"text":"hello"}}""";
const string pong = """{"type":"pong","answer":"pong"}""";
if (args is ["--mock"])
{
    await MockScenario.Run();
    return;
}
if (args is ["--live", var channel])
{
    if (Environment.GetEnvironmentVariable("ATS_GG_MOCK") == "1")
        throw new InvalidOperationException("Unset ATS_GG_MOCK before testing the live endpoint.");
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
    var live = new GoodGameClient(channel, _ => { }, Console.WriteLine);
    var task = live.RunAsync(timeout.Token);
    while (!task.IsCompleted && !timeout.IsCancellationRequested && live.Pongs == 0) await Task.Delay(50);
    Check(live.State == ConnectionState.Connected && live.Pongs > 0, "guest joined requested channel and received pong");
    timeout.Cancel();
    await task.WaitAsync(TimeSpan.FromSeconds(5));
    Check(live.State == ConnectionState.Stopped, "live shutdown");
    return;
}

// Real WebSocket framing over memory, including a split inside a UTF-8 character.
using (var stream = new MemoryStream())
using (var server = WebSocket.CreateFromStream(stream, true, null, Timeout.InfiniteTimeSpan))
using (var transport = new ChatSocket())
using (var deadline = new CancellationTokenSource(3000))
{
    var ct = deadline.Token;
    var text = new string((char)0x42F, 3000);
    var payment = JObject.Parse(pay);
    payment["data"]!["message"] = text;
    var bytes = System.Text.Encoding.UTF8.GetBytes(payment.ToString());
    int split = Array.IndexOf(bytes, (byte)0xD0) + 1;
    await server.SendAsync(bytes.AsMemory(0, split), WebSocketMessageType.Text, false, ct);
    await server.SendAsync(bytes.AsMemory(split), WebSocketMessageType.Text, true, ct);
    await server.SendAsync(new byte[65536].AsMemory(), WebSocketMessageType.Text, true, ct);
    await server.SendAsync(new byte[65537].AsMemory(), WebSocketMessageType.Text, true, ct);
    await server.SendAsync(System.Text.Encoding.UTF8.GetBytes(pong).AsMemory(), WebSocketMessageType.Text, true, ct);
    await server.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, ct);
    stream.Position = 0;
    using var peer = WebSocket.CreateFromStream(stream, false, null, Timeout.InfiniteTimeSpan);
    Check(Decoder.Decode(await transport.ReceiveAsync(peer, ct)) is Payment p && p.Message == text,
        "fragmented payment above 4 KiB preserves UTF-8 comment");
    Check((await transport.ReceiveAsync(peer, ct))?.Length == 65536, "accept exact message limit");
    Check(await transport.ReceiveAsync(peer, ct) == string.Empty && await transport.ReceiveAsync(peer, ct) == pong,
        "signal oversize as invalid and preserve next message");
}

var wire = new Script(joined, pay, welcome, welcome, joined.Replace("42", "43"), pay, chat, joined,
    pay.Replace("42", "43"), chat.Replace("42", "43"), "{", pay, pong, chat);
var events = new List<Incoming>();
var warnings = new List<string>();
using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(3));
var client = new GoodGameClient("42", events.Add, warnings.Add, () => wire);
var run = client.RunAsync(stop.Token);
Check(wire.Sent.SequenceEqual(["join:42", "ping"]), "one join after welcome and ping after matching join");
Check(events is [Payment { Amount: 9.99m }, ChatMessage { Text: "hello" }], "only matching live events in order");
Check(client.State == ConnectionState.Connected && client.Pongs == 1, "pong acknowledged");
using (var duplicate = new CancellationTokenSource(100))
{
    var blocked = false;
    try { await client.RunAsync(duplicate.Token); }
    catch (InvalidOperationException) { blocked = true; }
    Check(blocked && client.State == ConnectionState.Connected && wire.Disposals == 0, "second start cannot replace active session");
}
stop.Cancel();
await run.WaitAsync(TimeSpan.FromSeconds(2));
Check(wire.Disposals == 1 && client.State == ConnectionState.Stopped, "cancel pending receive and dispose once");

const string error = """{"type":"error","data":{"errorMsg":"private-marker","error_num":12}}""";
foreach (var rejected in new[] { new Script(welcome.Replace("2", "1")), new Script(welcome, error) })
{
    warnings.Clear();
    using var deadline = new CancellationTokenSource(2000);
    await new GoodGameClient("42", events.Add, warnings.Add, () => rejected).RunAsync(deadline.Token);
    Check(!deadline.IsCancellationRequested && rejected.Disposals == 1 && warnings.Count == 1 &&
        !warnings.Single().Contains("private-marker"), "version or join rejection stops without payload logging");
}

var attempts = new List<Script>();
var waits = new List<int>();
using var lifetime = new CancellationTokenSource(3000);
var retry = new GoodGameClient("42", events.Add, warnings.Add, () =>
{
    var socket = attempts.Count switch
    {
        8 => new Script(welcome, joined, pay, "close"),
        9 => new Script(pay, joined, pay, welcome, joined, chat, "close"),
        _ => new Script("close")
    };
    attempts.Add(socket);
    return socket;
}, delay: (ms, ct) =>
{
    waits.Add(ms);
    return waits.Count < 10 ? Task.CompletedTask : Task.Delay(Timeout.Infinite, ct);
});
var worker = retry.RunAsync(lifetime.Token);
Check(waits.SequenceEqual([1000, 2000, 4000, 8000, 16000, 32000, 60000, 60000, 1000, 1000]), "uncapped attempts, capped delay, reset on join");
Check(retry.State == ConnectionState.Backoff && attempts.All(s => s.Disposals == 1), "dispose before backoff");
Check(events is [Payment, ChatMessage, Payment, ChatMessage], "fresh handshake on every connection");
lifetime.Cancel();
await worker.WaitAsync(TimeSpan.FromSeconds(2));
Check(attempts.Count == 10 && retry.State == ConnectionState.Stopped, "cancel during backoff");

foreach (var (phase, stalled) in new[] { ("welcome", new Script()), ("join", new Script(welcome)),
    ("missing pong despite chat", new Script(welcome, joined, chat)), ("heartbeat", new Script(welcome, joined, pong)),
    ("peer close", new Script(welcome, joined, "close")) })
{
    using var deadline = new CancellationTokenSource(3000);
    var retries = 0;
    var timed = new GoodGameClient("42", _ => { }, warnings.Add, () => stalled, timeoutMs: 120, heartbeatMs: 30,
        delay: (_, ct) => { retries++; deadline.Cancel(); return Task.CompletedTask; });
    await timed.RunAsync(deadline.Token);
    Check(retries == 1 && stalled.Disposals == 1, "recover from " + phase);
    if (phase == "heartbeat") Check(timed.Pongs == 1 && stalled.Sent.Count(s => s == "ping") == 2, "next ping on idle channel");
}

foreach (var phase in new[] { ConnectionState.Connecting, ConnectionState.Joining, ConnectionState.Connected })
{
    using var cancel = new CancellationTokenSource(2000);
    var socket = new Script(welcome, joined) { Stall = phase };
    var session = new GoodGameClient("42", events.Add, warnings.Add, () => socket);
    var operation = session.RunAsync(cancel.Token);
    Check(session.State == phase && !operation.IsCompleted, "pending I/O: " + phase);
    cancel.Cancel();
    await operation.WaitAsync(TimeSpan.FromSeconds(1));
    Check(socket.Disposals == 1 && session.State == ConnectionState.Stopped, "cancel I/O: " + phase);
}

static void Check(bool success, string description)
{
    Console.WriteLine((success ? "PASS " : "FAIL ") + description);
    if (!success) Environment.ExitCode = 1;
}

internal sealed class Script(params string[] frames) : IChatSocket
{
    private readonly Queue<string> _frames = new(frames);
    public readonly List<string> Sent = [];
    public int Disposals;
    public ConnectionState Stall { get; init; }
    public Task ConnectAsync(CancellationToken token) => Stall == ConnectionState.Connecting
        ? Task.Delay(Timeout.Infinite, token) : Task.CompletedTask;
    public Task SendAsync(string json, CancellationToken token)
    {
        var root = JObject.Parse(json);
        Sent.Add(root["type"]?.ToString() == "join" ? "join:" + root["data"]?["channel_id"] : (string)root["type"]!);
        var stage = (string)root["type"]! == "join" ? ConnectionState.Joining : ConnectionState.Connected;
        return Stall == stage ? Task.Delay(Timeout.Infinite, token) : Task.CompletedTask;
    }
    public async Task<string?> ReceiveAsync(CancellationToken token)
    {
        if (_frames.TryDequeue(out var frame)) return frame == "close" ? null : frame;
        await Task.Delay(Timeout.Infinite, token);
        return null;
    }
    public void Dispose() => Disposals++;
}
