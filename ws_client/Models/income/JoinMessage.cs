using AtS.GGintegration.ws_client.Models.income;
using Newtonsoft.Json;

namespace AtS.GGintegration.ws_client.Models.income;

public class JoinMessage: BaseMessage
{
    public JoinData Data { get; set; }
}

public class JoinData
{
    [JsonProperty("channel_id")]
    public string ChannelId { get; set; } = "";

    [JsonProperty("channel_name")]
    public string ChannelName { get; set; }

    [JsonProperty("channel_key")]
    public string channelKey { get; set; }
}