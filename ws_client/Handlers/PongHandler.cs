using Newtonsoft.Json.Linq;

namespace AtS.GGintegration.ws_client.Handlers;


public class PongHandler : IMessageHandler
{
    public string MessageType => "pong";

    public void Handle(JObject data)
    {
        Plugin.LogInfo("[HEARTBEAT] PONG получен");
    }
}