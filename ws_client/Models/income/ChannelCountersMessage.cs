namespace AtS.GGintegration.ws_client.Models.income;

public class ChannelCountersMessage
{
    public CounterData? Data { get; set; }
}

public class CounterData
{
    public string? Channel_Id { get; set; }
    public int Clients_In_Channel { get; set; }
    public int Users_In_Channel { get; set; }
}
