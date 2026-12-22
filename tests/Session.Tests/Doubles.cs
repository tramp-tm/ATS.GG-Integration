global using Harmony = Doubles.PatchOwner;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Doubles
{
    public class PatchOwner(string id)
    {
        public static readonly HashSet<string> Owners = new() { "foreign" };
        public static bool FailInstall, FailRemoval;
        public static int Calls;
        public void PatchAll(Type type)
        {
            Calls++;
            Owners.Add(id);
            if (FailInstall) throw new InvalidOperationException("partial patch");
        }
        public void UnpatchSelf()
        {
            if (FailRemoval) throw new InvalidOperationException("unpatch");
            Owners.Remove(id);
        }
    }
    public class Log
    {
        public readonly ConcurrentQueue<string> Lines = new();
        public void LogError(object o) => Lines.Enqueue("ERROR " + o);
        public void LogWarning(object o) => Lines.Enqueue("WARN " + o);
        public void LogInfo(object o) => Lines.Enqueue("INFO " + o);
        public void LogDebug(object o) => Lines.Enqueue("DEBUG " + o);
    }
}
namespace BepInEx
{
    public class BepInPlugin : Attribute { public BepInPlugin(string id, string name, string version) {} }
    public class BaseUnityPlugin
    {
        public Doubles.Log Logger { get; } = new();
        public Configuration.ConfigFile Config { get; } = new();
    }
}
namespace BepInEx.Configuration
{
    public class ConfigEntry<T>
    {
        private T _value;
        public event EventHandler SettingChanged;
        public T Value
        {
            get => _value;
            set
            {
                if (EqualityComparer<T>.Default.Equals(_value, value)) return;
                _value = value;
                SettingChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }
    public class ConfigFile
    {
        public bool Fail;
        public Dictionary<string, object> Entries = new();
        public ConfigEntry<T> Bind<T>(string section, string key, T value, string description)
        {
            if (Fail) throw new InvalidOperationException("config unavailable");
            key = section + "/" + key;
            if (!Entries.ContainsKey(key)) Entries[key] = new ConfigEntry<T> { Value = value };
            return (ConfigEntry<T>)Entries[key];
        }
        public void Reload() {}
        public void Save() {}
    }
}
namespace Eremite.Services
{
    public class TimeScaleService
    {
        public bool Paused, Locked;
        public bool IsLocked() => Locked;
    }
    public class GameServices
    {
        public object TimeScaleService = new TimeScaleService();
    }
}
namespace Eremite.Controller
{
    public class GameController
    {
        public static GameController Instance;
        public Services.GameServices GameServices = new();
        public void StartGame() {}
        public void OnDestroy() {}
        public bool Destroyed;
        public static bool operator ==(GameController left, GameController right) =>
            ReferenceEquals(left, right) || (left is null && right.Destroyed) || (right is null && left.Destroyed);
        public static bool operator !=(GameController left, GameController right) => !(left == right);
        public override bool Equals(object obj) => ReferenceEquals(this, obj);
        public override int GetHashCode() => base.GetHashCode();
    }
}
namespace AtS.GGintegration
{
    public static class PluginInfo
    {
        public const string PLUGIN_GUID = "ATS.GG-Integration", PLUGIN_NAME = PLUGIN_GUID, PLUGIN_VERSION = "1.0.0";
    }
}
namespace AtS.GGintegration.Game
{
    using AtS.GGintegration.Interaction;

    public class GameBridge
    {
        public static int Awards, Notifications, Created;
        public static Action AfterAward;
        public static bool FailNext;
        public GameBridge() => Created++;
        public static bool FailNews, NoTarget;
        public static bool FailAfterRemoval;
        public static string LastNews, LastTooltip;
        internal static readonly List<GameAction> Thefts = new();
        public static readonly List<int> Destroyed = new();
        internal ActionResult Execute(GameAction action)
        {
            if (NoTarget) return ActionResult.NoTarget;
            if (action is GameAction.StealFood or GameAction.StealAllFood)
            {
                Thefts.Add(action);
                return ActionResult.Transferred(new Eremite.Model.Good("fish", 2));
            }
            if (action == GameAction.DestroyBuilding)
            {
                Destroyed.Add(1);
                if (FailAfterRemoval) return ActionResult.Failed("ruin creation failed");
                return ActionResult.Applied("destroy");
            }
            if (action != GameAction.GiftGold) throw new Exception();
            if (FailNext) { FailNext = false; throw new InvalidOperationException("award failed"); }
            Awards++;
            AfterAward?.Invoke();
            return ActionResult.Transferred(new Eremite.Model.Good("amber", 1));
        }
    }
}
namespace Eremite.Model
{
    public record Good(string Name, int Amount)
    {
        public string ToIconNameString(object settings) => $"{Amount} {Name}";
    }
}
namespace Eremite.Services
{
    using AtS.GGintegration.Game;
    public static class Serviceable
    {
        public static object Settings = new();
        public static NewsDouble NewsService = new();
    }
    public class NewsDouble
    {
        public void PublishNews(string title, string description)
        {
            if (GameBridge.FailNews) throw new InvalidOperationException("news failed");
            GameBridge.LastNews = title;
            GameBridge.LastTooltip = description;
            GameBridge.Notifications++;
        }
    }
}
namespace AtS.GGintegration.GoodGame
{
    internal sealed class ChatSocket : IChatSocket
    {
        public static readonly ConcurrentQueue<ChatSocket> Started = new();
        public static bool FailStart, FailStop, FailSetup;
        private readonly Channel<string> _frames = Channel.CreateUnbounded<string>();
        private int _reads;
        public int PendingReads;
        public readonly ConcurrentQueue<string> Joins = new();
        public static ChatSocket FailedClient;
        public int Disposals;
        public Task ConnectAsync(CancellationToken token)
        {
            if (FailSetup)
            {
                FailedClient = this;
                throw new IOException("transport setup");
            }
            var failure = FailStart;
            Started.Enqueue(this);
            return failure ? Task.FromException(new IOException("transport start")) : Task.CompletedTask;
        }
        public Task SendAsync(string json, CancellationToken token)
        {
            var obj = JObject.Parse(json);
            if ((string)obj["type"] == "join") Joins.Enqueue((string)obj["data"]["channel_id"]);
            return Task.CompletedTask;
        }
        public async Task<string?> ReceiveAsync(CancellationToken token)
        {
            Interlocked.Increment(ref PendingReads);
            Interlocked.Increment(ref _reads);
            try { return await _frames.Reader.ReadAsync(token); }
            catch (ChannelClosedException) { return null; }
            finally { Interlocked.Decrement(ref PendingReads); }
        }
        public void Disconnect() => _frames.Writer.TryComplete();
        public void Dispose()
        {
            Disconnect();
            Interlocked.Increment(ref Disposals);
            if (FailStop) throw new IOException("transport stop");
        }
        public void Receive(string text)
        {
            if (Disposals != 0) return;
            if (!SpinWait.SpinUntil(() => Volatile.Read(ref _reads) > 0, 3000)) throw new TimeoutException("first read");
            var count = Volatile.Read(ref _reads);
            if (_frames.Writer.TryWrite(text) && !SpinWait.SpinUntil(() => Volatile.Read(ref _reads) > count, 3000))
                throw new TimeoutException("frame not consumed");
        }
    }
}
