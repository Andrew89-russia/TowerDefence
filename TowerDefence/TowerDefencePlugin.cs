
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace TowerDefence;

[BepInPlugin("andrew.towerdefence", "023037-TowerDefence", "1.2.0")]
public class TowerDefencePlugin : BaseUnityPlugin
{
    private static ManualLogSource? ModLogger;
    private float nextMenuCheck;

    private void Awake()
    {
        ModLogger = Logger;

        Logger.LogInfo("[TD] Loading 1.2.0");

        try
        {
            var harmony = new Harmony("andrew.towerdefence");
            harmony.PatchAll();

            CoopLink.CoreReady = true;
            Logger.LogInfo("[TD] CORE_READY");
        }
        catch (System.Exception ex)
        {
            Logger.LogError("HARMONY ERROR: " + ex);
        }
    }

    private void Update()
    {
        if (!CoopLink.CoreReady)
            return;

        if (UnityEngine.Time.unscaledTime < nextMenuCheck)
            return;

        nextMenuCheck = UnityEngine.Time.unscaledTime + 0.5f;

        MenuScreenPatch.CheckButton();
    }

    [System.Diagnostics.Conditional("DEBUG")]
    internal static void Trace(string message) => ModLogger?.LogDebug(message);

    public static void LogInfoStatic(string message)
    {
        ModLogger?.LogInfo(message);
    }
}
