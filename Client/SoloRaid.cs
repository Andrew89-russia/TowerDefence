using EFT;
using EFT.Bots;
using HarmonyLib;
using JsonType;
using UnityEngine;

namespace TowerDefence;

[HarmonyPatch]
internal static class SoloRaid
{
    internal static bool Ready;
    internal static bool CoopEnabled {get;set;}
    internal static ZoneData? Pending=>pending;
    internal static WavePlan.Mode? Selected=>selected;
    internal static void ConsumeCoop() { pending=null; selected=null; matching=false; world=IntPtr.Zero; }
    static readonly List<Action> undo=new();
    static ZoneData? pending;
    static WavePlan.Mode? selected;
    static GameDateTime? localClock;
    static bool matching;
    static IntPtr world;
    static string? profile;
    static void Log(string text)=>TowerDefencePlugin.Logger.LogInfo("[TD Raid] "+text);

    internal static void Reset()
    {
        WaveRaid.Clear();
        selected=null;
        RaidBoundary.Clear();
        if(pending!=null) Log("Clearing "+pending.ZoneId);
        pending=null;
        localClock=null;
        matching=false;
        world=IntPtr.Zero;
        profile=null;
        for(int i=undo.Count-1;i>=0;i--)
        {
            try { undo[i](); }
            catch(Exception e) { TowerDefencePlugin.Logger.LogWarning(e); }
        }
        undo.Clear();
    }

    static void Configure(RaidSettings settings,LocationSettings.Location map)
    {
        var oldSide=settings.Side;
        var oldMap=settings.SelectedLocation;
        var oldTime=settings.SelectedDateTime;
        var oldMode=settings.RaidMode;
        var oldPve=settings.IsPveOffline;
        var oldKey=settings.KeyId;
        undo.Add(()=>{
            settings.Side=oldSide;
            settings.SelectedLocation=oldMap;
            settings.SelectedDateTime=oldTime;
            settings.RaidMode=oldMode;
            settings.IsPveOffline=oldPve;
            settings.KeyId=oldKey;
        });
        settings.Side=ESideType.Pmc;
        settings.SelectedLocation=map;
        settings.SelectedDateTime=EDateTime.CURR;
        settings.RaidMode=ERaidMode.Local;
        settings.IsPveOffline=false;
        settings.KeyId=null;
    }

