namespace AtS.GGintegration.Events;

internal sealed class DonationReceived(string channelId, decimal amount, long? userId, string? userName, string? message)
{
    public string ChannelId { get; } = channelId;
    public decimal Amount { get; } = amount;
    public long? UserId { get; } = userId;
    public string? UserName { get; } = userName;
    public string? Message { get; } = message;
}
