using System;
using System.Runtime.CompilerServices;
using AtS.GGintegration.Game;
using AtS.GGintegration.UI;
using AtS.GGintegration.ws_client;
using BepInEx;
using Eremite.Characters;
using Eremite.Characters.Villagers;
using Eremite.Controller;
using Eremite.Services;
using Eremite.View.HUD;
using HarmonyLib;

namespace AtS.GGintegration
{
    [BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
    public partial class Plugin : BaseUnityPlugin
    {
        internal static Plugin? Instance { get; private set; }
        private Harmony? _harmony;

        public static void LogWarning(object obj) => Instance?.Logger.LogWarning(obj);
        internal static void LogInfo(object obj) => Instance?.Logger.LogInfo(obj);
        internal static void LogDebug(object obj) => Instance?.Logger.LogDebug(obj);
        internal static void LogError(object obj) => Instance?.Logger.LogError(obj);

        private PluginConfig? _settings;
        private GameController? _settlement;
        private TemporaryRegistration? _loadingEffects;
        private TemporaryRegistration? _activeEffects;
        private readonly TemporaryFrames _frames = new();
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
            CancelLoadingEffects();
        }

        internal static void TryRelease(string stage, Action release)
        {
            try { release(); }
            catch (Exception ex) { LogError($"Cleanup {stage}: {ex}"); }
        }

        private void CancelLoadingEffects()
        {
            var loading = _loadingEffects;
            _loadingEffects = null;
            if (loading != null) TryRelease("loading effects", loading.Dispose);
        }

        private void EndSettlement()
        {
            var releaseFrames = !_active || !ReferenceEquals(_settlement, null);
            var effects = _activeEffects;
            _settlement = null;
            _activeEffects = null;
            StopClient();
            _log = null;
            if (_panel != null) TryRelease("panel", _panel.Reset);
            if (releaseFrames) TryRelease("frames", _frames.Dispose);
            if (effects != null) TryRelease("active effects", effects.Dispose);
        }

        private void OnDestroy()
        {
            if (!ReferenceEquals(Instance, this)) return;
            Deactivate();
            var settings = _settings;
            _settings = null;
            if (settings != null) TryRelease("settings", settings.Dispose);
            try
            {
                _harmony?.UnpatchSelf();
                _harmony = null;
                Instance = null;
            }
            catch (Exception ex) { Logger.LogError(ex); }
        }

        [HarmonyPatch(typeof(GameServices), nameof(GameServices.CreateServices))]
        [HarmonyPostfix]
        private static void RegisterTemporaryEffects(GameServices __instance)
        {
            var owner = Instance;
            // GameController publishes its services before calling CreateServices.
            if (owner == null || !owner._active || !ReferenceEquals(GameController.Instance?.GameServices, __instance)) return;
            var service = __instance.GameModelService;
            if (service == null || owner._loadingEffects?.Matches(service) == true ||
                owner._activeEffects?.Matches(service) == true) return;
            owner.CancelLoadingEffects();
            owner._loadingEffects = new TemporaryRegistration(service);
            owner._loadingEffects.Register();
        }

        [HarmonyPatch(typeof(GameController), nameof(GameController.StartGame))]
        [HarmonyPostfix]
        private static void HookEveryGameStart(GameController __instance)
        {
            var owner = Instance;
            if (owner == null || !owner._active || __instance == null ||
                !ReferenceEquals(GameController.Instance, __instance) || ReferenceEquals(owner._settlement, __instance)) return;
            owner.EndSettlement();
            owner._settlement = __instance;
            var services = __instance.GameServices;
            if (services != null && owner._loadingEffects?.Matches(services.GameModelService) == true)
            {
                owner._activeEffects = owner._loadingEffects;
                owner._loadingEffects = null;
                owner._activeEffects.Bind(services.StateService);
            }
            owner.RefreshClient();
        }

        [HarmonyPatch(typeof(GameController), nameof(GameController.OnDestroy))]
        [HarmonyPrefix]
        private static void HookEveryGameStop(GameController __instance)
        {
            var owner = Instance;
            if (owner == null || !owner._active) return;
            if (__instance.GameServices is { } services && owner._loadingEffects?.Matches(services.GameModelService) == true)
                owner.CancelLoadingEffects();
            if (ReferenceEquals(owner._settlement, __instance)) owner.EndSettlement();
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
                var next = new DonatClient(channel, _settings, CanExecute, _log, new GameBridge(SettlementCommands()));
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

        internal TemporaryCommands SettlementCommands()
        {
            var owner = _activeEffects;
            TemporaryRegistration? Current() => _active && IsCurrentSettlement() && ReferenceEquals(_activeEffects, owner)
                ? owner : null;
            return new TemporaryCommands(
                () => Current()?.StartGiants() ?? ActionResult.Unavailable,
                category => Current()?.StartRandom(category) ?? ActionResult.Unavailable,
                () => Current()?.StartStrike() ?? ActionResult.Unavailable);
        }

        // Apply only to the actual worker, not a workshop preview, a cart or a different settlement.
        private static GiantsImpact? ActiveGiants(EffectsService effects, Actor actor)
        {
            var plugin = Instance;
            if (plugin?._activeEffects?.Giants is not { } giants || actor is not Villager v || v == null || v.state is not { isAlive: true })
                return null;
            var services = GameController.Instance?.GameServices;
            return services != null && ReferenceEquals(services.EffectsService, effects) &&
                plugin.IsCurrentSettlement() && services.VillagersService?.Villagers?.TryGetValue(v.state.id, out var current) == true &&
                ReferenceEquals(current, v) ? giants : null;
        }

        [HarmonyPatch(typeof(EffectSlot), "SetUpFrame")]
        [HarmonyPostfix]
        private static void SetTemporaryFrame(Eremite.Model.EffectModel ___model, UnityEngine.UI.Image ___frame, bool ___disableFrameColoring)
        {
            if (Instance is { _active: true } owner && ___frame != null)
                owner._frames.Bind(___frame, ___model as TemporaryEffectModel, ___disableFrameColoring);
        }

        // PrepareState normally replaces the hooks array. Preserve time bought before toAdd drains.
        [HarmonyPatch(typeof(Eremite.Controller.Effects.HookedEffectsController), "PrepareState")]
        [HarmonyPrefix]
        private static bool PreserveTemporaryExtension(Eremite.Model.Effects.HookedEffectState __0,
            Eremite.Model.Effects.HookedEffectModel __1) =>
            __1 is not TemporaryEffectModel model || !model.HasQueuedExtension(__0);

        [HarmonyPatch(typeof(EffectsService), nameof(EffectsService.GetActorSpeed))]
        [HarmonyPostfix]
        private static void GiantsSpeed(EffectsService __instance, Actor __0, ref float __result)
        {
            if (ActiveGiants(__instance, __0) is { } giants) __result = giants.Speed(__result);
        }

        [HarmonyPatch(typeof(EffectsService), nameof(EffectsService.GetActorCapacity))]
        [HarmonyPostfix]
        private static void GiantsCapacity(EffectsService __instance, Actor __0, ref int __result)
        {
            if (__result > 0 && ActiveGiants(__instance, __0) is { } giants) __result = giants.Capacity(__result);
        }

        [HarmonyPatch(typeof(EffectsService), nameof(EffectsService.GetProductionRate))]
        [HarmonyPostfix]
        private static void GiantsProduction(EffectsService __instance, Actor __1, ref float __result)
        {
            if (ActiveGiants(__instance, __1) is { } giants) __result = giants.Production(__result);
        }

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
#if TEMPORARY_EFFECTS_TEST
            _panel.RequestProbe = IsCurrentSettlement() && _activeEffects != null &&
                _settlement!.GameServices?.TimeScaleService is TimeScaleService clock && !clock.IsLocked()
                ? _activeEffects.RequestProbe : null;
            _panel.RequestNative = _panel.RequestProbe == null ? null : _activeEffects!.RequestNative;
            _panel.NativeLabel = _panel.RequestProbe == null ? null : _activeEffects!.NativeLabel;
#endif
            _panel.Draw(_client, _log, state);
        }

        private void Update()
        {
            if (!_active) return;
            if (!ReferenceEquals(_settlement, null) && _settlement == null) EndSettlement();
            try { if (IsCurrentSettlement()) _activeEffects?.Update(); }
            catch (Exception ex) { Logger.LogError(ex); }
            if (!_active) return;
            RefreshClient();
            _client?.Drain();
        }
    }
}
