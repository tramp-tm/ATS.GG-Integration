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
        public bool Subscribed => SettingChanged != null;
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
        public Dictionary<string, string> Descriptions = new();
        public ConfigEntry<T> Bind<T>(string section, string key, T value, string description)
        {
            if (Fail) throw new InvalidOperationException("config unavailable");
            key = section + "/" + key;
            if (!Entries.ContainsKey(key))
            {
                Entries[key] = new ConfigEntry<T> { Value = value };
                Descriptions[key] = description;
            }
            return (ConfigEntry<T>)Entries[key];
        }
        public void Reload() {}
        public void Save() {}
    }
}
namespace Eremite.View.HUD
{
    public class RewardPickPopup
    {
        public bool State;
        public Control skipButton = new(), rerollButton = new(), extendSlot = new(), closeButton = new();
        public void Rebuild() { }
    }
    public class Control
    {
        public Control gameObject => this;
        public bool activeSelf = true;
        public void SetActive(bool active) => activeSelf = active;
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
        public TradeCheck TradeService = new();
        public RaceCheck RacesService = new();
        public object RainpunkService = new(), HostilityService = new(), ResolveService = new(), WorkplacesService = new();
        public StorageService StorageService = new();
        public GameTimeService GameTimeService = new();
        public Conditions ConditionsService = new();
        public PerksService PerksService = new();
        public GameModelService GameModelService = new();
        public VillagersService VillagersService = new();
        public EffectsService EffectsService = new();
        public IStateService StateService = new State();
        public void CreateServices() { }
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
        private readonly TemporaryCommands _effects;
        internal GameBridge(TemporaryCommands effects)
        {
            _effects = effects;
            Created++;
        }
        public static bool FailNews, NoTarget;
        public static bool FailAfterRemoval;
        public static string LastNews, LastTooltip;
        public static UnityEngine.Sprite LastIcon;
        internal static readonly List<GameAction> Thefts = new();
        public static readonly List<int> Destroyed = new();
        internal ActionResult Execute(GameAction action) => DonationCatalog.Get(action).Execute(_effects);
    }

    internal static class StorageActions
    {
        public static ActionResult GiftRandom(GameAction action, int amount) => throw new NotSupportedException();

        public static ActionResult StealRandom(GameAction action, int percent)
        {
            GameBridge.Thefts.Add(action);
            return ActionResult.Transferred(new Eremite.Model.Good("grain", 1));
        }

        public static ActionResult StealAllFood()
        {
            GameBridge.Thefts.Add(GameAction.StealAllFood);
            return ActionResult.Transferred(new Eremite.Model.Good("fish", 2));
        }

        public static ActionResult GiftGold(int amount)
        {
            if (GameBridge.NoTarget) return ActionResult.NoTarget;
            if (GameBridge.FailNext) { GameBridge.FailNext = false; throw new InvalidOperationException("award failed"); }
            GameBridge.Awards += amount;
            GameBridge.AfterAward?.Invoke();
            return ActionResult.Transferred(new Eremite.Model.Good("amber", amount));
        }
    }

    internal static class BuildingActions
    {
        public static ActionResult DestroyRoads() => throw new NotSupportedException();
        public static ActionResult RuinBuilding()
        {
            GameBridge.Destroyed.Add(1);
            if (GameBridge.FailAfterRemoval) return ActionResult.Partial("ruin creation failed", "Хижина");
            return ActionResult.Applied("destroy");
        }
    }

    internal static class OreActions
    {
        public static ActionResult Dig() => ActionResult.Applied("Залежи (1): Уголь");
    }

    internal static class QueenActions
    {
        public static readonly List<int> Changes = new();
        public static ActionResult Change(int points)
        {
            Changes.Add(points);
            return ActionResult.Applied("Нетерпение Королевы");
        }
    }

    internal static class SpawnActions
    {
        public static ActionResult SmallCache() => ActionResult.Applied("Малый позабытый тайник");
        public static ActionResult WanderingTrader() => ActionResult.Applied("Шаман");
        public static int Flowers;
        public static ActionResult BloodFlower()
        {
            Flowers++;
            return ActionResult.Applied("Багряный цветок (дубль)");
        }
    }

    internal static class CornerstoneActions
    {
        public static bool IsDonation(bool state) => state;
        public static ActionResult Offer() => ActionResult.Applied("Сети");
    }
    internal static class BlueprintActions
    {
        public static ActionResult Contraband() => ActionResult.Applied("Выберите один из доступных чертежей.");
    }

    internal static class TradeActions
    {
        public static ActionResult CallTrader() => GameBridge.NoTarget ? ActionResult.NoTarget : ActionResult.Applied();
    }

    internal static class VillagerActions
    {
        public static ActionResult Riot() => ActionResult.Applied("Освобождено рабочих мест: 2");
        public static ActionResult Spawn() => throw new NotSupportedException();
        public static ActionResult Exile() => throw new NotSupportedException();
    }
}
namespace UnityEngine
{
    public class Sprite : Object
    {
        public Texture2D texture;
        public static Sprite Create(Texture2D tex, Rect rect, Vector2 pivot, float ppu) =>
            rect.width == 128 && rect.height == 128 && pivot == new Vector2(.5f, .5f) && ppu == 50
                ? new Sprite { texture = tex } : null;
    }
}
namespace Eremite
{
    public interface IBroadcaster { }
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
        public static DlcCheck DLCsService = new();
        public static Eremite.Model.Settings Settings = new();
        public static NewsDouble NewsService = new();
    }
    public class NewsDouble
    {
        public void PublishNews(string title, string description, UnityEngine.Sprite icon = null, IBroadcaster broadcaster = null)
        {
            if (GameBridge.FailNews) throw new InvalidOperationException("news failed");
            GameBridge.LastNews = title;
            GameBridge.LastIcon = icon;
            GameBridge.LastTooltip = description;
            GameBridge.Notifications++;
        }
    }
}
#if !MOCK_PAYMENTS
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
#endif
