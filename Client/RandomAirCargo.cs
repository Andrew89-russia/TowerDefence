using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Comfort.Common;
using static TowerDefence.CargoPlan;
using EFT;
using EFT.InventoryLogic;

namespace TowerDefence;

internal sealed class RandomAirCargo
{
    private readonly ItemFactory factory=Singleton<ItemFactory>.Instance;
    private readonly Random rng=new(Guid.NewGuid().GetHashCode());
    private readonly ItemTemplate[] pool;
    private readonly Dictionary<MongoID,Ammo> rounds=new();
    private static bool Is(ItemTemplate t,string id)=>t.ParentId.HasValue && t.ParentId.Value.ToString()==id;
    private static bool Usable(ItemTemplate t)=>t._type==NodeType.Item && !Items.Mission(t) && !t.Unlootable;
    private T Pick<T>(IList<T> values)=>values.Count>0 ? values[rng.Next(values.Count)] :
        throw new InvalidDataException("Empty pool: "+typeof(T).Name);
    private Item New(ItemTemplate t)=>factory.CreateAndFillItem(t._id) ?? throw new InvalidDataException(t._name);
    private static bool External(Weapon.EReloadMode mode)=>mode is Weapon.EReloadMode.ExternalMagazine or
        Weapon.EReloadMode.ExternalMagazineWithInternalReloadSupport;
    private static void Log(string text)=>TowerDefencePlugin.Logger.LogInfo("[TD Air] "+text);

    internal RandomAirCargo()
    {
        pool=Items.Catalog().Where(Usable).ToArray();
        Log($"Available: rigs={pool.Count(t=>Is(t,Rig))}, helmets={pool.Count(t=>Is(t,Head))}, armor={pool.Count(t=>Is(t,CargoPlan.Armor))}, bags={pool.Count(t=>Is(t,Bag))}");
    }

    private IEnumerable<ItemTemplate> Candidates(Slot slot)
    {
        foreach(var id in slot.Filters.SelectMany(f=>f.Filter).Distinct())
            if(factory.ItemTemplates.TryGetValue(id,out var t) && Usable(t)) yield return t;
    }

    // Only alter detached cargo. Reject conflicting parts and keep the original required parts.
    private void Customize(CompoundItem parent,int depth,ref int budget)
    {
        if(depth>3 || budget<=0) return;
        bool attached=false;
        foreach(var slot in parent.Slots.OrderByDescending(s=>s.Required).ThenBy(_=>rng.Next()))
        {
            if(budget<=0) return;
            if(slot.Locked || slot.ID=="mod_magazine" || !slot.ID.StartsWith("mod_",StringComparison.OrdinalIgnoreCase)) continue;
            if(slot.ContainedItem==null && (slot.Required || !attached || rng.Next(100)<65))
            {
                foreach(var t in Candidates(slot).Where(t=>t.TryCast<CompoundItemTemplate>()!=null && t.TryCast<MagazineTemplate>()==null)
                    .OrderBy(_=>rng.Next()))
                {
                    var part=New(t);
                    if(!slot.CheckCompatibility(part) || part.TryCast<CompoundItem>() is not {} mod) continue;
                    if(mod.MissingVitalParts.Any())
                    {
                        if(depth>=3) continue;
                        int spare=budget-1;
                        Customize(mod,depth+1,ref spare);
                        if(mod.MissingVitalParts.Any()) continue;
                    }
                    if(slot.Add(part,false,false).Failed) continue;
                    attached=true;
                    budget--;
                    break;
                }
            }
            if(slot.ContainedItem?.TryCast<CompoundItem>() is {} child) Customize(child,depth+1,ref budget);
        }
    }

    private Item Gear(string category)
    {
        foreach(var t in pool.Where(t=>Is(t,category)).OrderBy(_=>rng.Next()))
        {
            if(t.TryCast<CompoundItemTemplate>() is not {} ct) continue;
            if(category==Head && (t.TryCast<HeadwearTemplate>()==null ||
                (t.TryCast<HeadwearTemplate>() is {armorClass:<=0} && !ct.Slots.Any(s=>s.ID.StartsWith("Helmet_",StringComparison.OrdinalIgnoreCase))))) continue;
            if(category==Rig && (ct.Slots.Any(s=>s.ID.IndexOf("plate",StringComparison.OrdinalIgnoreCase)>=0)
                || t.TryCast<VestTemplate>() is {armorClass:>0})) continue;
            if((category==Rig || category==Bag) && ct.Grids.Length==0) continue;
            if(NewGear(t)?.TryCast<CompoundItem>() is not {} gear) continue;
            if(!Items.FitPlates(gear)) continue;
            if(category==Head || category==CargoPlan.Armor)
            {
                if(!gear.GetAllItems().Any(i=>i.GetItemComponent<ArmorComponent>()?.ArmorClass>0)) continue;
                if(category==Head)
                {
                    int budget=4;
                    Customize(gear,0,ref budget);
                }
            }
            return gear;
        }
        throw new InvalidDataException("No equipment: "+category);
    }

