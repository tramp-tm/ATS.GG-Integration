using Newtonsoft.Json;

namespace AtS.GGintegration.ws_client.Models.@out;

public class PingMessage : OutMessage
{
    public override string Type => "ping";

    [JsonProperty("data")]
    public object Data { get; set; } = new { };
}