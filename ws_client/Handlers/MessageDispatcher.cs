using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AtS.GGintegration.ws_client.Handlers;

public class MessageDispatcher
{
    private readonly Dictionary<string, List<IMessageHandler>> _handlers = new();
    private bool _invalidJson;
    private readonly HashSet<IMessageHandler> _invalidPayloads = new();

    public void Register(IMessageHandler handler)
    {
        if (!_handlers.ContainsKey(handler.MessageType))
            _handlers[handler.MessageType] = new List<IMessageHandler>();

        _handlers[handler.MessageType].Add(handler);
    }

    public void Dispatch(string? json)
    {
        if (json == null || string.IsNullOrWhiteSpace(json)) return;
        JObject msg;
        try { msg = JObject.Parse(json); }
        catch (JsonException)
        {
            if (!_invalidJson) Plugin.LogWarning("Invalid GoodGame JSON");
            _invalidJson = true;
            return;
        }
        _invalidJson = false;
        if (msg["type"] is not JValue { Value: string type } || !_handlers.TryGetValue(type, out var handlers)) return;
        var data = msg["data"] as JObject;
        if (data == null && type != "pong") return;

        foreach (var h in handlers)
        {
            try
            {
                h.Handle(data ?? new JObject());
                _invalidPayloads.Remove(h);
            }
            catch (JsonException)
            {
                if (_invalidPayloads.Add(h)) Plugin.LogWarning($"Invalid data for {h.MessageType}");
            }
            catch (Exception ex) { Plugin.LogError(ex); }
        }
    }
}
