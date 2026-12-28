using BepInEx;
using BepInEx.Unity.IL2CPP;
using EFT;
using EFT.Bots;
using Fika.Core.Main.Players;
using Fika.Core.Main.GameMode;
using Fika.Core.Main.Utils;
using Fika.Core.Modding;
using Fika.Core.Modding.Events;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.LiteNetLib.Utils;
using HarmonyLib;
using JsonType;
using UnityEngine;
using System.Collections.Concurrent;

namespace TowerDefence.Coop;

public sealed class FrameDriver(IntPtr ptr) : MonoBehaviour(ptr)
{
    public void LateUpdate()=>FikaPluginTD.Tick();
}

[BepInPlugin("andrew.towerdefence.fika","Tower Defence Fika","2.0.0")]
[BepInDependency("andrew.towerdefence","2.0.0")]
[BepInDependency("com.fika.core","3.0.0")]
[HarmonyPatch]
public sealed class FikaPluginTD : BasePlugin
{
    sealed class Raid(GameWorld world,string id,ZoneData zone,WavePlan.Mode mode,bool host,IFikaNetworkManager net)
    {
        internal readonly GameWorld World=world;
        internal readonly string Id=id;
        internal readonly ZoneData Zone=zone;
        internal readonly WavePlan.Mode Mode=mode;
        internal readonly bool Host=host;
        internal readonly IFikaNetworkManager Net=net;
        internal readonly WavePanel Guest=new();
        internal CoopGame? Game;
        internal bool Started,Won,Leaving,Fault;
        internal float Next;
        internal WaveState? Last;
    }
    static Raid? current;
    static readonly ConcurrentQueue<(IFikaNetworkManager net,WaveState state)> inbox=new();
    static void Info(string text)=>TowerDefencePlugin.Logger.LogInfo("[TD Fika] "+text);
    public override void Load()
    {
        var h=new Harmony("andrew.towerdefence.fika");
        try
        {
            h.CreateClassProcessor(typeof(FikaPluginTD)).Patch();
            AddComponent<FrameDriver>();
            FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerCreatedEvent>(Created);
            SoloRaid.CoopEnabled=true;
            Info("2.0.0 ready for Fika 3");
        }
        catch(Exception ex) { h.UnpatchSelf(); Log.LogError(ex); }
    }

    static void Created(FikaNetworkManagerCreatedEvent e)
    {
        var net=e.Manager;
        if(net is FikaClient)
            net.RegisterPacket<WaveState>(s=>{ if(current is {Host:false} r && ReferenceEquals(r.Net,net) && inbox.Count<16) inbox.Enqueue((net,s)); });
    }

    [HarmonyPatch(typeof(CoopGame),"Create"), HarmonyPrefix]
    static void Before(Profile __1,GameWorld __2,ref GameDateTime __3,ref LocationSettings.Location __6,
        ref WavesSettings __8,ref TimeSpan __14,ref LocalRaidSettings __17)
    {
        if(SoloRaid.Pending is not {} zone || SoloRaid.Selected is not {} mode) return;
        var net=FikaGlobals.NetworkManager;
        bool host=FikaBackendUtils.IsServer;
        if(current!=null || __1==null || __2==null || __6?.Id!=zone.MapId || __17?.location!=zone.MapId ||
            FikaBackendUtils.IsHeadless || FikaBackendUtils.IsHeadlessGame || FikaBackendUtils.IsScav ||
            FikaBackendUtils.IsReconnect || FikaBackendUtils.IsTransit || FikaBackendUtils.IsSpectator ||
            (host?net is not FikaServer:net is not FikaClient))
        {
            Info("Unsupported lobby, skipping TD");
            SoloRaid.Reset();
            return;
        }
        var map=__6.MemberwiseClone().Cast<LocationSettings.Location>();
        map.session_duration_minutes=map.EscapeTimeLimit=WavePlan.RaidMinutes;
        var settings=__17.MemberwiseClone().Cast<LocalRaidSettings>();
        var local=(settings.selectedLocation??map).MemberwiseClone().Cast<LocationSettings.Location>();
        local.session_duration_minutes=local.EscapeTimeLimit=WavePlan.RaidMinutes;
        if(local.Loot!=null) local.Loot=new LootData();
        settings.selectedLocation=local;
        string date="",time=mode.Id=="impossible"?"02:00:00":"12:00:00";
        float factor=1;
        var clock=GameDateTime.Create(Il2CppSystem.DateTime.UtcNow,ref date,ref time,ref factor,true);
        if(clock!=null) __3=clock;
        __6=map; __17=settings; __14=TimeSpan.FromMinutes(WavePlan.RaidMinutes);
        __8=new WavesSettings(EBotAmount.NoBots,EBotDifficulty.AsOnline,false,false);
        current=new(__2,__1.Id,zone,mode,host,net);
        SoloRaid.ConsumeCoop();
        Info($"Creating {zone.ZoneId} {mode.Id} host={host}");
    }

    [HarmonyPatch(typeof(CoopGame),"Create"), HarmonyPostfix]
    static void After(CoopGame __result)
    {
        if(current is {} r && __result!=null && __result.GameWorld?.Pointer==r.World.Pointer) r.Game=__result;
    }

