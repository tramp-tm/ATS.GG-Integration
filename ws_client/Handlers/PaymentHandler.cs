using System;
using System.Globalization;
using AtS.GGintegration.ws_client.Models.income;
using Newtonsoft.Json.Linq;

namespace AtS.GGintegration.ws_client.Handlers;

internal sealed class PaymentHandler(string channel, Action<int, string, bool> enqueue) : IMessageHandler
{
    public string MessageType => "payment";

    public void Handle(JObject data)
    {
        var msgData = data.ToObject<PaymentData>();
        if (msgData == null || msgData.Channel_Id != channel ||
            !decimal.TryParse(msgData.Amount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ||
            value <= 0 || value > int.MaxValue) return;
        int amount = (int)decimal.Round(value, MidpointRounding.ToEven);
        if (amount > 0) enqueue(amount, msgData.UserName ?? string.Empty, false);
    }
}