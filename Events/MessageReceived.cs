namespace AtS.GGintegration.Events;

internal sealed class MessageReceived(string channelId, long userId, string userName, long messageId, long? timestamp, string text)
{
    public string ChannelId { get; } = channelId;
    public long UserId { get; } = userId;
    public string UserName { get; } = userName;
    public long MessageId { get; } = messageId;
    public long? Timestamp { get; } = timestamp;
    public string Text { get; } = text;
}