    [HarmonyPatch(typeof(BaseGameController),"GetSpawnPosition"), HarmonyPostfix]
    static void Position(BaseGameController __instance,ref Vector3 __result)
    {
        if(current is not {} r || r.Game?.GameController!=__instance) return;
        var p=r.Zone.PlayerSpawn;
        float angle=r.Net.NetId*2.39996f;
        __result=new Vector3(p.X,p.Y,p.Z);
        if(!r.Host) __result+=new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle))*1.3f;
    }

    [HarmonyPatch(typeof(BaseGameController),"GetSpawnRotation"), HarmonyPostfix]
    static void Rotation(BaseGameController __instance,ref Quaternion __result)
    {
        if(current is {} r && r.Game?.GameController==__instance)
            __result=Quaternion.Euler(0,r.Zone.PlayerSpawn.Yaw,0);
    }

    [HarmonyPatch(typeof(HostGameController),"StartBotsSystem"), HarmonyPrefix]
    static bool Defaults(HostGameController __instance,ref Task __result)
    {
        if(current is not {Host:true} r || r.Game?.GameController!=__instance) return true;
        __result=Task.CompletedTask;
        Info("Suppressed native waves");
        return false;
    }

    [HarmonyPatch(typeof(HostGameController),"CreateBot"), HarmonyPrefix]
    static void Bot(HostGameController __instance,GameWorld __0,Profile __1,ref Vector3 __2)
    {
        if(current is {Host:true,Game:{} game} && game.GameController==__instance)
            WaveRaid.RedirectBot(game.Pointer,__0,__1,ref __2);
    }

    [HarmonyPatch(typeof(CoopGame),"Dispose"), HarmonyPrefix]
    static void End(CoopGame __instance)
    {
        if(current is not {} r || r.Game?.Pointer!=__instance.Pointer) return;
        Clear(r);
    }
    static void Clear(Raid r)
    {
        current=null; inbox.Clear(); r.Guest.Close(); SoloRaid.Reset();
    }

    internal static void Tick()
    {
        if(current is not {Game:{} game} r || r.Leaving || r.Fault) return;
        try
        {
            if(game==null || r.World==null) { Clear(r); return; }
            if(game.Status!=GameStatus.Started || r.World.MainPlayer is not {} player || player.ProfileId!=r.Id) return;
            if(!r.Started)
            {
                r.Started=true;
                RaidBoundary.Arm(r.World,r.Id,r.Zone);
                if(r.Host) WaveRaid.Arm(r.World,r.Id,r.Zone,r.Mode);
                Info($"Started host={r.Host} position={player.Position}");
            }
            RaidBoundary.CheckPosition();
            void Exit()
            {
                if(player.TryCast<FikaPlayer>() is not {} local || player.HealthController?.IsAlive!=true) return;
                r.Leaving=true;
                var name="TD_"+r.Zone.ZoneId+"_Victory";
                game.ExitStatus=ExitStatus.Survived;
                game.ExitLocation=name;
                game.Extract(local,null!,null!);
                if(game.Status==GameStatus.Started && game.ExtractedPlayers.Contains(local.NetId) &&
                   game.ExitStatus is ExitStatus.Survived or ExitStatus.Runner && player.HealthController?.IsAlive==true)
                    game.Stop(r.Id,ExitStatus.Survived,name,0f);
            }
            if(r.Host)
            {
                if(game.GameController is not HostGameController host || host.BotsController==null) return;
                WaveRaid.HostFrame(game,host.BotsController,Exit,!FikaBackendUtils.IsSinglePlayer);
                if(r.Leaving || Time.unscaledTime<r.Next || WaveRaid.ForWorld(r.World) is not {} run) return;
                r.Next=Time.unscaledTime+.5f;
                var state=new WaveState{Zone=r.Zone.ZoneId,Mode=r.Mode.Id,Index=run.Index,Left=run.Remaining,
                    Points=run.Bank.Points,Won=run.Won};
                r.Net.SendData(ref state,DeliveryMethod.ReliableOrdered,broadcast:true);
                return;
            }
            while(inbox.TryDequeue(out var packet))
            {
                if(!ReferenceEquals(packet.net,r.Net)) continue;
                var s=packet.state;
                if(s.Zone!=r.Zone.ZoneId || s.Mode!=r.Mode.Id)
                    throw new InvalidOperationException("Select the same TD zone and difficulty as host");
                if(s.Index<0 || s.Index>r.Mode.Waves.Length || s.Left<0 || s.Points<0) continue;
                r.Last=s;
                if(s.Won && s.Index==r.Mode.Waves.Length && s.Left==0 && !r.Won)
                {
                    r.Won=true;
                    if(r.Mode.Id=="very_hard") SecretDifficultyProgress.Unlock(r.Id);
                }
            }
            if(player.IsInventoryOpened || player.HealthController?.IsAlive!=true) { r.Guest.Hide();return; }
            if(r.Last is {} v)
                r.Guest.Guest(r.Mode,Math.Clamp(v.Index+(v.Left==0?1:0),1,r.Mode.Waves.Length),v.Left,v.Points,r.Won);
            if(r.Won && !Cursor.visible && Input.GetKeyDown(KeyCode.F11)) Exit();
        }
        catch(Exception e) { r.Fault=true; TowerDefencePlugin.Logger.LogError("[TD Fika] "+e); }
    }
}
