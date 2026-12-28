using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace TowerDefence;

internal sealed partial class RaidSquad
{
    sealed class HeadCheck(Item helmet,WildSpawnType role)
    {
        internal Item helmet=helmet;
        internal readonly WildSpawnType role=role;
        internal float spawned=-1;
        internal int missing,reloads;
        internal float next;
        internal bool observed,restored,reported;
    }
    readonly Dictionary<string,HeadCheck> helmetChecks=new();
    static void HeadLog(string text)=>TowerDefencePlugin.Logger.LogInfo("[TD Helmet] "+text);

    // Check the final profile, after defender loadout customization, before handing it to EFT.
    internal void PrepareHelmet(Profile profile)
    {
        var role=profile.Info.Settings.Role;
        try
        {
            var head=profile.Inventory.Equipment.GetSlot(EquipmentSlot.Headwear);
            if(head.ContainedItem==null && role==WildSpawnType.blackDivision)
            {
                foreach(string id in new[]{"5ea17ca01412a1425304d1c0","5e4bfc1586f774264f7582d3"})
                {
                    var fallback=Items.Equipment(id);
                    if(head.CheckCompatibility(fallback) && !head.Add(fallback,false,false).Failed) break;
                }
            }
            if(head.ContainedItem?.TryCast<CompoundItem>() is not {} helmet ||
               (helmet.Template.TryCast<HelmetTemplate>()==null &&
                helmet.Template.TryCast<HeadwearTemplate>() is not {armorClass:>0} &&
                !helmet.Slots.Any(s=>s.ID.StartsWith("helmet_",StringComparison.OrdinalIgnoreCase))))
            {
                HeadLog($"{role} generated without helmet; headwear={head.ContainedItem?.StringTemplateId}");
                return;
            }
            helmetChecks[profile.Id]=new(helmet,role);
            if(role is not (WildSpawnType.blackDivision or WildSpawnType.pmcBEAR or WildSpawnType.pmcUSEC))
            {
                HeadLog($"{role} {profile.Id} tracking original {helmet.StringTemplateId}");
                return;
            }
            int added=0;
            foreach(var slot in helmet.Slots)
            {
                if(slot.ContainedItem!=null || !slot.ID.StartsWith("helmet_",StringComparison.OrdinalIgnoreCase)) continue;
                var filter=slot.Filters.FirstOrDefault(f=>f.Plate.HasValue);
                if(filter!=null && !slot.Add(Items.Make(filter.Plate.Value.ToString()),false,false).Failed) added++;
            }
            HeadLog($"{role} prepared {helmet.StringTemplateId}, inserts added={added}");
        }
        catch(Exception ex) { HeadLog($"{role} profile check: {ex.Message}"); }
    }

    internal void FactoryHelmet(Profile profile)
    {
        if(!helmetChecks.TryGetValue(profile.Id,out var state)) return;
        try
        {
            var head=profile.Inventory.Equipment.GetSlot(EquipmentSlot.Headwear);
            if(head.ContainedItem is {} actual) state.helmet=actual;
            else if(state.helmet.CurrentAddress==null && head.CheckCompatibility(state.helmet))
                head.Add(state.helmet,false,false);
            HeadLog($"{state.role} {profile.Id} factory head={head.ContainedItem?.Id ?? "empty"} original={state.helmet.Id}");
        }
        catch(Exception ex) { HeadLog($"{state.role} factory: {ex.Message}"); }
    }

