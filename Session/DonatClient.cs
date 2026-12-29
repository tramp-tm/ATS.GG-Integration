using System;
using System.Threading;
using System.Threading.Tasks;
using AtS.GGintegration.Events;
using AtS.GGintegration.Game;
using AtS.GGintegration.GoodGame;
using AtS.GGintegration.GoodGame.Protocol;
using AtS.GGintegration.Interaction;

namespace AtS.GGintegration.ws_client;

internal sealed class DonatClient(string channel, PluginConfig settings, Func<bool> canExecute, SessionLog log, GameBridge bridge)
{
    private readonly Action<GameCommand> _execute = new DonatController(log, bridge).Execute;
    private readonly CommandQueue _pending = new(message => Warn(log, message));
    private CancellationTokenSource? _lifetime;
    private Task _worker = Task.CompletedTask;
    private bool _stopped;
    public int Pending => _pending.Count;

    private static void Warn(SessionLog journal, string message)
    {
        journal.Write(message, true);
        Plugin.LogWarning(message);
    }

    public void Start()
    {
        if (_lifetime != null || _stopped) return;
        _lifetime = new CancellationTokenSource();
        var token = _lifetime.Token;
        var previous = _worker;
        _worker = Task.Run(async () =>
        {
            await previous.ConfigureAwait(false);
            if (token.IsCancellationRequested) return;
            try
            {
                var client = new GoodGameClient(channel, Accept, message => Warn(log, message), changed: log.Connection);
                await client.RunAsync(token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) return;
                log.Write($"Ошибка клиента: {ex.GetType().Name}", true);
                Plugin.LogError(ex);
            }
        });
    }

    public void Reconnect()
    {
        if (_stopped) return;
        log.Write("Переподключение вручную");
        CancelWorker();
        Start();
    }

    public void Drain() => _pending.Drain(canExecute, _execute);

    public void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        _pending.Close();
        log.Close();
        CancelWorker();
    }

    private void CancelWorker()
    {
        var lifetime = _lifetime;
        if (lifetime == null) return;
        _lifetime = null;
        try { lifetime.Cancel(); }
        finally { _ = ReleaseAsync(_worker, lifetime); }
    }

    private static async Task ReleaseAsync(Task worker, CancellationTokenSource lifetime)
    {
        try { await worker.ConfigureAwait(false); }
        finally { lifetime.Dispose(); }
    }

    // Read one published snapshot per frame from GoodGame, never live ConfigEntry values.
    private void Accept(Incoming message)
    {
        var snapshot = settings.Snapshot;
        var donation = message switch
        {
            Payment p => new DonationReceived(p.ChannelId, p.Amount, p.UserId, p.UserName, p.Message),
            ChatMessage m when snapshot.Debug => DebugCommandParser.Parse(new MessageReceived(
                m.ChannelId, m.UserId, m.UserName, m.MessageId, m.Timestamp, m.Text)),
            _ => null
        };
        if (donation == null) return;
        if (!snapshot.IsInteractive(donation.Message))
            log.Donation(donation, "нет ключевого слова");
        else if (snapshot.Rules.Match(donation) is GameCommand command)
            log.Donation(donation, _pending.Enqueue(command) ? command.Action.ToString() : "очередь переполнена");
        else log.Donation(donation, "нет действия");
    }
}
