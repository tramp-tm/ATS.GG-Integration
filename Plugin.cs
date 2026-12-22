using System;
using AtS.GGintegration.ws_client;
using BepInEx;
using Eremite.Controller;
using HarmonyLib;

namespace AtS.GGintegration
{
    [BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
    public class Plugin : BaseUnityPlugin
    {
        internal static Plugin? Instance { get; private set; }
        private Harmony? _harmony;

        public static void LogInfo(object obj) => Instance?.Logger.LogInfo(obj);
        public static void LogWarning(object obj) => Instance?.Logger.LogWarning(obj);
        public static void LogDebug(object obj) => Instance?.Logger.LogDebug(obj);
        internal static void LogError(object obj) => Instance?.Logger.LogError(obj);

        private PluginConfig? _settings;
        private GameController? _settlement;
        private DonatClient? _client;
        private string? _configuredChannel;
        private string? _currentChannel;
        private bool _active;

        private void Awake()
        {
            if (!ReferenceEquals(Instance, null)) return;
            Instance = this;
            try
            {
                _settings = new PluginConfig(Config);
                _harmony = new Harmony(PluginInfo.PLUGIN_GUID);
                _harmony.PatchAll(typeof(Plugin));
                _active = true;
                Logger.LogInfo($"Plugin {PluginInfo.PLUGIN_GUID} is loaded!");
            }
            catch (Exception e)
            {
                Logger.LogError(e);
                OnDestroy();
            }
        }

        private void OnDestroy()
        {
            if (!ReferenceEquals(Instance, this)) return;
            _active = false;
            _settlement = null;
            StopClient();
            _settings = null;
            try
            {
                _harmony?.UnpatchSelf();
                _harmony = null;
                Instance = null;
            }
            catch (Exception ex) { Logger.LogError(ex); }
        }

        [HarmonyPatch(typeof(GameController), nameof(GameController.StartGame))]
        [HarmonyPostfix]
        private static void HookEveryGameStart(GameController __instance)
        {
            var owner = Instance;
            if (owner == null || !owner._active || __instance == null || ReferenceEquals(owner._settlement, __instance)) return;
            owner.StopClient();
            owner._settlement = __instance;
            owner.RefreshClient();
        }

        [HarmonyPatch(typeof(GameController), nameof(GameController.OnDestroy))]
        [HarmonyPrefix]
        private static void HookEveryGameStop(GameController __instance)
        {
            var owner = Instance;
            if (owner == null || !owner._active || !ReferenceEquals(owner._settlement, __instance)) return;
            owner._settlement = null;
            owner.StopClient();
        }

        private void StopClient()
        {
            var previous = _client;
            _client = null;
            _configuredChannel = null;
            _currentChannel = null;
            try { previous?.Stop(); }
            catch (Exception ex) { Logger.LogError(ex); }
        }

        private void RefreshClient()
        {
            if (_settings == null) return;
            var configured = _settlement != null && _settings.Enable.Value ? _settings.ChannelId.Value : null;
            if (configured == _configuredChannel) return;
            var channel = configured?.Trim();
            if (string.IsNullOrEmpty(channel)) channel = null;
            if (channel == _currentChannel)
            {
                _configuredChannel = configured;
                return;
            }
            StopClient();
            _configuredChannel = configured;
            if (channel == null) return;
            // Retry a failed initialization on a settings or settlement change, not every frame.
            _currentChannel = channel;
            try
            {
                var next = new DonatClient(channel, new DonatController(_settings));
                next.Start();
                _client = next;
            }
            catch (Exception ex) { Logger.LogError(ex); }
        }

        private void Update()
        {
            if (!_active) return;
            RefreshClient();
            _client?.Drain();
        }
    }
}
