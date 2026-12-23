namespace AtS.GGintegration.GoodGame.Protocol;

internal abstract class Incoming;

internal sealed class Welcome(int protocolVersion) : Incoming
{
    public int ProtocolVersion { get; } = protocolVersion;
}

internal sealed class JoinSuccess(string channelId) : Incoming
{
    public string ChannelId { get; } = channelId;
}

internal sealed class UnjoinResult(bool success) : Incoming
{
    public bool Success { get; } = success;
}

internal sealed class Pong : Incoming;

internal sealed class ServerError(string? channelId, string message, long? code) : Incoming
{
    public string? ChannelId { get; } = channelId;
    public string Message { get; } = message;
    public long? Code { get; } = code;
}

internal sealed class Payment(string channelId, decimal amount, long? userId, string? userName, string? message) : Incoming
{
    public string ChannelId { get; } = channelId;
    public decimal Amount { get; } = amount;
    public long? UserId { get; } = userId;
    public string? UserName { get; } = userName;
    public string? Message { get; } = message;
}

internal sealed class ChatMessage(string channelId, long userId, string userName, long messageId, long? timestamp, string text) : Incoming
{
    public string ChannelId { get; } = channelId;
    public long UserId { get; } = userId;
    public string UserName { get; } = userName;
    public long MessageId { get; } = messageId;
    public long? Timestamp { get; } = timestamp;
    public string Text { get; } = text;
}