    static void RestoreHead(Player p,Slot head,HeadCheck state,float now)
    {
        var original=state.helmet;
        if(!state.reported)
        {
            state.reported=true;
            HeadLog($"{state.role} {p.ProfileId} missing {original.Id} address={original.CurrentAddress?.ContainerName ?? "none"}");
        }
        if(state.restored || now-state.spawned>HelmetRecovery.Window ||
           p.AIData?.BotOwner is not {} owner || owner.Memory is not {} memory) return;
        // Only move the original item from this bot's live inventory. Never reclaim world loot.
        var live=p.Equipment.GetAllItems().FirstOrDefault(i=>i.Id==original.Id);
        var action=HelmetRecovery.Decide(now-state.spawned,state.restored,InCombat(owner,now),
            memory.LastTimeHit>0 && memory.LastTimeHit>=state.spawned-2,live!=null,original.CurrentAddress==null);
        if(action==HelmetRecovery.Action.Move && live!=null)
        {
            if(!head.CheckCompatibility(live) || p.InventoryController is not {} controller) return;
            var move=ItemManipulator.Move(live,new SlotItemAddress(head),controller,true);
            if(move.Failed || move.Value.ItemsDestroyRequired) return;
            state.restored=true;
            controller.RunNetworkTransaction(move.Value.Cast<IOperationResult>(),null);
            HeadLog($"{state.role} {p.ProfileId} requested inventory move to head");
        }
        else if(action==HelmetRecovery.Action.Attach && head.CheckCompatibility(original))
        {
            if(head.Add(original,false,false).Failed) return;
            state.restored=true;
            HeadLog($"{state.role} {p.ProfileId} original helmet reattached");
        }
    }

    internal void CheckHelmets(Dictionary<string,Player> enemies,float now)
    {
        foreach(var pair in helmetChecks.ToArray())
        {
            var id=pair.Key;
            var state=pair.Value;
            if(now<state.next) continue;
            var p=guards.TryGetValue(id,out var ally)?ally.player:enemies.GetValueOrDefault(id);
            if(p==null) continue;
            if(state.spawned<0) state.spawned=now;
            try
            {
                if(p.HealthController?.IsAlive!=true) continue;
                var slot=p.Equipment.GetSlot(EquipmentSlot.Headwear);
                var item=slot.ContainedItem;
                if(item==null)
                {
                    RestoreHead(p,slot,state,now);
                    if(now-state.spawned<=HelmetRecovery.Window) continue;
                    HeadLog($"{state.role} empty slot after spawn; detached={state.helmet.CurrentAddress==null}");
                    helmetChecks.Remove(id);
                    continue;
                }
                if(item.Id!=state.helmet.Id)
                {
                    HeadLog($"{state.role} equipment changed to {item.StringTemplateId}");
                    helmetChecks.Remove(id);
                    continue;
                }
                if(state.reported)
                {
                    HeadLog($"{state.role} {id} confirmed original helmet in head slot {item.Id}");
                    state.reported=false;
                    state.observed=false;
                }
                var body=p.PlayerBody;
                if(body==null || body.SlotViews==null || !body.SlotViews.TryGetByKey(EquipmentSlot.Headwear,out var view)
                    || view==null || view.LoadingJob is {IsCompleted:false}) continue;
                var model=view.Model;
                bool absent=model==null || view._item?.Id!=item.Id;
                bool hidden=!absent && body.IsVisible() && p.IsVisibleToCamera &&
                    (!model!.activeSelf || (view.Renderers is {Length:>0} renderers &&
                     !renderers.Any(r=>r!=null && r.enabled && r.gameObject.activeInHierarchy)));
                if(!state.observed)
                {
                    state.observed=true;
                    HeadLog($"{state.role} equipped={item.StringTemplateId} missingModel={absent} hidden={hidden}");
                }
                if(!absent && !hidden)
                {
                    if(state.reloads>0 && state.missing<0) HeadLog($"{state.role} model restored: {item.StringTemplateId}");
                    state.missing=0;
                    state.next=now+2;
                    continue;
                }
                if(++state.missing<2) continue;
                if(state.reloads>=2)
                {
                    HeadLog($"{state.role} model still missing after reloads: {item.StringTemplateId}");
                    helmetChecks.Remove(id);
                    continue;
                }
                state.missing=-1;
                state.reloads++;
                state.next=now+4;
                HeadLog($"{state.role} reload {item.StringTemplateId} missingModel={absent} hidden={hidden}");
                view.LoadItem();
            }
            catch(Exception e)
            {
                HeadLog($"{state.role} view check: {e.Message}");
                helmetChecks.Remove(id);
            }
        }
    }
}
