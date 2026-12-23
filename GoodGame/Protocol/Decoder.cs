using System.Globalization;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AtS.GGintegration.GoodGame.Protocol;

internal static class Decoder
{
    public static Incoming? Decode(string? json) => Decode(json, out _);

    public static Incoming? Decode(string? json, out bool malformed)
    {
        malformed = true;
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var reader = new JsonTextReader(new StringReader(json!)) { DateParseHandling = DateParseHandling.None };
            var root = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            if (reader.Read() || root["type"] is not JValue { Value: string type }) return null;
            malformed = false;
            if (type == "pong" && root["data"] is null or JObject) return new Pong();
            var message = root["data"] is JObject data ? Parse(type, data) : null;
            malformed = message == null && type is "welcome" or "success_join" or "unjoin" or "error" or "payment" or "message" or "pong";
            return message;
        }
        catch (JsonException) { return null; }
    }

    private static Incoming? Parse(string type, JObject data)
    {
        var channel = Channel(data["channel_id"]);
        return type switch
        {
            "welcome" when data["protocolVersion"] is JValue { Value: long version } && version is > 0 and <= int.MaxValue =>
                new Welcome((int)version),
            "success_join" when channel != null => new JoinSuccess(channel),
            "unjoin" when data["success"] is JValue { Value: bool success } => new UnjoinResult(success),
            "error" when (Text(data["errorMsg"]) ?? Text(data["error"])) is string error =>
                new ServerError(channel, error, Id(data["error_num"])),
            "payment" when channel != null && AmountParser.Parse(Text(data["amount"])) is decimal amount =>
                new Payment(channel, amount, Id(data["userId"]), Text(data["userName"]), Text(data["message"])),
            "message" when channel != null && Id(data["user_id"]) is long user && Id(data["message_id"]) is long id &&
                Text(data["user_name"]) is string name && Text(data["text"]) is string text =>
                new ChatMessage(channel, user, name, id, Id(data["timestamp"]), text),
            _ => null
        };
    }

    private static string? Text(JToken? token) => (token as JValue)?.Value as string;

    private static long? Id(JToken? token) => token switch
    {
        JValue { Value: long number } when number >= 0 => number,
        JValue { Value: string text } when long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) => id,
        _ => null
    };

    private static string? Channel(JToken? token)
    {
        var value = Text(token) ?? Id(token)?.ToString(CultureInfo.InvariantCulture);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
