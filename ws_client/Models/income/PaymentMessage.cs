namespace AtS.GGintegration.ws_client.Models.income;

public class PaymentMessage : BaseMessage
{
    public PaymentData? Data { get; set; }
}

public class PaymentData
{
    public long UserId { get; set; }
    public string? UserName { get; set; }
    public string Channel_Id { get; set; }
    public string Amount { get; set; }
    public string Message { get; set; } = "";
}