using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace TowerDefence;

[HarmonyPatch]
internal sealed partial class RaidSquad(GameWorld world,string playerId,ZoneData zone)
{
    internal static RaidSquad? Active;
    internal static bool Installed;
    readonly Dictionary<string,bool> sides=new();
    readonly Dictionary<string,(Player player,Vector3 post,string name)> guards=new();
    readonly Dictionary<string,(Vector3 at,float time)> watch=new();
    readonly ZoneFence fence=new(zone);
    readonly HashSet<string> escorts=new();
    sealed class EscortStats
    {
        internal float next,lastTrigger;
        internal int routes,holds,combatChecks,bursts;
        internal void Observe(string id,BotOwner owner,float now,EscortMotion.Command command)
        {
            if(command==EscortMotion.Command.Combat) combatChecks++;
            if(command==EscortMotion.Command.Hold) holds++;
            float trigger=owner.ShootData?.LastTriggerPressd??0;
            if(trigger>lastTrigger) { lastTrigger=trigger; bursts++; }
            if(next==0) next=now+30;
            if(now<next) return;
            TowerDefencePlugin.Logger.LogInfo($"[TD Escort] {id} routes={routes} holds={holds} combatChecks={combatChecks} triggerChanges={bursts}");
            routes=holds=combatChecks=bursts=0;
            next=now+30;
        }
    }
    readonly Dictionary<string,EscortStats> escortStats=new();
    readonly Dictionary<string,EscortMotion> motion=new();
    readonly Dictionary<string,Vector3> routeOrigin=new();
    internal bool HasEscorts=>escorts.Count>0;
    internal int Guards=>guards.Count;
    internal IEnumerable<(Player player,Vector3 post,string name)> GuardsForHud=>guards.Values;
    static readonly HashSet<string> defenderIds=new();
    [HarmonyPrefix,HarmonyPatch(typeof(GameWorld),nameof(GameWorld.Awake))]
    static void ClearLabels()=>defenderIds.Clear();
    [HarmonyPostfix,HarmonyPatch(typeof(EFT.UI.SessionEnd.KillListVictim),"Show")]
    static void Faction(EFT.UI.SessionEnd.KillListVictim __instance,VictimStats __0)
    {
        if(__0!=null && defenderIds.Contains(__0.ProfileId) && __instance._faction!=null)
            __instance._faction.text=L.T("Защитник");
    }
    internal void Track(string id,bool ally)=>sides[id]=ally;
    bool Attacking(string id)=>sides.TryGetValue(id,out bool ally) && !ally;
    internal bool UseRaider(string id,WildSpawnType role)=>
        WaveRaid.ForWorld(world) is {} run &&
        WavePlan.UseRaiderStrategy(Attacking(id),role.ToString(),run.Mode.Id==SecretDifficultyProgress.Id);
    readonly EnemyMarkers<Vector3> markers=new();
    internal Vector3 MarkerPoint(string id,Vector3 position)=>
        Attacking(id)?markers.Read(id,Time.time,position):position;
    internal void Forget(string id) { markers.Forget(id); sides.Remove(id);patrolPaused.Remove(id);watch.Remove(id);recovery.Remove(id);motion.Remove(id);escortStats.Remove(id);routeOrigin.Remove(id);helmetChecks.Remove(id); }
    internal bool IsAlly(string id)=>guards.ContainsKey(id);
    internal void CheckPost(Vector3 position)
    {
        if(!Installed) throw new InvalidOperationException(L.T("Система команд недоступна"));
        if(Physics.CheckCapsule(position+Vector3.up*.42f,position+Vector3.up*1.52f,.33f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
            throw new InvalidOperationException(L.T("Место занято или над ним препятствие"));
        if(Occupied(position,null)) throw new InvalidOperationException(L.T("Позиция занята"));
    }
    internal void Assign(Player bot,Vector3 post,Hire type)
    {
        defenderIds.Add(bot.ProfileId);
        if(type.Escort)
        {
            escorts.Add(bot.ProfileId);
            motion[bot.ProfileId]=new();
            escortStats[bot.ProfileId]=new();
            routeOrigin[bot.ProfileId]=bot.Position;
        }
        guards[bot.ProfileId]=(bot,post,type.Nickname);
        try { bot.AIData?.BotOwner?.BotsGroup?.Lock(); } catch(Exception e) { TowerDefencePlugin.Logger.LogWarning(e.Message); }
    }

    bool Occupied(Vector3 point,string? except)
    {
        foreach(var entry in guards)
        {
            if(entry.Key==except) continue;
            var guard=entry.Value;
            if(guard.player!=null && Vector3.Distance(guard.player.Position,point)<1.6f) return true;
            if(Vector3.Distance(guard.post,point)<1.6f) return true;
        }
        return false;
    }

    internal Vector3 EscortSpawn()
    {
        if(!FindEscortPoint(world.MainPlayer,null,out var point))
            throw new InvalidOperationException(L.T("Нет места в 5–10 м. Выйдите на открытый участок"));
        return point;
    }

    // Prefer the side the escort is already on so turning the camera never sends it across the player.
    bool FindEscortPoint(Player leader,Player? escort,out Vector3 point)
    {
        point=default;
        var center=leader.Position;
        var axis=Vector3.ProjectOnPlane(escort==null?-leader.LookDirection:escort.Position-center,Vector3.up);
        axis=axis.sqrMagnitude<.01f?Vector3.back:axis.normalized;
        var path=new NavMeshPath();
        bool anchored=NavMesh.SamplePosition(center,out var anchor,1.8f,NavMesh.AllAreas);
        for(int i=0;i<36;i++)
        {
            int k=i%12;
            float angle=(k%2==0?1:-1)*((k+1)/2)*30;
            float radius=i<12?7.5f:i<24?5.8f:9f;
            var want=center+Quaternion.Euler(0,angle,0)*axis*radius;
            if(!NavMesh.SamplePosition(want,out var hit,1.25f,NavMesh.AllAreas)) continue;
            var pos=hit.position;
            if(Mathf.Abs(pos.y-center.y)>1.65f || !CargoPlan.InEscortRange(Vector3.Distance(center,pos)) ||
                fence.Clearance(pos.x,pos.z)<.55 || Occupied(pos,escort?.ProfileId) ||
                Physics.CheckCapsule(pos+Vector3.up*.47f,pos+Vector3.up*1.57f,.33f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)) continue;
            if(anchored)
            {
                if(NavMesh.Raycast(anchor.position,pos,out _,NavMesh.AllAreas)) continue;
            }
            else if(Physics.Linecast(center+Vector3.up,pos+Vector3.up,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)) continue;
            if(escort!=null && (!NavMesh.CalculatePath(escort.Position,pos,NavMesh.AllAreas,path) ||
                path.status!=NavMeshPathStatus.PathComplete)) continue;
            point=pos+Vector3.up*.05f;
            return true;
        }
        return false;
    }

    internal void Follow(float now)
    {
        if(world.MainPlayer is not {} leader || leader.HealthController?.IsAlive!=true) return;
        foreach(var id in escorts.ToArray())
        {
            if(!guards.TryGetValue(id,out var guard)) { escorts.Remove(id); continue; }
            var p=guard.player;
            if(p==null || p.HealthController?.IsAlive!=true) continue;
            var owner=p.AIData?.BotOwner;
            if(owner==null || owner.IsDead || owner.BotState!=EBotState.Active) continue;
            var state=motion[id];
            var here=p.Position;
            var center=leader.Position;
            float distance=Vector3.Distance(here,center);
            bool inside=fence.Clearance(here.x,here.z)>.25f;
            bool busy=InCombat(owner,now) || owner.ShootData?.Shooting==true ||
                (owner.Memory?.GoalEnemy!=null && now-owner.Memory.EnemySetTime<3);
            bool connected=inside && Mathf.Abs(here.y-center.y)<2 && CargoPlan.InEscortRange(distance) &&
                !NavMesh.Raycast(here,center,out _,NavMesh.AllAreas);
            var command=state.Update(now,busy,distance,connected,Vector3.Distance(center,routeOrigin[id]),
                owner.Mover?.IsMoving==true);
            escortStats[id].Observe(id,owner,now,command);
            if(state.Sprint && distance<11) { state.Sprint=false; owner.Sprint(false,false); }
            if(command==EscortMotion.Command.Combat)
            {
                if(state.Sprint) { state.Sprint=false; owner.Sprint(false,false); }
                watch.Remove(id);
                guards[id]=(p,here,guard.name);
                continue;
            }
            if(!state.PatrolPaused)
            {
                state.PatrolPaused=true;
                owner.PatrollingData?.Pause();
            }
            if(command==EscortMotion.Command.Hold)
            {
                if(state.Sprint) { state.Sprint=false; owner.Sprint(false,false); }
                if(owner.Mover?.IsMoving==true) owner.StopMove();
            }
            if(connected && !state.Routing)
            {
                guards[id]=(p,here,guard.name);
                watch.Remove(id);
                continue;
            }
            if(!watch.TryGetValue(id,out var last) || Vector3.Distance(here,last.at)>1.5f)
                watch[id]=last=(here,now);
            bool stalled=now-last.time>5;
            bool recover=(distance>14 || !inside) && now-last.time>12 && now-(owner.Memory?.LastTimeHit??0)>15;
            if(command!=EscortMotion.Command.Route && !(stalled && state.Routing && now>=state.NextRoute)) continue;
            state.NextRoute=now+1.4f;
            float reach=.8f;
            if(!FindEscortPoint(leader,recover?null:p,out var target))
            {
                if(distance<=10 || !NavMesh.SamplePosition(center,out var near,2,NavMesh.AllAreas)) continue;
                target=near.position;
                reach=6;
                recover=false;
            }
            if(recover)
            {
                if(state.Sprint) owner.Sprint(false,false);
                p.Teleport(target,false);
                state.Reset();
                watch.Remove(id);
                guards[id]=(p,target,guard.name);
                continue;
            }
            // One non-forced order, without setting a competing persistent GoToSomePoint goal.
            var result=owner.GoToPoint(target,true,reach,false,true,false,false,false);
            if(result==NavMeshPathStatus.PathInvalid) continue;
            escortStats[id].routes++;
            state.Started();
            routeOrigin[id]=center;
            guards[id]=(p,target,guard.name);
            if(distance>15 && !state.Sprint)
            {
                owner.Sprint(true,false);
                state.Sprint=true;
            }
        }
    }

    // Decide the relation before EFT updates its own dictionaries and notifies the AI.
    [HarmonyPostfix,HarmonyPatch(typeof(BotHostilityService),nameof(BotHostilityService.EvaluateHostility),
        new Type[]{typeof(BotGroupInnerHostilityData),typeof(BotHostilityData)})]
    static void BotRelation(BotGroupInnerHostilityData __0,BotHostilityData __1,ref HostilityEvaluationResult __result)
    {
        if(Active!=null) Adjust(__0,__1?.Player,ref __result);
    }

    [HarmonyPostfix,HarmonyPatch(typeof(BotHostilityService),nameof(BotHostilityService.EvaluateHostility),
        new Type[]{typeof(BotGroupInnerHostilityData),typeof(PlayerHostilityData)})]
    static void PlayerRelation(BotGroupInnerHostilityData __0,PlayerHostilityData __1,ref HostilityEvaluationResult __result)
    {
        if(Active!=null) Adjust(__0,__1?.Player,ref __result);
    }

    static void Adjust(BotGroupInnerHostilityData data,IPlayer? target,ref HostilityEvaluationResult result)
    {
        if(Active is not {} team || target==null || result==null || result.Hostility==BotHostilityStatus.DeadTarget) return;
        try
        {
            var group=data?.OwnedGroup;
            if(group==null || group.MembersCount<1 || group.Member(0)?.GetPlayer is not {} actor) return;
            if(!team.sides.TryGetValue(actor.ProfileId,out bool ally)) return;
            bool other=target.ProfileId==team.worldPlayer || (SoloRaid.CoopEnabled && !target.IsAI);
            if(!other && !team.sides.TryGetValue(target.ProfileId,out other)) return;
            var status=ally==other?BotHostilityStatus.Ally:BotHostilityStatus.Enemy;
            if(result.Hostility!=status) result=new HostilityEvaluationResult(status,"TowerDefence");
        }
        catch(Exception ex)
        {
            if(!team.warned) TowerDefencePlugin.Logger.LogWarning("[TD Teams] "+ex.Message);
            team.warned=true;
        }
    }
    bool warned;
    readonly string worldPlayer=playerId;

    internal void Orders(Dictionary<string,Player> bots,float now)
    {
        foreach(var pair in guards.ToArray())
        {
            var (p,post,_)=pair.Value;
            if(p==null || p.HealthController?.IsAlive!=true) { guards.Remove(pair.Key); escorts.Remove(pair.Key); Forget(pair.Key);continue; }
            if(escorts.Contains(pair.Key)) continue;
            var owner=p.AIData?.BotOwner;
            if(owner==null || owner.IsDead) continue;
            if(InCombat(owner,now)) continue;
            float distance=Vector3.Distance(p.Position,post);
            if(distance>2) Advance(owner,p,post,now,true);
            else if(owner.Mover?.IsMoving==true) owner.StopMove();
        }
        if(world.MainPlayer is not {} player || player.HealthController?.IsAlive!=true) return;
        var goal=player.Position;
        foreach(var p in bots.Values)
        {
            if(p==null || p.AIData?.BotOwner is not {} owner || owner.IsDead) continue;
            try
            {
                if(Recover(p,owner,goal,bots,now)) continue;
            }
            catch(Exception e)
            {
                if(now>=nextRecoveryWarning)
                {
                    nextRecoveryWarning=now+15;
                    TowerDefencePlugin.Logger.LogWarning("[TD Recovery] "+e);
                }
            }
            try
            {
                if(InCombat(owner,now)) continue;
                if(Vector3.Distance(p.Position,goal)>2) Advance(owner,p,goal,now,false);
                else watch.Remove(p.ProfileId);
            }
            catch(Exception e)
            {
                if(now>=nextRouteWarning)
                {
                    nextRouteWarning=now+15;
                    TowerDefencePlugin.Logger.LogWarning($"[TD Route] {p.ProfileId} {e}");
                }
            }
        }
    }

    static bool InCombat(BotOwner owner,float now)
    {
        if(owner.BotState!=EBotState.Active || owner.Memory is not {} m) return true;
        if(m.IsUnderFire || owner.Medecine?.Using==true || owner.WeaponManager?.Reload?.Reloading==true) return true;
        var enemy=m.GoalEnemy;
        return enemy!=null && (enemy.IsVisible || enemy.CanShoot ||
            (enemy.HaveSeenPersonal && now-enemy.PersonalLastSeenTime<6));
    }

    readonly HashSet<string> patrolPaused=new();
    float nextRouteWarning;
    NavMeshPath? approach;
    bool DormRoute(Vector3 at,Vector3 dest,out NavMeshHit target)
    {
        target=default;
        if(!NavMesh.SamplePosition(at,out var start,2,NavMesh.AllAreas)) return false;
        approach??=new NavMeshPath();
        bool Reach(Vector3 probe,float radius,out NavMeshHit hit) =>
            NavMesh.SamplePosition(probe,out hit,radius,NavMesh.AllAreas) &&
            NavMesh.CalculatePath(start.position,hit.position,NavMesh.AllAreas,approach) &&
            approach.status==NavMeshPathStatus.PathComplete;
        if(Reach(dest,1.4f,out target)) return true;
        var below=new Vector3(dest.x,recoveryCenter.y,dest.z);
        return Reach(below,3,out target) || Reach(recoveryCenter,3,out target);
    }

    void Advance(BotOwner owner,Player p,Vector3 dest,float now,bool guard)
    {
        var at=p.Position;
        if(owner.WeaponManager?.Reload?.Reloading==true || owner.Medecine?.FirstAid?.Have2Do==true) return;
        var id=p.ProfileId;
        NavMeshHit target;
        if(!guard && zone.ZoneId=="dormitories")
        {
            if(owner.BotState!=EBotState.Active || !DormRoute(at,dest,out target)) return;
            if(!patrolPaused.Contains(id) && owner.PatrollingData is {} patrol)
            {
                patrol.Pause();
                patrolPaused.Add(id);
            }
            if(Vector3.Distance(at,target.position)<=1.5f) return;
        }
        else if(!NavMesh.SamplePosition(dest,out target,5f,NavMesh.AllAreas)) return;
        if(guard)
        {
            if(!watch.TryGetValue(id,out var prev) || Vector3.Distance(at,prev.at)>2)
                watch[id]=(at,now);
            else if(now-prev.time>20 && now-(owner.Memory?.LastTimeHit??0)>15 &&
                now-(owner.Memory?.LastEnemyTimeSeen??0)>20)
            {
                watch[id]=(at,now);
                p.Teleport(target.position,false);
            }
        }
        owner.GoToSomePointData?.SetPoint(target.position);
        owner.GoToPoint(target.position,true,guard?1:1.5f,false,true,true,false,true);
        if(!guard && Vector3.Distance(at,dest)>18) owner.Sprint(true,false);
    }

    static void EquipHeavy(Profile profile)
    {
        var equipment=profile.Inventory.Equipment;
        Slot At(EquipmentSlot key)=>equipment.GetSlot(key);
        void Clear(EquipmentSlot key)
        {
            var slot=At(key);
            if(slot.ContainedItem!=null) slot.RemoveItemWithoutRestrictions();
        }
        void Wear(EquipmentSlot key,Item item)
        {
            if(At(key).Add(item,false,false).Failed) throw new InvalidDataException("Heavy loadout: "+key);
        }
        static Slot Part(CompoundItem item,string key)=>item.Slots.First(s=>s.ID.Equals(key,StringComparison.OrdinalIgnoreCase));
        var armor=Items.Equipment(CargoPlan.HeavyArmor[System.Random.Shared.Next(CargoPlan.HeavyArmor.Length)]).Cast<CompoundItem>();
        foreach(var name in CargoPlan.PlateSlots)
        {
            var plate=Part(armor,name);
            if(plate.ContainedItem?.GetItemComponent<ArmorComponent>()?.ArmorClass is >=5) continue;
            var filter=plate.Filters.First(f=>f.Plate.HasValue);
            if(plate.ContainedItem!=null) plate.RemoveItemWithoutRestrictions();
            if(plate.Add(Items.Make(filter.Plate.Value.ToString()),false,false).Failed ||
               plate.ContainedItem?.GetItemComponent<ArmorComponent>()?.ArmorClass is not >=5)
                throw new InvalidDataException("Heavy armor: "+name);
        }
        var pair=CargoPlan.HeavyHelmets[System.Random.Shared.Next(CargoPlan.HeavyHelmets.Length)];
        var helmet=Items.Equipment(pair.helmet).Cast<CompoundItem>();
        var mount=Part(helmet,"mod_equipment");
        if(mount.ContainedItem?.StringTemplateId!=pair.visor)
        {
            if(mount.ContainedItem!=null) mount.RemoveItemWithoutRestrictions();
            if(mount.Add(Items.Make(pair.visor),false,false).Failed) throw new InvalidDataException("Heavy visor");
        }
        var toggle=mount.ContainedItem?.GetItemComponent<FaceShieldComponent>()?.Togglable ??
            mount.ContainedItem?.GetItemComponent<TogglableComponent>();
        if(toggle==null) throw new InvalidDataException("Missing visor switch");
        toggle.ForceToggle(true);
        if(!toggle.On) throw new InvalidDataException("Visor not lowered");
        foreach(var key in new[]{EquipmentSlot.Headwear,EquipmentSlot.Earpiece,EquipmentSlot.FaceCover,
            EquipmentSlot.Eyewear,EquipmentSlot.ArmorVest}) Clear(key);
        var rig=At(EquipmentSlot.TacticalVest).ContainedItem?.TryCast<CompoundItem>();
        if(rig!=null && rig.Template.ParentId?.ToString()!=CargoPlan.Rig)
        {
            // Keep the generated PMC magazines and supplies when replacing a plate carrier.
            var replacement=Items.Equipment(CargoPlan.HeavyRig).Cast<CompoundItem>();
            var bag=At(EquipmentSlot.Backpack).ContainedItem?.TryCast<CompoundItem>();
            var grids=replacement.Grids.ToList();
            if(bag!=null) grids.AddRange(bag.Grids);
            var contents=rig.Grids.SelectMany(grid=>grid.Items.Select(item=>(grid,item)))
                .OrderByDescending(x=>x.item.Template.Width*x.item.Template.Height).ToArray();
            foreach(var (grid,item) in contents)
            {
                grid.RemoveWithoutRestrictions(item);
                if(!grids.Any(g=>g.FindLocationForItem(item) is {} cell && !g.Add(item,cell.LocationInGrid,false).Failed))
                    throw new InvalidDataException("Heavy rig capacity");
            }
            Clear(EquipmentSlot.TacticalVest);
            Wear(EquipmentSlot.TacticalVest,replacement);
        }
        Wear(EquipmentSlot.ArmorVest,armor);
        Wear(EquipmentSlot.Headwear,helmet);
        TowerDefencePlugin.Logger.LogInfo($"[TD Heavy] armor={armor.StringTemplateId} helmet={pair.helmet} visor={toggle.On}");
    }

    internal static BotCreationData Configure(BotCreationData original,Hire type)
    {
        var p=original.Profiles[0];
        if(type.Escort)
        {
            if(p.Info.Settings.Role!=WildSpawnType.blackDivision) throw new InvalidDataException("Black Division profile expected");
            return original;
        }
        var role=Enum.Parse<WildSpawnType>(type.PmcRole,true);
        var side=role==WildSpawnType.pmcBEAR?EPlayerSide.Bear:EPlayerSide.Usec;
        var difficulty=Enum.Parse<BotDifficulty>(type.Difficulty,true);
        if(type.HealthMultiplier!=1 && type.HealthMultiplier>0)
            foreach(var part in p.Health.BodyParts.Values)
            {
                part.Health.Maximum*=type.HealthMultiplier;
                part.Health.Current*=type.HealthMultiplier;
            }
        foreach(var pair in type.Clothing)
            if(!string.IsNullOrWhiteSpace(pair.Value))
                p.Customization[Enum.Parse<EBodyModelPart>(pair.Key)]=new MongoID(pair.Value);
        foreach(var pair in type.Equipment)
        {
            var options=pair.Value;
            var id=options.ValueKind==System.Text.Json.JsonValueKind.String ? options.GetString() : options.GetProperty("Id").GetString();
            if(string.IsNullOrWhiteSpace(id)) continue;
            var key=Enum.Parse<EquipmentSlot>(pair.Key);
            var slot=p.Inventory.Equipment.GetSlot(key);
            if(id=="none" && key==EquipmentSlot.FirstPrimaryWeapon) throw new InvalidDataException("Primary weapon required");
            if(slot.ContainedItem!=null) slot.RemoveItemWithoutRestrictions();
            if(id!="none" && slot.Add(Items.Equipment(id,options),false,false).Failed)
                throw new InvalidDataException(pair.Key);
        }
        if(type.Heavy) EquipHeavy(p);
        p.Info.Nickname=L.T(type.Nickname);
        p.Info.Side=side;
        p.Info.Settings.Role=role;
        p.Info.Settings.BotDifficulty=difficulty;
        var data=BotCreationData.CreateWithoutProfile(new GetProfileDataParams(side,role,difficulty,0,new BotSpawnParams(),false).Cast<IGetProfileData>());
        original.RemoveProfile(p);
        data.AddProfile(p);
        return data;
    }
}

