using System;
using System.Threading;
using System.Threading.Tasks;
using AtS.GGintegration.Events;
using AtS.GGintegration.GoodGame;
using AtS.GGintegration.GoodGame.Protocol;
using AtS.GGintegration.Interaction;

namespace AtS.GGintegration.ws_client;

internal sealed class DonatClient(string channel, PluginConfig settings, Func<bool> canExecute)
{
    private readonly Action<GameCommand> _execute = new DonatController().Execute;
    private readonly CommandQueue _pending = new(Plugin.LogWarning);
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _worker;
    private bool _stopped;

    public void Start()
    {
        if (_worker != null || _stopped) return;
        var client = new GoodGameClient(channel, Accept, Plugin.LogWarning);
        _worker = Task.Run(() => client.RunAsync(_lifetime.Token));
    }

    public void Drain() => _pending.Drain(canExecute, _execute);

    public void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        _pending.Close();
        _lifetime.Cancel();
        _ = ReleaseAsync();
    }

    private async Task ReleaseAsync()
    {
        try { if (_worker != null) await _worker.ConfigureAwait(false); }
        catch (Exception ex) { Plugin.LogError(ex); }
        finally { _lifetime.Dispose(); }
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
        if (donation != null && snapshot.Rules.Match(donation) is GameCommand command) _pending.Enqueue(command);
    }
}
