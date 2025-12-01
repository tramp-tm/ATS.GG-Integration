namespace AtS.GGintegration.ws_client.Models.@in;

public class WelcomeMessage : BaseMessage
{
    public WelcomeData? Data { get; set; }
}

public class WelcomeData
{
    public float ProtocolVersion { get; set; }
}