using System.Collections.Generic;
using Newtonsoft.Json;
using System;
using Newtonsoft.Json.Linq;

namespace AtS.GGintegration.ws_client.Handlers;

public class MessageDispatcher
{
    private readonly Dictionary<string, List<IMessageHandler>> _handlers = new();

    public void Register(IMessageHandler handler)
    {
        if (!_handlers.ContainsKey(handler.MessageType))
            _handlers[handler.MessageType] = new List<IMessageHandler>();

        _handlers[handler.MessageType].Add(handler);
    }

    public void Dispatch(string json)
    {
        var msg = JObject.Parse(json);
        string type = msg["type"]?.ToString();
        var data = msg["data"] as JObject;

        if (_handlers.TryGetValue(type, out var handlers))
        {
            foreach (var h in handlers)
            {
                try { h.Handle(data); }
                catch (Exception ex) { Plugin.LogInfo($"Error in handler {h.GetType().Name}: {ex}"); }
            }
        }
        else
        {
            Plugin.LogDebug($"No handler registered for type '{type}'");
        }
    }
}
