using System.Net.WebSockets;
using System.Text.Json;

internal sealed class Chat
{
    private readonly SemaphoreSlim _writer = new(1);
    private WebSocket? _socket;
    private long _messageId;
    public volatile bool Joined;
    public volatile bool Pong = true;
    public void Disconnect() => _socket?.Abort();

    public async Task Serve(HttpContext context, string channel, Action stop)
    {
        if (!context.WebSockets.IsWebSocketRequest || context.Request.Headers.ContainsKey("Origin"))
        { context.Response.StatusCode = 403; return; }
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        if (Interlocked.CompareExchange(ref _socket, socket, null) != null) return;
        var ct = context.RequestAborted;
        try
        {
            await Send("welcome", new { protocolVersion = 2 }, ct);
            var buffer = new byte[8192];
            while (socket.State == WebSocketState.Open)
            {
                int size = 0;
                ValueWebSocketReceiveResult part;
                do
                {
                    if (size == buffer.Length) return;
                    part = await socket.ReceiveAsync(buffer.AsMemory(size), ct);
                    if (part.MessageType != WebSocketMessageType.Text) return;
                    size += part.Count;
                } while (!part.EndOfMessage);
                using var doc = JsonDocument.Parse(buffer.AsMemory(0, size));
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var type)) continue;
                switch (type.ToString())
                {
                    case "join":
                        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object ||
                            !data.TryGetProperty("channel_id", out var id) || id.ToString() != channel)
                        {
                            await Send("error", new { errorMsg = "Wrong ChannelId" }, ct);
                            return;
                        }
                        await Send("success_join", new { channel_id = channel }, ct);
                        Joined = true;
                        break;
                    case "ping" when Pong: await Send("pong", new { }, ct); break;
                    case "unjoin": await Send("unjoin", new { success = true }, ct); return;
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or JsonException or IOException) { }
        finally { Joined = false; stop(); Interlocked.Exchange(ref _socket, null); }
    }

    public Task Event(string channel, string kind, string name, string text, string? amount, CancellationToken ct) =>
        kind == "payment"
            ? Send(kind, new { channel_id = channel, userId = 1, userName = name, message = text, amount }, ct)
            : Send(kind, new { channel_id = channel, user_id = 1, user_name = name, text,
                message_id = Interlocked.Increment(ref _messageId), timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() }, ct);

    private async Task Send(string type, object data, CancellationToken ct)
    {
        var socket = _socket ?? throw new WebSocketException();
        await _writer.WaitAsync(ct);
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new { type, data });
            await socket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, true, ct);
        }
        finally { _writer.Release(); }
    }
}
