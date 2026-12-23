using System;
using System.Globalization;
using AtS.GGintegration.GoodGame.Protocol;
using Newtonsoft.Json.Linq;

CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
Check(Decoder.Decode(Fixtures.Payment) is Payment
    { ChannelId: "15365", UserId: 779436, UserName: "marked0ne", Amount: 1111m, Message: "ну с ДР. С НГ тада" },
    "v2 payment uses camelCase and amount, not total");
Check(Decoder.Decode(Fixtures.Message) is ChatMessage
    { ChannelId: "15365", UserId: 162675, UserName: "Resmile", MessageId: 1693043578692, Timestamp: 1693043579, Text: "Miker, :panic:" },
    "v2 message uses snake_case and 64-bit ID");

Check(Decoder.Decode(Fixtures.Welcome) is Welcome { ProtocolVersion: 2 }, "welcome version");
Check(Decoder.Decode(Fixtures.Joined) is JoinSuccess { ChannelId: "5" }, "success_join");
Check(Decoder.Decode("""{"type":"success_join","data":{"channel_id":42}}""") is JoinSuccess { ChannelId: "42" }, "numeric channel");
Check(Decoder.Decode("""{"type":"unjoin","data":{"success":true}}""") is UnjoinResult { Success: true }, "unjoin response");
Check(Decoder.Decode("""{"type":"pong","answer":"pong"}""") is Pong, "observed pong without data");
Check(Decoder.Decode("""{"type":"pong","data":{}}""") is Pong, "pong envelope");
Check(Decoder.Decode("""{"type":"error","data":{"channel_id":"5","errorMsg":"Нельзя забанить самого себя"}}""")
    is ServerError { ChannelId: "5", Message: "Нельзя забанить самого себя" }, "server error");
Check(Decoder.Decode("""{"type":"error","data":{"error":"test","error_num":12}}""")
    is ServerError { ChannelId: null, Message: "test", Code: 12 }, "error alias without channel");
Check(Decoder.Decode("""{"type":"payment","data":{"channel_id":"5","amount":"99.99","message":null}}""")
    is Payment { Amount: 99.99m, UserName: null, UserId: null, Message: null }, "fraction retained; optional fields absent");
Check(Decoder.Decode("""{"type":"payment","data":{"channel_id":5,"userId":6,"amount":"0.01","message":"2025-01-01T00:00:00Z"}}""")
    is Payment { Amount: 0.01m, UserId: 6, Message: "2025-01-01T00:00:00Z" }, "no pricing or date conversion");
Check(Decoder.Decode("""{"type":"message","data":{"channel_id":"r128","user_id":"42","user_name":"viewer","message_id":"12","text":"!donate 50"}}""")
    is ChatMessage { ChannelId: "r128", UserId: 42, MessageId: 12, Timestamp: null, Text: "!donate 50" }, "no command parsing");

foreach (var amount in new[] { "0", "-1", "1,5", "NaN", "1e3", "999999999999999999999999999999", "9.999999999999999999999999999999" })
    Check(Decoder.Decode(Fixtures.Payment.Replace("1111.00", amount)) == null, "invalid or inexact amount: " + amount);
foreach (var field in new[] { "channel_id", "user_id", "user_name", "message_id", "text" })
    Check(Decoder.Decode(Fixtures.Message.Replace(field, "missing")) == null, "missing message field: " + field);
Check(Decoder.Decode(Fixtures.Payment.Replace("amount", "other")) == null, "total cannot replace amount");
Check(Decoder.Decode(Fixtures.Message.Replace("1693043578692", "9223372036854775808")) == null, "overflowing message id");
Check(Decoder.Decode(Fixtures.Joined.Replace("channel_id", "other")) == null, "missing channel");
Check(Decoder.Decode(Fixtures.Welcome.Replace("protocolVersion", "other")) == null, "missing version");
Check(Decoder.Decode("""{"type":"future","data":{}}""") == null, "unknown event");
Check(Decoder.Decode("""{"type":"payment","data":[]}""") == null, "non-object payload");
Check(Decoder.Decode("""{"type":"pong","type":"pong"}""") == null, "duplicate property");
Check(Decoder.Decode(Fixtures.Payment + Fixtures.Payment) == null, "one envelope per frame");
Check(Decoder.Decode(null) == null && Decoder.Decode("{") == null && Decoder.Decode(Fixtures.Payment) is Payment, "malformed input isolated");

CheckFrame(new Join("5"), """{"type":"join","data":{"channel_id":"5","hidden":0,"mobile":false,"reload":false}}""");
CheckFrame(new Unjoin("5"), """{"type":"unjoin","data":{"channel_id":"5"}}""");
CheckFrame(new Ping(), """{"type":"ping","data":{}}""");

static void CheckFrame(Outgoing message, string expected) =>
    Check(JToken.DeepEquals(JObject.Parse(expected), JObject.Parse(Encoder.Encode(message))), message.GetType().Name);

static void Check(bool success, string name)
{
    Console.WriteLine((success ? "PASS " : "FAIL ") + name);
    if (!success) Environment.ExitCode = 1;
}
