// GoodGame Chat/protocol2.md: comments removed; success_join reduced to the relevant fields.
internal static class Fixtures
{
    internal const string Welcome = """{"type":"welcome","data":{"protocolVersion":2}}""";
    internal const string Joined = """{"type":"success_join","data":{"channel_id":"5","channel_name":"Марафон по ...","channel_key":"Miker"}}""";
    internal const string Payment = """
        {"type":"payment","data":{
          "userId":"779436","userName":"marked0ne","channel_id":"15365","amount":"1111.00",
          "message":"ну с ДР. С НГ тада","voice":"","total":0,"title":"","link":"","gift":0,"is_commission_covered":false}}
        """;
    internal const string Message = """
        {"type":"message","data":{
          "channel_id":"15365","user_id":162675,"user_name":"Resmile","user_rights":0,"premium":1,
          "premiums":["15365","40756"],"resubs":{"15365":4,"40756":2},"staff":0,"color":"silver",
          "icon":"none","role":"","mobile":0,"payments":2,"paymentsAll":{"5":2,"6515":2,"15365":2,"183946":1},
          "gg_plus_tier":0,"isStatus":0,"message_id":1693043578692,"timestamp":1693043579,
          "text":"Miker, :panic:","regtime":1371037120}}
        """;
}
