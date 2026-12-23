using System;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AtS.GGintegration.GoodGame;

internal sealed class ChatSocket : IChatSocket
{
    internal static readonly Uri Endpoint = new(Environment.GetEnvironmentVariable("ATS_GG_MOCK") == "1"
        ? $"ws://{MockEndpoint.Host}/chat2/" : "wss://chat-1.goodgame.ru/chat2/");
    private readonly ClientWebSocket _socket = new();
    private const int _maxMessageBytes = 64 * 1024;
    // One extra byte distinguishes overflow from an empty final continuation.
    private readonly byte[] _buffer = new byte[_maxMessageBytes + 1];

    public Task ConnectAsync(CancellationToken token) => _socket.ConnectAsync(Endpoint, token);

    public Task SendAsync(string json, CancellationToken token) =>
        _socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(json)), WebSocketMessageType.Text, true, token);

    public Task<string?> ReceiveAsync(CancellationToken token) => ReceiveAsync(_socket, token);

    internal async Task<string?> ReceiveAsync(WebSocket socket, CancellationToken token)
    {
        while (true)
        {
            var size = 0;
            var discard = false;
            WebSocketReceiveResult part;
            do
            {
                if (discard) size = 0;
                part = await socket.ReceiveAsync(new ArraySegment<byte>(_buffer, size, _buffer.Length - size), token)
                    .ConfigureAwait(false);
                if (part.MessageType == WebSocketMessageType.Close) return null;
                size += part.Count;
                if (size > _maxMessageBytes) discard = true;
            } while (!part.EndOfMessage);
            if (part.MessageType == WebSocketMessageType.Text)
                return discard ? string.Empty : Encoding.UTF8.GetString(_buffer, 0, size);
        }
    }

    public void Dispose() => _socket.Dispose();
}
