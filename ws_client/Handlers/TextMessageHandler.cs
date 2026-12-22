using System;
using System.Collections.Generic;
using AtS.GGintegration.ws_client.Models.income;
using Newtonsoft.Json.Linq;

namespace AtS.GGintegration.ws_client.Handlers;

public class TextMessageHandler() : IMessageHandler
{
    public string MessageType => "message";

public void Handle(JObject data)
{
    var msgData = data.ToObject<MessageData>();
    string text = msgData.Text?.Trim() ?? "";

    Plugin.LogInfo($"Чат: {msgData.UserName}: {text}");

    if (msgData.Text.StartsWith("!")){
        DonatController.Message(text, msgData.UserName);
    }
}

}