    private Item? NewGear(ItemTemplate t)
    {
        try { return Items.Equipment(t._id.ToString()); }
        catch(Exception ex){ Log("Skipping "+t._name+" "+ex.Message);return null; }
    }

    private Ammo Sample(AmmoTemplate t)
    {
        if(!rounds.TryGetValue(t._id,out var sample)) rounds[t._id]=sample=New(t).Cast<Ammo>();
        return sample;
    }
    private Ammo Round(AmmoTemplate t)
    {
        var ammo=New(t).Cast<Ammo>();
        ammo.StackObjectsCount=1;
        return ammo;
    }

    private void Fill(Magazine mag,AmmoTemplate ammo)
    {
        if(mag.Cartridges.Count!=0 || mag.MaxCount is <1 or >500) throw new InvalidDataException("Magazine capacity");
        for(int i=0;i<mag.MaxCount;i++)
            if(mag.Cartridges.Add(Round(ammo),false).Failed) throw new InvalidDataException("Cartridge rejected");
        if(mag.Cartridges.Count!=mag.MaxCount) throw new InvalidDataException("Short magazine");
    }

    // Choose capacity first so adding more skins of one magazine never increases its odds.
    private int Capacity(IEnumerable<int> capacities)
    {
        var sizes=capacities.Distinct().OrderBy(x=>x).ToArray();
        double ticket=rng.NextDouble()*sizes.Sum(x=>1.0/x);
        foreach(var size in sizes) if((ticket-=1.0/size)<=0) return size;
        return sizes.Last();
    }

    // Work on a fresh EFT preset. Keep each original subtree until its replacement fits.
    private int SwapStock(CompoundItem parent,int depth,ref int attempts)
    {
        if(depth>4 || attempts<=0) return 0;
        int changed=0;
        foreach(var slot in parent.Slots.OrderBy(_=>rng.Next()))
        {
            if(attempts<=0) break;
            if(slot.Locked || slot.ID=="mod_magazine" || !slot.ID.StartsWith("mod_",StringComparison.OrdinalIgnoreCase)
                || slot.ContainedItem is not {} original) continue;
            if(rng.Next(100)<65)
            {
                var alternatives=Candidates(slot).Where(t=>t._id.ToString()!=original.StringTemplateId &&
                    t.TryCast<CompoundItemTemplate>()!=null && t.TryCast<MagazineTemplate>()==null)
                    .OrderBy(_=>rng.Next()).Take(Math.Min(attempts,5)).ToArray();
                if(alternatives.Length>0 && !slot.RemoveItemWithoutRestrictions().Failed)
                {
                    try
                    {
                        foreach(var t in alternatives)
                        {
                            attempts--;
                            var part=New(t);
                            if(part.TryCast<CompoundItem>() is not {} mod || !slot.CheckCompatibility(part)) continue;
                            if(mod.MissingVitalParts.Any())
                            {
                                int spare=5;
                                Customize(mod,depth+1,ref spare);
                                if(mod.MissingVitalParts.Any()) continue;
                            }
                            if(slot.Add(part,false,false).Failed) continue;
                            changed++;
                            break;
                        }
                    }
                    finally
                    {
                        if(slot.ContainedItem==null && slot.Add(original,false,false).Failed)
                            throw new InvalidDataException("Failed to restore "+slot.ID);
                    }
                }
            }
            if(slot.ContainedItem?.TryCast<CompoundItem>() is {} child)
                changed+=SwapStock(child,depth+1,ref attempts);
        }
        return changed;
    }

