using System;
using AtS.GGintegration.ws_client.Models.income;
using Newtonsoft.Json.Linq;

namespace AtS.GGintegration.ws_client.Handlers;

internal sealed class JoinHandler(string channel, Action confirmed) : IMessageHandler
{
    public string MessageType => "success_join";

    public void Handle(JObject data)
    {
        var msgData = data.ToObject<JoinData>();
        if (msgData?.ChannelId == channel) confirmed();
    }
}
