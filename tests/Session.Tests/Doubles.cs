global using Harmony = Doubles.PatchOwner;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Reactive.Subjects;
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
    public class ConfigEntry<T> { public T Value { get; set; } }
    public class ConfigFile
    {
        public bool Fail;
        public Dictionary<string, object> Entries = new();
        public ConfigEntry<T> Bind<T>(string section, string key, T value, string description)
        {
            if (Fail) throw new InvalidOperationException("config unavailable");
            if (!Entries.ContainsKey(key)) Entries[key] = new ConfigEntry<T> { Value = value };
            return (ConfigEntry<T>)Entries[key];
        }
        public void Reload() {}
        public void Save() {}
    }
}
namespace Eremite.Controller
{
    public class GameController
    {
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
namespace AtS.GGintegration.ws_client
{
    public class GameBridge
    {
        public static int Awards, Notifications, Created;
        public static bool FailNext;
        public GameBridge() => Created++;
        public string GiftGold(int amount)
        {
            if (FailNext) { FailNext = false; throw new InvalidOperationException("award failed"); }
            Awards += amount;
            return "gold";
        }
        public void Notify(string message, string description) => Notifications++;
        public string GiftGoods(int n, int rare = 1) => throw new Exception();
        public string StealFood(bool all) => throw new Exception();
        public string GiftFood(int n) => throw new Exception();
        public string DestroyRoads() => throw new Exception();
        public string DestroyBuilding(int n) => throw new Exception();
        public string TraderArrival() => throw new Exception();
        public string SpawnVillager() => throw new Exception();
        public string LeaveVillager() => throw new Exception();
    }
}
namespace Websocket.Client
{
    public record ResponseMessage(string Text);
    public class WebsocketClient : IDisposable
    {
        public static readonly ConcurrentQueue<WebsocketClient> Started = new();
        public static bool FailStart, FailStop;
        public readonly Subject<ResponseMessage> MessageReceived = new();
        public readonly Subject<int> DisconnectionHappened = new();
        public readonly ConcurrentQueue<string> Joins = new();
        public int ErrorReconnectTimeoutMs { get; set; }
        public static bool FailSetup;
        public static WebsocketClient FailedClient;
        public bool IsReconnectionEnabled
        {
            set
            {
                if (!FailSetup) return;
                FailedClient = this;
                throw new InvalidOperationException("transport setup");
            }
        }
        public bool IsRunning { get; private set; }
        public int Disposals;
        public WebsocketClient(Uri uri) {}
        public Task Start()
        {
            IsRunning = !FailStart;
            Started.Enqueue(this);
            return FailStart ? Task.FromException(new Exception("transport start")) : Task.CompletedTask;
        }
        public Task Send(string json)
        {
            var obj = JObject.Parse(json);
            if ((string)obj["type"] == "join") Joins.Enqueue((string)obj["data"]["channel_id"]);
            return Task.CompletedTask;
        }
        public Task<bool> Stop(WebSocketCloseStatus status, string reason)
        {
            IsRunning = false;
            return FailStop ? Task.FromException<bool>(new Exception("transport stop")) : Task.FromResult(true);
        }
        public void Dispose() => System.Threading.Interlocked.Increment(ref Disposals);
        public void Receive(string text) => MessageReceived.OnNext(new ResponseMessage(text));
    }
}
