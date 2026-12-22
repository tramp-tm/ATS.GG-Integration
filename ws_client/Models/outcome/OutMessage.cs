using Newtonsoft.Json;

namespace AtS.GGintegration.ws_client.Models.outcome;

public abstract class OutMessage
{
    [JsonProperty("type")]
    public abstract string Type { get; }
}