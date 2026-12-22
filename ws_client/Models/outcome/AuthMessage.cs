using Newtonsoft.Json;

namespace AtS.GGintegration.ws_client.Models.outcome;

public class AuthMessage : OutMessage
{
    public override string Type => "auth";

    [JsonProperty("data")]
    public AuthData Data { get; set; }

    public AuthMessage(int userId, string token = "" )
    {
        Data = new AuthData
        {
            UserId = userId,
            Token = token
        };
    }
}

public class AuthData
{
    [JsonProperty("user_id")]
    public int UserId { get; set; } = 0;

    [JsonProperty("token")]
    public string Token { get; set; } = "";
}