using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AtS.GGintegration.GoodGame.Protocol;

internal abstract class Outgoing;

internal sealed class Join(string channelId) : Outgoing
{
    public string ChannelId { get; } = channelId;
}

internal sealed class Unjoin(string channelId) : Outgoing
{
    public string ChannelId { get; } = channelId;
}

internal sealed class Ping : Outgoing;

internal static class Encoder
{
    public static string Encode(Outgoing message) => message switch
    {
        Join join => Frame("join", new JObject
        {
            ["channel_id"] = join.ChannelId, ["hidden"] = 0, ["mobile"] = false, ["reload"] = false
        }),
        Unjoin unjoin => Frame("unjoin", new JObject { ["channel_id"] = unjoin.ChannelId }),
        Ping => Frame("ping", new JObject()),
        _ => throw new ArgumentOutOfRangeException(nameof(message))
    };

    private static string Frame(string type, JObject data) =>
        new JObject { ["type"] = type, ["data"] = data }.ToString(Formatting.None);
}
