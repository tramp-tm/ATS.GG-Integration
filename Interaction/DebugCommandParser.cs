using System;
using AtS.GGintegration.Events;

namespace AtS.GGintegration.Interaction;

internal static class DebugCommandParser
{
    public static DonationReceived? Parse(MessageReceived message)
    {
        if (!message.Text.StartsWith("!donate ", StringComparison.Ordinal)) return null;
        var parts = message.Text.Split(new[] { ' ' }, 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || AmountParser.Parse(parts[1]) is not decimal amount) return null;
        return new DonationReceived(message.ChannelId, amount, message.UserId, message.UserName,
            parts.Length == 3 ? parts[2] : null);
    }
}
