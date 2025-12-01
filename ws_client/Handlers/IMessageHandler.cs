using Newtonsoft.Json.Linq;

namespace AtS.GGintegration.ws_client.Handlers;

public interface IMessageHandler
{
    string MessageType { get; }
    void Handle(JObject data);
}
