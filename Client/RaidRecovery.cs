using EFT;
using EFT.HealthSystem;
using UnityEngine;
using UnityEngine.AI;
using Step=TowerDefence.EnemyRecovery.Action;

namespace TowerDefence;

internal sealed partial class RaidSquad
{
    readonly Dictionary<string,EnemyRecovery> recovery=new();
    readonly float minX=zone.Boundary.Points.Min(p=>p.X)-25,maxX=zone.Boundary.Points.Max(p=>p.X)+25,
        minZ=zone.Boundary.Points.Min(p=>p.Z)-25,maxZ=zone.Boundary.Points.Max(p=>p.Z)+25;
    readonly Vector3 recoveryCenter=zone.AiTarget is {} target?new(target.X,target.Y,target.Z):
        new(zone.PlayerSpawn.X,zone.PlayerSpawn.Y,zone.PlayerSpawn.Z);
    float nextRecoveryWarning;
    int recoveryCursor;
    readonly List<(Vector3 spot,float until)> reserved=new();
    internal bool RemovedByRecovery(string id)=>recovery.TryGetValue(id,out var state) && state.Removed;
    static float DistanceXZ(Vector3 a,Vector3 b)=>(a.x-b.x)*(a.x-b.x)+(a.z-b.z)*(a.z-b.z);
    static System.Numerics.Vector3 Position(Vector3 p)=>new(p.x,p.y,p.z);
    static void RecoveryLog(string id,string message)=>TowerDefencePlugin.Logger.LogInfo($"[TD Recovery] {id} {message}");

    bool Recover(Player p,BotOwner owner,Vector3 goal,Dictionary<string,Player> bots,float now)
    {
        var id=p.ProfileId;
        if(!Attacking(id) || p.HealthController?.IsAlive!=true) return false;
        if(!recovery.TryGetValue(id,out var state)) recovery[id]=state=new();
        var at=p.Position;
        var m=owner.Memory;
        bool active=owner.BotState==EBotState.Active;
        bool busy=!active || m==null || DistanceXZ(at,goal)<225 || InCombat(owner,now) ||
            now-m.LastTimeHit<15 || now-m.UnderFireTime<15 ||
            (m.GoalEnemy is {} enemy && (now-enemy.PersonalLastSeenTime<20 || now-m.EnemySetTime<20));
        bool inside=fence.Clearance(at.x,at.z)>=0;
        bool escaped=at.x<minX || at.x>maxX || at.z<minZ || at.z>maxZ;
        var step=state.Tick(now,Position(at),inside,escaped,active,busy);
        switch(step)
        {
            case Step.Relocate:
                if(!RecoveryPoint(goal,bots,now,out var point))
                {
                    RecoveryLog(id,"NO_SAFE_RECOVERY_POINT");
                    break;
                }
                p.Teleport(point,false);
                reserved.Add((point,now+20));
                state.Sent(now,Position(point));
                RecoveryLog(id,$"RETURN_REQUESTED {at} -> {point}");
                return true;
            case Step.Arrived: RecoveryLog(id,"RETURN_CONFIRMED"); break;
            case Step.Recovered: RecoveryLog(id,"RECOVERY_SUCCESS"); break;
            case Step.ArrivalFailed: RecoveryLog(id,"RETURN_NOT_CONFIRMED"); break;
            case Step.Remove:
                if(!busy && active && p.HealthController?.TryCast<ActiveHealthController>() is {} health && health.IsAlive)
                {
                    try { health.Kill(EDamageType.Undefined); }
                    finally { state.Removed=!health.IsAlive; }
                    RecoveryLog(id,state.Removed?"REMOVE_CONFIRMED":"REMOVE_NOT_CONFIRMED");
                    return state.Removed;
                }
                RecoveryLog(id,"REMOVE_CONTROLLER_UNAVAILABLE");
                break;
        }
        return false;
    }


    bool RecoveryPoint(Vector3 player,Dictionary<string,Player> bots,float now,out Vector3 point)
    {
        point=default;
        reserved.RemoveAll(r=>r.until<=now);
        if(!NavMesh.SamplePosition(recoveryCenter,out var end,3,NavMesh.AllAreas) &&
           !NavMesh.SamplePosition(player,out end,4,NavMesh.AllAreas)) return false;
        var path=new NavMeshPath();
        foreach(float radius in new[]{16f,24f,32f})
        for(int i=0;i<16;i++)
        {
            int slot=(recoveryCursor+i)%16;
            float angle=slot*Mathf.PI/8;
            var probe=end.position+new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle))*radius;
            if(!NavMesh.SamplePosition(probe,out var hit,2,NavMesh.AllAreas)) continue;
            var spot=hit.position;
            if(reserved.Any(r=>DistanceXZ(spot,r.spot)<9) ||
               fence.Clearance(spot.x,spot.z)<.5 || Math.Abs(spot.y-end.position.y)>2.5f ||
               DistanceXZ(spot,player)<225 || bots.Values.Any(b=>b!=null && DistanceXZ(spot,b.Position)<9) ||
               guards.Values.Any(g=>g.player!=null && DistanceXZ(spot,g.player.Position)<9) ||
               Physics.CheckCapsule(spot+Vector3.up*.48f,spot+Vector3.up*1.52f,.32f,
                   Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)) continue;
            if(!NavMesh.CalculatePath(spot,end.position,NavMesh.AllAreas,path) ||
                path.status!=NavMeshPathStatus.PathComplete) continue;
            point=spot;
            recoveryCursor=(slot+7)%16;
            return true;
        }
        return false;
    }
}
