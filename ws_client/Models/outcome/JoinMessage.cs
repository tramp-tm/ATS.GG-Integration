using Newtonsoft.Json;

namespace AtS.GGintegration.ws_client.Models.outcome;

public class JoinMessage : OutMessage
{
    public override string Type => "join";

    [JsonProperty("data")]
    public JoinData Data { get; set; }

    public JoinMessage(string channelId, bool hidden = false, bool reload = false)
    {
        Data = new JoinData
        {
            ChannelId = channelId,
            Hidden = hidden,
            Reload = reload
        };
    }
}

public class JoinData
{
    [JsonProperty("channel_id")]
    public string ChannelId { get; set; } = "";

    [JsonProperty("hidden")]
    public bool Hidden { get; set; }

    [JsonProperty("reload")]
    public bool Reload { get; set; }
}