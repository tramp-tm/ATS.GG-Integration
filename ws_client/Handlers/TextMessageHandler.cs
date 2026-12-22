using System;
using AtS.GGintegration.ws_client.Models.income;
using Newtonsoft.Json.Linq;

namespace AtS.GGintegration.ws_client.Handlers;

internal sealed class TextMessageHandler(string channel, Action<int, string, bool> enqueue) : IMessageHandler
{
    public string MessageType => "message";

    public void Handle(JObject data)
    {
        var message = data.ToObject<MessageData>();
        if (message == null || message.ChannelID != channel || message.Text == null || !message.Text.StartsWith("!")) return;
        var parts = message.Text.Split(new[] { " " }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2 && int.TryParse(parts[1], out int amount) && amount > 0)
            enqueue(amount, message.UserName ?? string.Empty, true);
    }
}
