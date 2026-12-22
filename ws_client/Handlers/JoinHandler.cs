using AtS.GGintegration.ws_client.Models.income;
using Newtonsoft.Json.Linq;

namespace AtS.GGintegration.ws_client.Handlers;

public class JoinHandler: IMessageHandler
{
    GameBridge gb =new  GameBridge();
    public string MessageType => "success_join";

    public void Handle(JObject data)
    {
        var msgData = data.ToObject<JoinData>();
        string channelId = msgData.ChannelId;
        string channelKey = msgData.channelKey;
        string channelName = msgData.ChannelName;

        Plugin.LogInfo($"joined to : {channelId}");

        gb.Notify($"Sucsess join to channel '{channelKey}'", $"{channelKey} / {channelName}");
    }
}