    internal static string? OpenInsurance(DefenceZone zone,WavePlan.Mode mode)
    {
        if(!Ready || pending!=null) return L.T("Подготовка недоступна");
        try
        {
            var data=ZoneData.Load(zone);
            if(!TarkovApplication.Exist(out var app) || app.MatchmakerOperation==null ||
               !app.TryGetLocationById(data.MapId,out var map) || map==null)
                return L.T("Таможня или меню подготовки недоступны");
            if(!CoopEnabled && app.IsInMatchmakerGroup) return L.T("Сначала выйдите из группы");
            var op=app.MatchmakerOperation;
            var main=op._raidSettings;
            var offline=op._offlineRaidSettings;
            if(main==null) return L.T("Настройки рейда ещё не загружены");
            Configure(main,map);
            if(offline!=null && main.Pointer!=offline.Pointer) Configure(offline,map);
            pending=data;
            selected=mode;
            Log($"Opening insurance: {data.ZoneId}, {mode.Id}");
            op.ShowMatchmakerInsuranceScreen();
            return null;
        }
        catch(Exception e)
        {
            Reset();
            TowerDefencePlugin.Logger.LogError(e);
            return L.T("Не удалось открыть страховку. См. LogOutput.log");
        }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(MatchmakerOperation),nameof(MatchmakerOperation.ShowMatchmakerSideSelection))]
    static void CancelSide() => Reset();

    [HarmonyPrefix, HarmonyPatch(typeof(MatchmakerOperation),nameof(MatchmakerOperation.ShowMatchmakerLocationSelection))]
    static void CancelSelection() => Reset();

    [HarmonyPrefix, HarmonyPatch(typeof(MatchmakerOperation),nameof(MatchmakerOperation.ShowMatchmakerOfflineRaidScreen))]
    static void CancelOffline() => Reset();

    [HarmonyPrefix, HarmonyPatch(typeof(TarkovApplication),nameof(TarkovApplication.LocalGameMatching))]
    static void Match(TarkovApplication __instance,bool __1)
    {
        if(pending==null) return;
        try
        {
            var s=__instance.CurrentRaidSettings;
            if(matching || __1 || s==null || s.SelectedLocation?.Id!=pending.MapId ||
                s.Side!=ESideType.Pmc || s.RaidMode!=ERaidMode.Local || (!CoopEnabled && __instance.IsInMatchmakerGroup))
            {
                Log("Not the requested local PMC raid");
                Reset();
                return;
            }
            try
            {
                var clock=__instance._localGameDateTime;
                string date="", time=selected?.Id=="impossible"?"02:00:00":"12:00:00";
                float factor=1;
                var raidClock=GameDateTime.Create(Il2CppSystem.DateTime.UtcNow,ref date,ref time,ref factor,true);
                if(raidClock!=null)
                {
                    undo.Add(()=>__instance._localGameDateTime=clock);
                    localClock=raidClock;
                    __instance._localGameDateTime=raidClock;
                    Log($"Clock {time}, factor={factor}");
                }
            }
            catch(Exception e) { TowerDefencePlugin.Logger.LogWarning("[TD Clock] "+e); }
            var bots=s.BotSettings;
            var waves=s.WavesSettings;
            undo.Add(()=>{s.BotSettings=bots; s.WavesSettings=waves;});
            s.BotSettings=new BotControllerSettings(false,EBotAmount.NoBots,EBossType.AsOnline,null);
            s.WavesSettings=new WavesSettings(EBotAmount.NoBots,EBotDifficulty.AsOnline,false,false);
            matching=true;
            Log("Local matching, NoBots requested");
        }
        catch(Exception e) { Reset(); TowerDefencePlugin.Logger.LogError(e); }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(LocalGame),nameof(LocalGame.Create))]
    static void Game(Profile __1,GameWorld __2,ref GameDateTime __3,ref LocationSettings.Location __6,ref WavesSettings __8,ref Il2CppSystem.TimeSpan __14,ref LocalRaidSettings __17)
    {
        if(!matching || pending==null) return;
        try
        {
            if(__6?.Id!=pending.MapId || __2==null || string.IsNullOrEmpty(__1?.Id))
            { Reset(); return; }
            if(localClock!=null) __3=localClock;
            __14=Il2CppSystem.TimeSpan.FromMinutes(WavePlan.RaidMinutes);
            var map=__6.MemberwiseClone().Cast<LocationSettings.Location>();
            map.session_duration_minutes=map.EscapeTimeLimit=WavePlan.RaidMinutes;
            __6=map;
            Log($"TD session {__14.TotalMinutes} minutes");
            world=__2.Pointer;
            profile=__1.Id;
            __8=new WavesSettings(EBotAmount.NoBots,EBotDifficulty.AsOnline,false,false);
            try
            {
                var location=__17?.selectedLocation;
                if(location?.Id==pending.MapId)
                {
                    var copy=location.MemberwiseClone().Cast<LocationSettings.Location>();
                    copy.session_duration_minutes=copy.EscapeTimeLimit=WavePlan.RaidMinutes;
                    if(location.Loot!=null) copy.Loot=new LootData();
                    var raid=__17!.MemberwiseClone().Cast<LocalRaidSettings>();
                    raid.selectedLocation=copy;
                    __17=raid;
                    Log("Empty local loot copy");
                }
            }
            catch(Exception e) { TowerDefencePlugin.Logger.LogWarning("Loot: "+e.Message); }
            Log("Local game created for "+pending.ZoneId);
        }
        catch(Exception e) { Reset(); TowerDefencePlugin.Logger.LogError(e); }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(LocalPlayer),nameof(LocalPlayer.Create))]
    static void Spawn(GameWorld __0,ref Vector3 __2,ref Quaternion __3,Profile __7,bool __8,bool __19,bool __20)
    {
        if(pending==null || world==IntPtr.Zero || __8 || __20) return;
        try
        {
            if(__0==null || __0.Pointer!=world || __7==null || __7.Id!=profile || !__19)
            {
                Log($"Spawn skipped: same world={__0?.Pointer==world}, same profile={__7?.Id==profile}, own player={__19}");
                return;
            }
            var p=pending.PlayerSpawn;
            var rot=Quaternion.Euler(0,p.Yaw,0);
            __2=new Vector3(p.X,p.Y,p.Z);
            __3=rot;
            RaidBoundary.Arm(__0,__7.Id,pending);
            if(selected!=null) WaveRaid.Arm(__0,__7.Id,pending,selected);
            Log($"Spawn {pending.ZoneId} ({p.X}, {p.Y}, {p.Z}), yaw={p.Yaw}");
            world=IntPtr.Zero;
            pending=null;
        }
        catch(Exception e) { Reset(); TowerDefencePlugin.Logger.LogError(e); }
    }
}
