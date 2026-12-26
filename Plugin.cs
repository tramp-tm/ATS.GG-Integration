using System;
using System.Runtime.CompilerServices;
using AtS.GGintegration.Game;
using AtS.GGintegration.UI;
using AtS.GGintegration.ws_client;
using BepInEx;
using Eremite.Controller;
using Eremite.Services;
using Eremite.View.HUD;
using HarmonyLib;

namespace AtS.GGintegration
{
    [BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
    public class Plugin : BaseUnityPlugin
    {
        internal static Plugin? Instance { get; private set; }
        private Harmony? _harmony;

        public static void LogWarning(object obj) => Instance?.Logger.LogWarning(obj);
        internal static void LogError(object obj) => Instance?.Logger.LogError(obj);

        private PluginConfig? _settings;
        private GameController? _settlement;
        private DonatClient? _client;
        private StatusPanel? _panel;
        private SessionLog? _log;
        private string? _currentChannel;
        private bool _active;

        private void Awake()
        {
            if (!ReferenceEquals(Instance, null)) return;
            Instance = this;
            try
            {
                _settings = new PluginConfig(Config, LogWarning);
                _panel = new StatusPanel(_settings);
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

        private void OnApplicationQuit() => Deactivate();

        private void Deactivate()
        {
            _active = false;
            EndSettlement();
        }

        private void EndSettlement()
        {
            _settlement = null;
            StopClient();
            _log = null;
            _panel?.Reset();
        }

        private void OnDestroy()
        {
            if (!ReferenceEquals(Instance, this)) return;
            Deactivate();
            _settings?.Dispose();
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
            owner.EndSettlement();
            owner._settlement = __instance;
            owner.RefreshClient();
        }

        [HarmonyPatch(typeof(GameController), nameof(GameController.OnDestroy))]
        [HarmonyPrefix]
        private static void HookEveryGameStop(GameController __instance)
        {
            var owner = Instance;
            if (owner == null || !owner._active || !ReferenceEquals(owner._settlement, __instance)) return;
            owner.EndSettlement();
        }

        // CheckForNext reuses the same popup. Undo only our changes before native setup runs again.
        private static readonly ConditionalWeakTable<RewardPickPopup, Action> RestoreControls = new();

        [HarmonyPatch(typeof(RewardPickPopup), nameof(RewardPickPopup.Rebuild))]
        [HarmonyPrefix]
        private static void RestoreCornerstoneControls(RewardPickPopup __instance)
        {
            if (!RestoreControls.TryGetValue(__instance, out var restore)) return;
            RestoreControls.Remove(__instance);
            restore();
        }

        [HarmonyPatch(typeof(RewardPickPopup), nameof(RewardPickPopup.Rebuild))]
        [HarmonyPostfix]
        private static void LimitCornerstoneControls(RewardPickPopup __instance)
        {
            if (!CornerstoneActions.IsDonation(__instance.State)) return;
            var skip = __instance.skipButton.gameObject;
            var reroll = __instance.rerollButton.gameObject;
            var extend = __instance.extendSlot.gameObject;
            bool showSkip = skip.activeSelf, showReroll = reroll.activeSelf, showExtend = extend.activeSelf;
            RestoreControls.Add(__instance, () =>
            {
                skip.SetActive(showSkip);
                reroll.SetActive(showReroll);
                extend.SetActive(showExtend);
            });
            skip.SetActive(false);
            reroll.SetActive(false);
            extend.SetActive(false);
        }

        private void StopClient()
        {
            var previous = _client;
            _client = null;
            _currentChannel = null;
            try { previous?.Stop(); }
            catch (Exception ex) { Logger.LogError(ex); }
        }

        private void RefreshClient()
        {
            if (_settings == null) return;
            var channel = IsCurrentSettlement() ? _settings.Channel : null;
            if (channel == _currentChannel) return;
            StopClient();
            if (channel == null) return;
            // Retry a failed initialization on a settings or settlement change, not every frame.
            _currentChannel = channel;
            _log = new SessionLog(channel);
            try
            {
                var next = new DonatClient(channel, _settings, CanExecute, _log);
                next.Start();
                _client = next;
            }
            catch (Exception ex)
            {
                _log.Close();
                Logger.LogError(ex);
            }
        }

        private bool IsCurrentSettlement() =>
            _settlement != null && ReferenceEquals(GameController.Instance, _settlement);

        private bool CanExecute()
        {
            if (!_active || !IsCurrentSettlement() || _currentChannel == null ||
                _settings?.Channel != _currentChannel) return false;

            // Zero speed is a playable state. Only a time lock or missing service defers execution.
            return _settlement!.GameServices?.TimeScaleService is TimeScaleService time && !time.IsLocked();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) _panel?.ReleaseKey();
        }

        private void OnGUI()
        {
            if (!_active || _panel == null || !_panel.HandleKey()) return;
            var state = !IsCurrentSettlement() ? "Нет поселения" :
                _settlement!.GameServices?.TimeScaleService is not TimeScaleService time ? "Сервис времени недоступен" :
                time.IsLocked() ? "Исполнение заблокировано" : "Исполнение разрешено";
            _panel.Draw(_client, _log, state);
        }

        private void Update()
        {
            if (!_active) return;
            if (!ReferenceEquals(_settlement, null) && _settlement == null) EndSettlement();
            RefreshClient();
            _client?.Drain();
        }
    }
}
