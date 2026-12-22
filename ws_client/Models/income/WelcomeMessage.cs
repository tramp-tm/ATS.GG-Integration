namespace AtS.GGintegration.ws_client.Models.income;

public class WelcomeMessage : BaseMessage
{
    public WelcomeData? Data { get; set; }
}

public class WelcomeData
{
    public float ProtocolVersion { get; set; }
}