using System.Diagnostics;
using System.Net.WebSockets;
using AtS.GGintegration;
using AtS.GGintegration.GoodGame;

if (args.Length != 1 || !File.Exists(args[0]))
{
    Console.Error.WriteLine("Укажите путь к существующему ATS.GG-Integration.cfg");
    return 1;
}
var path = Path.GetFullPath(args[0]);
var prices = Prices.Read(path);
var chat = new Chat();
var gate = new object();
CancellationTokenSource? batch = null;
int sent = 0, total = 0;
string result = "";
void Stop() { lock (gate) batch?.Cancel(); }

var host = MockEndpoint.Host;
var builder = WebApplication.CreateBuilder();
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.WebHost.ConfigureKestrel(options =>
{
    options.Listen(MockEndpoint.Address, MockEndpoint.Port);
    options.Limits.MaxRequestBodySize = 32768;
});
var app = builder.Build();
app.UseWebSockets();
app.Use(async (context, next) =>
{
    var request = context.Request;
    if (request.Host.Value != host ||
        (request.Method == "POST" && request.Headers["X-Mock"] != "1"))
    { context.Response.StatusCode = 403; return; }
    context.Response.Headers.CacheControl = "no-store";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    await next();
});
app.MapGet("/", () => Results.File(Path.Combine(AppContext.BaseDirectory, "panel.html"), "text/html; charset=utf-8"));
app.MapGet("/chat2/", (HttpContext context) => chat.Serve(context, prices.Channel, Stop));
app.MapGet("/status", () =>
{
    lock (gate) return new { prices.Channel, prices.Actions, chat.Joined, chat.Pong, running = batch != null, sent, total, result };
});
app.MapPost("/reload", () =>
{
    lock (gate)
    {
        if (batch != null) return Results.Conflict("Сначала остановите серию");
        try
        {
            var updated = Prices.Read(path);
            if (updated.Channel != prices.Channel) return Results.Conflict("Канал изменён. Перезапустите сервер.");
            prices = updated;
            return Results.Ok();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        { return Results.BadRequest("Не удалось прочитать конфигурацию. Проверьте файл."); }
    }
});
app.MapPost("/disconnect", () => { Stop(); chat.Disconnect(); });
app.MapPost("/pong/{enabled:bool}", (bool enabled) => { chat.Pong = enabled; });
app.MapPost("/stop", Stop);
app.MapPost("/send", async (Manual input, CancellationToken ct) =>
{
    if (!chat.Joined) return Results.Conflict("Мод не подключён");
    if (input.Kind is not ("payment" or "message") || input.Name?.Length > 80 || input.Text?.Length > 2000 ||
        (input.Kind == "payment" ? AmountParser.Parse(input.Amount) == null : string.IsNullOrWhiteSpace(input.Text)))
        return Results.BadRequest("Проверьте сумму или сообщение");
    try { await chat.Event(prices.Channel, input.Kind, input.Name ?? "", input.Text ?? "", input.Amount, ct); }
    catch (Exception ex) when (ex is WebSocketException or IOException or ObjectDisposedException)
    { return Results.Conflict("Соединение прервано"); }
    return Results.Ok();
});
app.MapPost("/run", (Batch input) =>
{
    lock (gate)
    {
        if (!chat.Joined || batch != null) return Results.Conflict("Нет подключения или серия уже идёт");
        if (input.Count is < 1 or > 10000 || input.Actions is not { Length: > 0 } || input.Name?.Length > 80)
            return Results.BadRequest("Выберите действия и количество от 1 до 10 000");
        var amounts = new List<string>();
        foreach (var key in input.Actions.Distinct())
        {
            if (key == null || !prices.Actions.TryGetValue(key, out int price) || price <= 0 ||
                prices.Actions.Values.Count(value => value == price) != 1)
                return Results.BadRequest("Действие отключено, отсутствует или имеет конфликт цены");
            amounts.Add(price.ToString());
        }
        sent = 0;
        total = input.Count;
        result = "Идёт отправка";
        batch = new CancellationTokenSource();
        _ = Generate(amounts, input.Count, input.Name ?? "Mock", batch);
        return Results.Ok();
    }
});

async Task Generate(List<string> amounts, int count, string name, CancellationTokenSource source)
{
    var outcome = "Завершено";
    var clock = Stopwatch.StartNew();
    var ct = source.Token;
    try
    {
        // Absolute offsets avoid drift. Independent draws allow bursts and quiet periods.
        var offsets = Enumerable.Range(0, count).Select(_ => Random.Shared.NextDouble() * 10000).Order().ToArray();
        foreach (var offset in offsets)
        {
            var delay = offset - clock.Elapsed.TotalMilliseconds;
            if (delay > 0) await Task.Delay(TimeSpan.FromMilliseconds(delay), ct);
            ct.ThrowIfCancellationRequested();
            var amount = amounts[Random.Shared.Next(amounts.Count)];
            await chat.Event(prices.Channel, "payment", name, "", amount, CancellationToken.None);
            lock (gate) sent++;
        }
        var remaining = TimeSpan.FromSeconds(10) - clock.Elapsed;
        if (remaining > TimeSpan.Zero) await Task.Delay(remaining, ct);
    }
    catch (OperationCanceledException) { outcome = "Остановлено"; }
    catch (Exception ex) { outcome = "Сбой отправки"; app.Logger.LogWarning("Batch failed: {Type}", ex.GetType().Name); }
    finally
    {
        lock (gate) { result = outcome; batch = null; source.Dispose(); }
    }
}

app.Lifetime.ApplicationStopping.Register(() => { Stop(); chat.Disconnect(); });
app.Lifetime.ApplicationStarted.Register(() => Console.WriteLine($"GoodGame Mock: http://{host}/"));
app.Run();
return 0;

internal record Manual(string Kind, string? Name, string? Text, string? Amount);
internal record Batch(string[] Actions, int Count, string? Name);
