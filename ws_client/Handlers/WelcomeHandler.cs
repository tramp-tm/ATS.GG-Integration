using System;
using AtS.GGintegration.ws_client.Models.income;
using Newtonsoft.Json.Linq;

namespace AtS.GGintegration.ws_client.Handlers;

public class WelcomeHandler(Func<bool> callback) : IMessageHandler
{
    public string MessageType => "welcome"; // соответствует полю "type" в JSON

    public void Handle(JObject data)
    {
        var msgData = data.ToObject<WelcomeData>();
        Plugin.LogInfo($"Received welcome message, protocolVersion={msgData.ProtocolVersion}");
        callback?.Invoke();
    }
}
