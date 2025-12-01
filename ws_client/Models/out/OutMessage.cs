using Newtonsoft.Json;

namespace AtS.GGintegration.ws_client.Models.@out;

public abstract class OutMessage
{
    [JsonProperty("type")]
    public abstract string Type { get; }
}