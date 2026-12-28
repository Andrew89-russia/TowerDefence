using EFT;
using System.Text.Json;
using EFT.InventoryLogic;
using Comfort.Common;
using Grid=EFT.InventoryLogic.Grid;
namespace TowerDefence;

internal static class Items
{
    internal static ItemFactory Factory=>Singleton<ItemFactory>.Instance;
    internal static IEnumerable<ItemTemplate> Catalog()
    {
        foreach(var pair in Factory.ItemTemplates)
            if(pair.Value!=null && pair.Value._type==NodeType.Item) yield return pair.Value;
    }
    internal static Item Make(string id)
    {
        var item=Factory.CreateAndFillItem(new MongoID(id));
        if(item==null || item.StringTemplateId!=id) throw new InvalidDataException("Unavailable template "+id);
        return item;
    }
    internal static Item Equipment(string id,JsonElement options=default,int depth=0)
    {
        if(depth>8) throw new InvalidDataException(L.T("Слишком много вложенных модулей"));
        bool configured=options.ValueKind==JsonValueKind.Object;
        bool auto=!configured || !options.TryGetProperty("AutoFill",out var flag) || flag.GetBoolean();
        var item=auto?Factory.GetPresetItem(id):null;
        if(item==null || item.StringTemplateId!=id || item.TryCast<CompoundItem>() is {} empty && !empty.Slots.Any(s=>s.ContainedItem!=null))
            item=Make(id);
        var parent=item.TryCast<CompoundItem>();
        if(parent==null) return item;
        foreach(var slot in parent.Slots)
        {
            if(slot.Locked) continue;
            if(auto && slot.ContainedItem==null)
            {
                var filter=slot.Filters.FirstOrDefault(f=>f.Plate.HasValue);
                if(filter!=null && filter.Plate.HasValue)
                    slot.Add(Factory.CreateAndFillItem(filter.Plate.Value),false,false);
            }
            if(!configured) continue;
            string key=slot.ID switch { "Front_plate"=>"FrontPlate","Back_plate"=>"BackPlate","Left_side_plate"=>"LeftPlate","Right_side_plate"=>"RightPlate",_=>slot.ID };
            if(!options.TryGetProperty(key,out var part) &&
               (!options.TryGetProperty("Mods",out var mods) || !mods.TryGetProperty(slot.ID,out part))) continue;
            var child=part.ValueKind==JsonValueKind.String?part.GetString():part.GetProperty("Id").GetString();
            if(string.IsNullOrWhiteSpace(child)) continue;
            if(child=="none" && slot.Required) throw new InvalidDataException(slot.ID);
            if(slot.ContainedItem!=null) slot.RemoveItemWithoutRestrictions();
            if(child!="none" && slot.Add(Equipment(child,part,depth+1),false,false).Failed) throw new InvalidDataException(slot.ID);
        }
        if(item.TryCast<Weapon>()!=null && parent.Slots.Any(s=>s.Required && s.ContainedItem==null))
            throw new InvalidDataException("Incomplete weapon "+id);
        return item;
    }

    internal static List<Item> Stacks(string id,int quantity)
    {
        var result=new List<Item>();
        while(quantity>0)
        {
            var item=Make(id);
            if(item.StackMaxSize<1) throw new InvalidDataException(id);
            item.StackObjectsCount=Math.Min(item.StackMaxSize,quantity);
            quantity-=item.StackObjectsCount;
            result.Add(item);
        }
        return result;
    }
    internal static void Pack(Grid grid,List<Item> items)
    {
        var added=new List<Item>();
        try
        {
            foreach(var item in items.OrderByDescending(x=>x.Template.Width*x.Template.Height))
            {
                var cell=grid.FindLocationForItem(item);
                if(cell==null || grid.Add(item,cell.LocationInGrid,false).Failed)
                    throw new InvalidDataException(L.T("Не помещается в ящик: ")+item.StringTemplateId);
                added.Add(item);
            }
        }
        catch
        {
            foreach(var item in added) grid.RemoveWithoutRestrictions(item);
            throw;
        }
    }

    internal static bool Mission(ItemTemplate t)=>CargoPlan.Mission(t.ParentId?.ToString(),t._name??"",t.QuestItem);

