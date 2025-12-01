using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AtS.GGintegration.ws_client;
using BepInEx;
using Eremite;
using Eremite.Controller;
using HarmonyLib;

namespace AtS.GGintegration
{
    [BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
    public class Plugin : BaseUnityPlugin
    {
        public static Plugin Instance { get; private set; }
        private Harmony harmony;

        public static void LogInfo(object obj) => Instance.Logger.LogInfo(obj);
        public static void LogWarning(object obj) => Instance.Logger.LogWarning(obj);
        public static void LogDebug(object obj) => Instance.Logger.LogDebug(obj);

        public static DonatClient DonatClient;

        private void Awake()
        {
            Logger.LogInfo(" --------------------------------------------------------------");
            Logger.LogInfo($"Plugin {PluginInfo.PLUGIN_GUID} is loading...");

            Instance = this;
            harmony = Harmony.CreateAndPatchAll(typeof(Plugin));

            try
            {
                DonatClient = new DonatClient();
            }
            catch (Exception e)
            {
                Logger.LogInfo(e);
                throw;
            }

            PluginConfig.Reload();

            Logger.LogInfo($"Plugin {PluginInfo.PLUGIN_GUID} is loaded!");
        }

        [HarmonyPatch(typeof(GameController), nameof(GameController.StartGame))]
        [HarmonyPostfix]
        private static async void HookEveryGameStart()
        {
            LogInfo("HookEveryGameStart");
            try
            {
            LogInfo("DonatClient.Start");

                DonatClient.Start();
            LogInfo("DonatClient.JoinAsync");

            var channelId = PluginConfig._channelId.Value;
                await DonatClient.JoinAsync(channelId);
                await DonatClient.JoinAsync("115023");
            }
            catch (OperationCanceledException)
            {
                LogInfo("DonatClient task cancelled");
            }
            catch (Exception ex)
            {
                LogInfo($"Error in DonatClient task: {ex}");
            }
        }

        [HarmonyPatch(typeof(GameController), nameof(GameController.OnDestroy))]
        [HarmonyPrefix]
        private static bool HookEveryGameStop()
        {
            LogInfo("DonatClient.Stop()");
            DonatClient.Stop();

            LogInfo("HookEveryGameStop done");
            return true;
        }


        private static readonly ConcurrentQueue<Action> MainThreadActions = new();

        public static void RunOnMainThread(Action action)
        {
            MainThreadActions.Enqueue(action);
        }

        private void Update()
        {
            while (MainThreadActions.TryDequeue(out var action))
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    Logger.LogError(e);
                }
            }
        }
    }
}