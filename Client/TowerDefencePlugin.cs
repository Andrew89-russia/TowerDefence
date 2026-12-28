using BepInEx;
using BepInEx.Unity.IL2CPP;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("TowerDefence.Fika")]
namespace TowerDefence;

[BepInDependency("com.fika.core", BepInDependency.DependencyFlags.SoftDependency)]
[BepInPlugin("andrew.towerdefence", "Tower Defence", TowerDefencePlugin.BuildVersion)]
public sealed class TowerDefencePlugin : BasePlugin
{
    internal const string BuildVersion="2.0.0";
#if TD_PUBLIC
    internal static bool RevealSecret=>false;
#else
    internal static BepInEx.Configuration.ConfigEntry<bool> ShowSecret=null!;
    internal static bool RevealSecret=>ShowSecret.Value;
#endif
    internal static WavePlan? Plan { get; private set; }
    internal static EconomySettings? Economy { get; private set; }

    internal static BepInEx.Logging.ManualLogSource Logger { get; private set; } = null!;
    public override void Load()
    {
        Logger = Log;
        try
        {
#if !TD_PUBLIC
            ShowSecret=Config.Bind("Testing","ShowSecret",false,"Show the night difficulty before unlock");
#endif
            WavePanel.X=Config.Bind("HUD","PositionX",.5f,"Relative horizontal position");
            WavePanel.Y=Config.Bind("HUD","PositionY",.03f,"Relative vertical position");
            WavePanel.Compact=Config.Bind("HUD","Collapsed",false,"Hide action row");
            Plan = WavePlan.Load();
            Economy = EconomySettings.Load(message => Log.LogWarning(message));
            var harmony=new HarmonyLib.Harmony("andrew.towerdefence");
            harmony.CreateClassProcessor(typeof(MainMenu)).Patch();
            harmony.CreateClassProcessor(typeof(SoloRaid)).Patch();
            SoloRaid.Ready=true;
            try
            {
                harmony.CreateClassProcessor(typeof(RaidBoundary)).Patch();
                RaidBoundary.Installed=true;
            }
            catch(Exception e) { Log.LogError("[TD Boundary] Hooks unavailable: "+e); }
            try
            {
                harmony.CreateClassProcessor(typeof(WaveRaid)).Patch();
                WaveRaid.Installed=true;
                Log.LogInfo("[TD Waves] Hooks ready");
            }
            catch(Exception e) { Log.LogError("[TD Waves] Hooks unavailable: "+e); }
#if !TD_PUBLIC
            try
            {
                harmony.CreateClassProcessor(typeof(RaidTools)).Patch();
                Log.LogInfo("[TD Tools] Ready: NumPad 7");
            }
            catch(Exception e) { Log.LogError("[TD Tools] Hooks unavailable: "+e); }
#endif
            try
            {
                harmony.CreateClassProcessor(typeof(AirDelivery)).Patch();
                AirDelivery.Installed=true;
                Log.LogInfo("[TD Air] Hooks ready");
            }
            catch(Exception e) { Log.LogError("[TD Air] "+e); }
            try
            {
                harmony.CreateClassProcessor(typeof(RaidSquad)).Patch();
                RaidSquad.Installed=true;
                Log.LogInfo("[TD Teams] Hooks ready");
            }
            catch(Exception e) { Log.LogError("[TD Teams] "+e); }
            try
            {
                harmony.CreateClassProcessor(typeof(RaiderBrain)).Patch();
                Log.LogInfo("[TD AI] Selective raider strategies ready");
            }
            catch(Exception e) { Log.LogError("[TD AI] Selective raider strategies unavailable: "+e); }
            try { harmony.CreateClassProcessor(typeof(ShopInput)).Patch(); }
            catch(Exception e) { Log.LogWarning("[TD Shop] Keyboard only: "+e); }
            FikaBridge.Activate(this);
            Log.LogInfo($"[TD] Configuration loaded: {Plan.Difficulties.Length} difficulties. Solo raid hooks ready.");
        }
        catch (Exception ex)
        {
            Log.LogError($"[TD] Initialization failed: {ex}");
        }
    }
}
