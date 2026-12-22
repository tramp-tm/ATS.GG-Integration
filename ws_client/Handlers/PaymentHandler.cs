using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AtS.GGintegration.ws_client.Models.income;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AtS.GGintegration.ws_client.Handlers;

public class PaymentHandler() : IMessageHandler
{
    public string MessageType => "payment";

    public void Handle(JObject data)
    {
        var msgData = data.ToObject<PaymentData>();
        // var amount = (msgData.Amount);
        int amount = float.Parse(msgData.Amount, CultureInfo.InvariantCulture).RoundToInt();
        Plugin.LogInfo($"Платёж от {msgData.UserName}: {msgData.Amount} ==  {amount}");

        DonatController.Donat(amount, msgData.Message.Trim(), msgData.UserName);
    }
}