    internal static bool FitPlates(Item item)
    {
        var type=item.Template.ParentId?.ToString();
        if(type!=CargoPlan.Armor && type!=CargoPlan.Rig) return true;
        if(item.TryCast<CompoundItem>() is not {} carrier) return false;
        bool plated=false;
        foreach(var slot in carrier.Slots)
        {
            if(!CargoPlan.PlateSlots.Contains(slot.ID,StringComparer.OrdinalIgnoreCase)) continue;
            plated=true;
            if(slot.ContainedItem==null)
            {
                var ids=slot.Filters.Where(f=>f.Plate.HasValue).Select(f=>f.Plate.Value)
                    .Concat(slot.Filters.SelectMany(f=>f.Filter)).Distinct();
                foreach(var id in ids)
                {
                    if(!Factory.ItemTemplates.TryGetValue(id,out var t) || t._type!=NodeType.Item || Mission(t)) continue;
                    var plate=Make(id.ToString());
                    if(plate.GetItemComponent<ArmorComponent>()?.ArmorClass is >0 && slot.CheckCompatibility(plate)
                        && !slot.Add(plate,false,false).Failed) break;
                }
            }
            if(slot.ContainedItem?.GetItemComponent<ArmorComponent>()?.ArmorClass is not >0) return false;
        }
        return plated || (type==CargoPlan.Rig && !carrier.Slots.Any(s=>s.ID.StartsWith("soft_armor",StringComparison.OrdinalIgnoreCase)));
    }

    internal static bool LooseAmmo(Item item)=>item.CurrentAddress?.TryCast<GridItemAddress>()!=null &&
        item.TryCast<Ammo>()!=null && item.StackMaxSize>0;

    internal static JsonType.AirdropContainerData Build(DropPack pack,string? ammo)
    {
        var box=pack.RandomLoadout?new RandomAirCargo().Roll():Make("6223349b3136504a544d1608").Cast<CompoundItem>();
        var batch=new List<Item>();
        if(pack.UniformCount>0)
        {
            var grid=box.Grids[0];
            var pool=Catalog().Where(t=>!Mission(t) && t.ParentId?.ToString()!=CargoPlan.Insert).ToArray();
            var twitch=pool.Where(t=>CargoPlan.Twitch(t.ParentId?.ToString(),t._name??""))
                .Select(t=>t._id.ToString()).ToHashSet();
            var catalog=pool.Select(t=>t._id.ToString());
            int capacity=grid.GridWidth*grid.GridHeight, skipped=0, empty=0;
            int Place(string id)
            {
                Item item;
                try
                {
                    item=Factory.ItemTemplates[new MongoID(id)].TryCast<WeaponTemplate>()!=null
                        ?RandomAirCargo.Preset(id):Make(id);
                    if(!FitPlates(item)) return 0;
                    item.StackObjectsCount=item.TryCast<Ammo>()!=null?item.StackMaxSize:1;
                    if(item.TryCast<CompoundItem>() is {} parent && parent.GetAllItems().Any(i=>Mission(i.Template))) return 0;
                    if(item.Template.ParentId?.ToString()==CargoPlan.AmmoPack || item.TryCast<AmmoBox>()!=null)
                    {
                        if(item.TryCast<AmmoBox>() is not {Count:>0}) { empty++; return 0; }
                    }
                }
                catch(Exception e)
                {
                    if(++skipped<=3) TowerDefencePlugin.Logger.LogWarning($"[TD Air] Skip {id}: {e.Message}");
                    return 0;
                }
                var size=item.CalculateCellSize();
                if(size.X<=0 || size.Y<=0) return 0;
                var cell=grid.FindLocationForItem(item);
                if(cell==null || grid.Add(item,cell.LocationInGrid,false).Failed) return 0;
                return size.X*size.Y;
            }
            int count=CargoPlan.Fill(catalog,capacity,Random.Shared,Place,twitch);
            TowerDefencePlugin.Logger.LogInfo($"[TD Air] Full grid {capacity} cells, items={count}, empty packs skipped={empty}, unavailable={skipped}");
        }
        else if(!pack.RandomLoadout)
            foreach(var entry in pack.Items!)
                batch.AddRange(Stacks(entry.Id=="current_ammo"?ammo??throw new InvalidOperationException(L.T("Нужно оружие")):entry.Id,entry.Count));
        foreach(var item in batch)
            if(item.TryCast<Ammo>()!=null) item.StackObjectsCount=item.StackMaxSize;
        Pack(box.Grids[0],batch);
        foreach(var item in box.GetAllItems())
        {
            if(Mission(item.Template)) throw new InvalidDataException("Mission item in cargo "+item.StringTemplateId);
            if(LooseAmmo(item)) item.StackObjectsCount=item.StackMaxSize;
            item.SpawnedInSession=true;
        }
        var data=Factory.TreeToFlatItems(new Item[]{box});
        if(data.Length<2 || data[0]._id.ToString()!=box.Id) throw new InvalidDataException("Invalid manifest");
        return new JsonType.AirdropContainerData { Icon=pack.Icon,data=data };
    }
}
