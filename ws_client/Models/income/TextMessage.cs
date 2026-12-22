using Newtonsoft.Json;

namespace AtS.GGintegration.ws_client.Models.income
{
    public class TextMessage : BaseMessage
    {
        public MessageData? Data { get; set; }
    }

    public class MessageData
    {
        [JsonProperty("channel_id")]
        public string? ChannelID { get; set; }

        [JsonProperty("user_id")]
        public int UserID { get; set; }

        [JsonProperty("user_name")]
        public string? UserName { get; set; }

        [JsonProperty("text")]
        public string? Text { get; set; }

        [JsonProperty("timestamp")]
        public long Timestamp { get; set; }
    }

}
