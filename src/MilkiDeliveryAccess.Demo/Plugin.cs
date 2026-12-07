using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using MilkiDeliveryAccess.Core;

namespace MilkiDeliveryAccess.Demo
{
    [BepInPlugin(ModInfo.DemoPluginGuid, ModInfo.DemoPluginName, ModInfo.Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static ManualLogSource? Log { get; private set; }
        private Harmony? _harmony;

        private void Awake()
        {
            Log = Logger;
            _harmony = new Harmony(ModInfo.DemoPluginGuid);
            Log.LogInfo($"{ModInfo.DemoPluginName} v{ModInfo.Version} initialized.");
        }

        private void OnDestroy()
        {
            _harmony?.UnpatchSelf();
        }
    }
}