    internal static Weapon Preset(string id)
    {
        var gun=Items.Factory.GetPresetItem(id)?.TryCast<Weapon>();
        if(gun==null || gun.StringTemplateId!=id || gun.MissingVitalParts.Any() ||
           !gun.Slots.Any(s=>s.ContainedItem!=null))
            throw new InvalidDataException("No complete weapon preset "+id);
        return gun;
    }
    private List<Item> WeaponSet(WeaponTemplate template)
    {
        var gun=Preset(template._id.ToString());
        int attempts=26;
        int changed=SwapStock(gun,0,ref attempts);
        var socket=gun.GetMagazineSlot();
        if(socket==null || socket.Locked) throw new InvalidDataException("Fixed magazine");
        if(socket.ContainedItem!=null) socket.RemoveItemWithoutRestrictions();
        int budget=9;
        Customize(gun,0,ref budget);
        var ammo=pool.Native<AmmoTemplate>().Where(a=>a.StackMaxSize>0 &&
            string.Equals(a.Caliber?.Replace("Caliber",""),gun.AmmoCaliber,StringComparison.OrdinalIgnoreCase) &&
            (gun.Chambers.Length==0 || gun.Chambers.All(s=>s.CheckCompatibility(Sample(a))))).ToArray();
        var magazines=new List<(MagazineTemplate tpl,int capacity,AmmoTemplate[] ammo)>();
        foreach(var t in Candidates(socket).Native<MagazineTemplate>())
        {
            if(t.IsMagazineForStationaryWeapon || !External(t.ReloadMagType)) continue;
            var test=New(t).Cast<Magazine>();
            if(test.MaxCount is <1 or >500 || !socket.CheckCompatibility(test) || socket.Add(test,true,false).Failed) continue;
            var allowed=ammo.Where(a=>test.Cartridges.CheckCompatibility(Sample(a))).ToArray();
            if(allowed.Length>0) magazines.Add((t,test.MaxCount,allowed));
        }
        if(magazines.Count==0) throw new InvalidDataException("No compatible magazines");
        var cargo=new List<Item>{gun};
        int cap=Capacity(magazines.Select(x=>x.capacity));
        var selected=Pick(magazines.Where(x=>x.capacity==cap).ToArray());
        var cartridge=Pick(selected.ammo);
        for(int i=0;i<5;i++)
        {
            var mag=New(selected.tpl).Cast<Magazine>();
            Fill(mag,cartridge);
            if(i!=0){cargo.Add(mag);continue;}
            if(socket.Add(mag,false,false).Failed || !External(gun.ReloadMode) || gun.MissingVitalParts.Any())
                throw new InvalidDataException("Incomplete weapon");
            foreach(var chamber in gun.Chambers)
            {
                if(chamber.ContainedItem!=null) chamber.RemoveItemWithoutRestrictions();
                if(chamber.AddWithoutRestrictions(Round(cartridge)).Failed)
                    throw new InvalidDataException("Chamber rejected round");
            }
        }
        for(int left=300;left>0;)
        {
            var stack=Round(cartridge);
            if(stack.StackMaxSize<1) throw new InvalidDataException("Invalid ammo stack");
            stack.StackObjectsCount=stack.StackMaxSize;
            left-=stack.StackObjectsCount;
            cargo.Add(stack);
        }
        Log($"Weapon {template._name} stock swaps={changed}, parts={gun.GetAllItems().Count()}");
        return cargo;
    }

    private void AddMedical(List<Item> items)
    {
        var treatments=pool.Native<MedsTemplate>().Where(t=>Is(t,Treatment)||Is(t,Injector)).ToArray();
        foreach(var effect in new[]{EDamageEffectType.HeavyBleeding,EDamageEffectType.LightBleeding})
        {
            var options=treatments.Where(t=>t.DamageEffects?.ContainsKey(effect)==true).ToArray();
            for(int i=0;i<2;i++) items.Add(New(Pick(options)));
        }
        var kits=pool.Where(t=>Is(t,Kit)).ToArray();
        for(int i=rng.Next(1,4);i>0;i--) items.Add(New(Pick(kits)));
        foreach(string id in new[]{"590c5d4b86f774784e1b9c45","5448fee04bdc2dbc018b4567"})
            for(int i=0;i<2;i++) items.Add(factory.CreateAndFillItem(new MongoID(id)));
    }

    private static bool Place(EFT.InventoryLogic.Grid grid,Item item)
    {
        var location=grid.FindLocationForItem(item);
        return location!=null && !grid.Add(item,location.LocationInGrid,false).Failed;
    }

    internal CompoundItem Roll()
    {
        int attempts=0;
        foreach(var t in pool.Native<WeaponTemplate>().Where(t=>External(t.ReloadMode)).OrderBy(_=>rng.Next()).Take(20))
        {
            try
            {
                attempts++;
                var items=WeaponSet(t);
                var rig=Gear(Rig).Cast<CompoundItem>();
                var bag=Gear(Bag).Cast<CompoundItem>();
                items.AddRange(new[]{Gear(CargoPlan.Armor),Gear(Head),rig,bag});
                AddMedical(items);
                var box=Items.Make("6223349b3136504a544d1608").Cast<CompoundItem>();
                var extras=bag.Grids.Concat(rig.Grids).ToArray();
                var sorted=items.OrderByDescending(item=>{
                    var size=item.CalculateCellSize();
                    return size.X*size.Y;
                }).ToArray();
                foreach(var item in sorted)
                {
                    if(Place(box.Grids[0],item)) continue;
                    if(item==bag || item==rig || !extras.Any(grid=>Place(grid,item)))
                        throw new InvalidDataException("No room for "+item.StringTemplateId);
                }
                Log("RANDOM "+t._name+" attempts="+attempts+" mags="+string.Join(",",items.Native<Magazine>().Select(x=>x.MaxCount))+" loose="+items.Native<Ammo>().Sum(x=>x.StackObjectsCount));
                return box;
            }
            catch(Exception ex){ Log("Retry "+t._name+" "+ex.Message); }
        }
        throw new InvalidDataException("No complete random loadout");
    }
}

internal static class NativeItems
{
    internal static IEnumerable<T> Native<T>(this IEnumerable<Il2CppSystem.Object> source) where T:Il2CppSystem.Object
    {
        foreach(var item in source) if(item?.TryCast<T>() is {} t) yield return t;
    }
}

