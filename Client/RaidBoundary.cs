using EFT;
using HarmonyLib;
using UnityEngine;

namespace TowerDefence;

[HarmonyPatch]
internal static class RaidBoundary
{
    sealed class State(GameWorld world,string profile,ZoneData data)
    {
        internal readonly GameWorld World=world;
        internal readonly string Profile=profile;
        internal readonly ZoneFence Fence=new(data);
        internal readonly ZoneBoundaryVisuals Visuals=new(data.Boundary.Points);
        internal Vector3 Safe=new(data.PlayerSpawn.X,data.PlayerSpawn.Y,data.PlayerSpawn.Z);
        internal IntPtr Movement;
        internal bool BlockLogged;
        internal float Retry;
    }
    static State? active;
    internal static bool Installed;
    internal static void Clear()
    {
        var old=active;
        active=null;
        old?.Visuals.Release();
    }

    internal static void Arm(GameWorld world,string profile,ZoneData data)
    {
        if(!Installed) return;
        Clear();
        active=new State(world,profile,data);
        TowerDefencePlugin.Logger.LogInfo($"[TD Boundary] {data.ZoneId}: {data.Boundary.Points.Length} edges");
    }

    static void Disable(Exception e)
    {
        Clear();
        TowerDefencePlugin.Logger.LogError("[TD Boundary] Disabled: "+e);
    }

    [HarmonyPrefix,HarmonyPatch(typeof(GameWorld),nameof(GameWorld.Dispose))]
    static void End(GameWorld __instance)
    {
        if(active?.World.Pointer==__instance.Pointer) Clear();
    }

    [HarmonyPostfix,HarmonyPatch(typeof(LocalGame),nameof(LocalGame.LateUpdate))]
    internal static void CheckPosition()
    {
        var s=active;
        if(s==null) return;
        try
        {
            if(s.World==null) { Clear(); return; }
            var player=s.World.MainPlayer;
            if(player==null || !player.IsYourPlayer) { s.Movement=IntPtr.Zero; s.Visuals.Update(null,default,0); return; }
            var movement=player.MovementContext;
            if(movement==null) { s.Movement=IntPtr.Zero; s.Visuals.Update(null,default,0); return; }
            if(s.Movement!=movement.Pointer)
            {
                if(player.ProfileId!=s.Profile) { Clear(); return; }
                s.Movement=movement.Pointer;
                TowerDefencePlugin.Logger.LogInfo("[TD Boundary] Local player bound");
            }
            var p=player.Position;
            if(!float.IsFinite(p.x)||!float.IsFinite(p.y)||!float.IsFinite(p.z)) return;
            double margin=s.Fence.Clearance(p.x,p.z);
            s.Visuals.Update(player,p,margin);
            if(margin>=.35) s.Safe=p;
            if(margin<0 && Time.unscaledTime>=s.Retry)
            {
                s.Retry=Time.unscaledTime+.25f;
                player.Teleport(s.Safe,false);
                TowerDefencePlugin.Logger.LogInfo("[TD Boundary] Restored last safe position");
            }
        }
        catch(Exception e) { Disable(e); }
    }

    [HarmonyPrefix,HarmonyPatch(typeof(MovementContext),nameof(MovementContext.DirectApplyMotion))]
    static void Limit(MovementContext __instance,ref Vector3 __0)
    {
        var s=active;
        if(s==null || s.Movement!=__instance.Pointer) return;
        try
        {
            var player=s.World.MainPlayer;
            if(player==null || player.MovementContext?.Pointer!=s.Movement) return;
            var p=player.Position;
            var platform=__instance.PlatformMotion;
            float dx=__0.x+platform.x, dz=__0.z+platform.z;
            float f=s.Fence.Allowed(p.x,p.z,dx,dz);
            if(f>=1) return;
            __0.x=dx*f-platform.x;
            __0.z=dz*f-platform.z;
            if(!s.BlockLogged)
            {
                s.BlockLogged=true;
                TowerDefencePlugin.Logger.LogInfo("[TD Boundary] Outward movement blocked");
            }
        }
        catch(Exception e) { Disable(e); }
    }
}
