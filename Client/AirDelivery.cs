using EFT;
using EFT.Airdrop;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using Cargo=JsonType.AirdropContainerData;
using Response=Comfort.Common.Result<JsonType.AirdropContainerData>;
using Job=Il2CppSystem.Threading.Tasks.Task<bool>;
using Object=UnityEngine.Object;

namespace TowerDefence;

[HarmonyPatch]
internal sealed class AirDelivery
{
    internal static bool Installed;
    static AirDelivery? active;
    readonly string key=Guid.NewGuid().ToString("N")[..24];
    GameObject? marker;
    Cargo cargo=null!;
    Job? loaded;
    EFT.SynchronizableObjects.AirdropSynchronizableObject? drop;
    bool served;
    float sent;
    internal bool Done=>loaded?.IsCompleted??(Time.unscaledTime-sent>15);
    internal void Release()
    {
        if(ReferenceEquals(active,this)) active=null;
        if(marker!=null) Object.Destroy(marker);
        marker=null;
    }
    internal bool Success=>served && loaded!=null && !loaded.IsFaulted && !loaded.IsCanceled && loaded.Result;

    internal void LogFailure()=>TowerDefencePlugin.Logger.LogWarning(
        $"[TD Air] Delivery failed: served={served}, job={loaded?.Status}, error={loaded?.Exception}");

    static bool LandingPoint(GameWorld world,ZoneData zone,out Vector3 point)
    {
        point=default;
        var fence=new ZoneFence(zone);
        bool Inside(Vector3 v)=>fence.Clearance(v.x,v.z)>.4;
        var spawn=zone.PlayerSpawn;
        var center=zone.AiTarget is {} a ? new Vector3(a.X,a.Y,a.Z) : new Vector3(spawn.X,spawn.Y,spawn.Z);
        var rotation=Quaternion.Euler(0,spawn.Yaw,0);
        int mask=LayersMaskController.HighPolyWithTerrainNoGrassMask | 1 | (1<<LayersMaskController.DoorLayer);
        var path=new NavMeshPath();
        if(!NavMesh.SamplePosition(center,out var anchor,6f,NavMesh.AllAreas)) return false;
        foreach(float radius in new[]{0f,5f,10f,15f,20f,25f,30f,36f,42f})
        for(int i=0;i<(radius==0?1:24);i++)
        {
            var probe=center+rotation*Quaternion.Euler(0,15*i,0)*Vector3.forward*radius;
            if(!NavMesh.SamplePosition(probe,out var hit,3f,NavMesh.AllAreas)) continue;
            var p=hit.position;
            if(Mathf.Abs(p.y-center.y)>3f || (world.MainPlayer.Position-p).sqrMagnitude<36f ||
               !Inside(p) ||
               !Inside(p+Vector3.right*4) ||
               !Inside(p-Vector3.right*4) ||
               !Inside(p+Vector3.forward*4) ||
               !Inside(p-Vector3.forward*4)) continue;
            if(Physics.CheckBox(p+Vector3.up*2,new Vector3(1.6f,1.55f,1.6f),Quaternion.identity,mask,QueryTriggerInteraction.Ignore) ||
               Physics.SphereCast(p+Vector3.up*100,1.6f,Vector3.down,out _,97.8f,mask,QueryTriggerInteraction.Ignore)) continue;
            if(!NavMesh.CalculatePath(anchor.position,p,NavMesh.AllAreas,path) || path.status!=NavMeshPathStatus.PathComplete) continue;
            point=p;
            return true;
        }
        return false;
    }

    // The manifest may be requested after InitAirdrop returns. Match only this flight key.
    [HarmonyPrefix,HarmonyPatch(typeof(AirdropManager),nameof(AirdropManager.TakeAirdropPoint))]
    static bool DropPoint(Vector3 __1,ref GameObject __result)
    {
        if(active?.marker==null || active.marker.transform.position!=__1) return true;
        __result=active.marker;
        return false;
    }

    [HarmonyPrefix,HarmonyPatch(typeof(ClientBackendSession),nameof(ClientBackendSession.InternalLoadLootContainerData),new Type[]{typeof(string)})]
    static bool Manifest(string __0,ref Il2CppSystem.Threading.Tasks.Task<Response> __result)
    {
        if(active==null || __0!=active.key) return true;
        __result=Il2CppSystem.Threading.Tasks.Task.FromResult<Response>(new Response(active.cargo));
        active.served=true;
        TowerDefencePlugin.Logger.LogInfo($"[TD Air] Manifest served, entries={active.cargo.data.Length}");
        return false;
    }

    [HarmonyPostfix,HarmonyPatch(typeof(ServerAirdropManager),nameof(ServerAirdropManager.InitContainerLoot))]
    static void Receipt(EFT.SynchronizableObjects.AirdropSynchronizableObject __0,string __1,Job __result)
    {
        if(active!=null && active.key==__1) { active.drop=__0; active.loaded=__result; }
    }

    internal void VerifyLoot()
    {
        try
        {
            if(drop==null) return;
            var ids=cargo.data.Select(row=>row._id.ToString()).ToHashSet();
            int found=0,repaired=0,stacks=0,refilled=0;
            foreach(var container in drop.GetComponentsInChildren<EFT.Interactive.LootableContainer>(true))
            {
                if(container.ItemOwner?.Root is not {} root) continue;
                foreach(var item in root.GetAllItems())
                {
                    if(!ids.Remove(item.Id)) continue;
                    found++;
                    if(Items.LooseAmmo(item))
                    {
                        stacks++;
                        if(item.StackObjectsCount!=item.StackMaxSize)
                        {
                            item.StackObjectsCount=item.StackMaxSize;
                            refilled++;
                        }
                    }
                    if(item.SpawnedInSession) continue;
                    item.SpawnedInSession=true;
                    repaired++;
                }
            }
            TowerDefencePlugin.Logger.LogInfo($"[TD Air] FIR checked={found} restored={repaired} manifest={cargo.data.Length} ammoStacks={stacks} refilled={refilled}");
        }
        catch(Exception ex) { TowerDefencePlugin.Logger.LogWarning("[TD Air] FIR verification: "+ex.Message); }
    }
    internal void Launch(GameWorld world,ZoneData zone,DropPack pack,string? ammo)
    {
        if(!Installed || active!=null) throw new InvalidOperationException(L.T("Сброс недоступен"));
        if(!LandingPoint(world,zone,out var point)) throw new InvalidOperationException(L.T("Нет площадки для сброса"));
        cargo=Items.Build(pack,ammo);
        marker=new GameObject("TD Drop Point");
        try
        {
            marker.transform.position=point;
            sent=Time.unscaledTime;
            active=this;
            world.Cast<ClientGameWorld>().InitAirdrop(key,true,point);
        }
        catch { Release(); throw; }
        TowerDefencePlugin.Logger.LogInfo($"[TD Air] {pack.NameRu} target={point}, served={served}, job={loaded!=null}");
    }
}

