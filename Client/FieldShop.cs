using EFT;
using EFT.InventoryLogic;
using Comfort.Common;
using UnityEngine;
using Job=Il2CppSystem.Threading.Tasks.Task;
using Il2CppInterop.Runtime;
using TMPro;
using Object=UnityEngine.Object;

namespace TowerDefence;

internal sealed partial class FieldShop(GameWorld world,ZoneData zone,WaveRun run,Action<Hire,Vector3> hire)
{
    internal bool Open;
    internal Vector3? BoxPoint=>crate.Storage==null?null:crate.Position+Vector3.up*.92f;
    int escortRow=-1;
    bool EscortSelected=>page==2 && index==escortRow;
    internal Vector3? Spot(Player p)=>Open && page==2 && !EscortSelected ? p.Position+Vector3.ProjectOnPlane(p.LookDirection,Vector3.up).normalized*distance+Vector3.up*.25f:null;
    internal bool Busy=>loading!=null || flight!=null;
    readonly SupplyCrate crate=new();
    readonly List<(string name,int price,Action buy)> rows=new();
    static readonly string[] tabs=["Снабжение","Патроны","Союзники","Аирдропы"];
    int page,index,price;
    float distance=3;
    GameObject? root;

    string status="";
    Job? loading;
    List<Item>? delivery;
    AirDelivery? flight;
    bool placed;
    readonly List<(int tier,int pen,int price60,string id,string name)> ammo=new();
    string? magazine;
    string magName="";
    readonly List<Magazine> choices=new();
    static readonly string[] sections=["Услуги","Медицина","Еда и вода","Гранаты"];
    bool rowsRussian;
    int section,capacity,choice;
    string? weaponId;
    int MagPrice(int row)=>CargoPlan.LoadedPrice(rows[row].price,capacity);
    bool loadedMode;
    static readonly Lazy<Dictionary<string,string>> russian=new(()=>ReadNames("ru"));
    static readonly Lazy<Dictionary<string,string>> english=new(()=>ReadNames("en"));
    static Dictionary<string,string> ReadNames(string language)
    {
        try
        {
            string file=Path.Combine(BepInEx.Paths.GameRootPath,"SPT_Runtime","SPT_Data","database","locales","global",language+".json");
            if(File.Exists(file)) return CargoPlan.ItemNames(file);
        }
        catch(Exception ex) { Log(language+".json: "+ex.Message); }
        return new();
    }
    internal static string DisplayName(ItemTemplate t,string fallback,bool forceRussian=false)
    {
        var id=t._id.ToString();
        if((forceRussian || L.Ru?russian:english).Value.TryGetValue(id,out string? localized)) return localized.Replace("<","‹").Replace(">","›");
        if(!forceRussian && !L.UseGameText) return fallback;
        foreach(string key in new[]{id+" Name",t.NameLocalizationKey,t.ShortNameLocalizationKey})
        {
            if(string.IsNullOrEmpty(key)) continue;
            try
            {
                string name=LocalizationExtensions.Localized(key,EStringCase.None);
                if(!string.IsNullOrWhiteSpace(name) && name!=key && name!=t._name && !name.Contains(t._id.ToString()) && !name.Contains('_'))
                    return name.Replace("<","‹").Replace(">","›");
            }
            catch(Exception) { }
        }
        return fallback;
    }
    static void Log(string s)=>TowerDefencePlugin.Logger.LogInfo("[TD Shop] "+s);
    internal void Close()
    {
        flight?.Release();
        if(ShopInput.Current==this) ShopInput.Current=null;
        if(root!=null) Object.Destroy(root);
        crate.Close();
    }
    internal bool Owns(GamePlayerOwner owner)=>world!=null && owner.Player!=null && owner.Player.Pointer==world.MainPlayer?.Pointer;
    internal bool TryOpenBox(GamePlayerOwner owner)
    {
        if(Busy || crate.Contents==null || crate.Storage==null || !InReach(owner.Player) ||
           owner.Player.HealthController?.IsAlive!=true || owner.Player.IsInventoryOpened || Cursor.visible) return false;
        owner.ShowInventoryScreenLoot(crate.Contents,(Il2CppSystem.Action)(Action)(()=>{}),false);
        return true;
    }
    bool InReach(Player p)
    {
        if(crate.Storage==null || Vector3.Distance(p.Position,crate.Position)>2.5f) return false;
        var start=p.Position+Vector3.up*1.25f;
        var end=crate.Position+Vector3.up*.83f;
        return !Physics.Linecast(start,end,LayersMaskController.HighPolyWithTerrainNoGrassMask|(1<<LayersMaskController.DoorLayer),QueryTriggerInteraction.Ignore);
    }
    internal void Hide()
    {
        Open=false;
        if(root!=null) root.SetActive(false);
    }
    internal void Report(string message)=>Message(message);
    void Message(string text) { status=text; Log(text); }
    void Error(Exception e)
    {
        status=e.Message=="No complete random loadout"?L.T("Не удалось собрать комплект оружия и брони"):
            Language.English.ContainsKey(e.Message) || Language.English.ContainsValue(e.Message) ? L.T(e.Message) : L.T("Заказ отменён. Подробности в логе");
        TowerDefencePlugin.Logger.LogWarning("[TD Shop] "+e);
    }
    static Weapon? Gun(Player p)=>p.HandsController?.Item?.TryCast<Weapon>() ??
        p.Profile.Inventory.Equipment.GetSlot(EquipmentSlot.FirstPrimaryWeapon)?.ContainedItem?.TryCast<Weapon>();

    void Ammunition(Player player,int step=0)
    {
        ammo.Clear();
        magazine=null;
        magName=L.T("Нет сменного магазина");
        capacity=0;
        if(Gun(player) is not {} gun) { choices.Clear(); return; }
        var mag=gun.GetCurrentMagazine();
        if(step==0 || weaponId!=gun.Id)
        {
            choices.Clear();
            choice=0;
            weaponId=gun.Id;
            if(page==1 && gun.GetMagazineSlot() is {} slot && !slot.Locked)
            {
                if(mag!=null && gun.ReloadMode is (Weapon.EReloadMode.ExternalMagazine or Weapon.EReloadMode.ExternalMagazineWithInternalReloadSupport))
                    choices.Add(mag);
                foreach(var id in slot.Filters.SelectMany(f=>f.Filter).Distinct())
                {
                    if(id.ToString()==mag?.StringTemplateId || !Items.Factory.ItemTemplates.TryGetValue(id,out var t) ||
                        t.TryCast<MagazineTemplate>() is not {} mt || mt.IsMagazineForStationaryWeapon ||
                        mt.ReloadMagType is not (Weapon.EReloadMode.ExternalMagazine or Weapon.EReloadMode.ExternalMagazineWithInternalReloadSupport)) continue;
                    try
                    {
                        var candidate=Items.Make(id.ToString()).Cast<Magazine>();
                        if(candidate.MaxCount is >0 and <=500 && slot.CheckCompatibility(candidate)) choices.Add(candidate);
                    }
                    catch(Exception ex) { Log("Magazine "+id+": "+ex.Message); }
                }
                choices.Sort((a,b)=>a.MaxCount.CompareTo(b.MaxCount));
                choice=Math.Max(0,choices.FindIndex(m=>m.StringTemplateId==mag?.StringTemplateId));
            }
        }
        if(choices.Count>0)
        {
            choice=(choice+step+choices.Count)%choices.Count;
            mag=choices[choice];
            magazine=mag.StringTemplateId;
            capacity=mag.MaxCount;
            magName=DisplayName(mag.Template,L.T("Сменный магазин"));
        }
        foreach(var a in Items.Catalog().Native<AmmoTemplate>())
        {
            if(a.PenetrationPower<0 || a.Damage<0 || !string.Equals(a.Caliber?.Replace("Caliber",""),gun.AmmoCaliber,StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var test=Items.Make(a._id.ToString());
                if(gun.Chambers.Length>0 && !gun.Chambers.Any(c=>c.CheckCompatibility(test))) continue;
                if(mag!=null && !mag.Cartridges.CheckCompatibility(test)) continue;
                int pen=a.PenetrationPower;
                ammo.Add((pen<=20?0:pen<=30?1:pen<=40?2:3,pen,CargoPlan.AmmoPrice(pen,a.Damage,a.InitialSpeed),a._id.ToString(),DisplayName(a,(L.Ru?$"Патрон {gun.AmmoCaliber} • пробитие {pen}":$"{gun.AmmoCaliber} round • penetration {pen}"))));
            }
            catch(Exception e) { Log(e.Message); }
        }
        ammo.Sort((a,b)=>b.pen.CompareTo(a.pen));
    }
    void Refresh(Player p,int step=0)
    {
        var previous=step!=0 && index<ammo.Count?ammo[index].id:null;
        rowsRussian=L.Ru;
        rows.Clear(); index=0;
        var cfg=CargoPlan.Read<Supplies>("Supplies.json");
        if(page==0)
        {
            if(section==0)
            {
                rows.Add((L.T("Открыть ящик рядом"),0,()=>{if(!InReach(p)) throw new InvalidOperationException(L.T("Подойдите к ящику"));crate.Open(p);Hide();}));
                rows.Add((L.T("Ремонт оружия"),100,()=>Repair(p,true)));
                rows.Add((L.T("Ремонт брони и плит"),100,()=>Repair(p,false)));
            }
            foreach(var item in cfg.Items.Where(i=>CargoPlan.Category(i.Id)==section))
                rows.Add((L.T(item.NameRu),item.Price,()=>Load(Items.Stacks(item.Id,1))));
        }
        else if(page==1)
        {
            Ammunition(p,step);
            if(step==0 || magazine==null) loadedMode=false;
            if(previous!=null) index=Math.Max(0,ammo.FindIndex(a=>a.id==previous));
            foreach(var a in ammo)
            {
                rows.Add((a.name,a.price60,()=>{
                    if(!loadedMode) { Load(Items.Stacks(a.id,60));return; }
                    if(magazine==null || Gun(p) is not {} current || current.Id!=weaponId)
                        throw new InvalidOperationException(L.T("Сменилось оружие. Откройте раздел ещё раз"));
                    var mag=Items.Make(magazine).Cast<Magazine>();
                    if(mag.MaxCount!=capacity || current.GetMagazineSlot()?.CheckCompatibility(mag)!=true)
                        throw new InvalidOperationException(L.T("Магазин больше не подходит к оружию"));
                    while(mag.Cartridges.Count<mag.MaxCount)
                    {
                        int before=mag.Cartridges.Count;
                        var round=Items.Make(a.id);
                        round.StackObjectsCount=1;
                        if(mag.Cartridges.Add(round,false).Failed || mag.Cartridges.Count<=before) throw new InvalidOperationException(L.T("Патрон не подходит"));
                    }
                    Load([mag]);
                }));
            }
            if(rows.Count==0) status=L.T("Нет подходящих патронов");
        }
        else if(page==2)
        {
            foreach(var file in new[]{"Light","Medium","Heavy"})
            {
                var type=CargoPlan.Defender(file);
                rows.Add(($"{L.T(type.NameRu)}    /    {L.T(type.Nickname)}",type.Price,()=>{
                    var dir=Vector3.ProjectOnPlane(p.LookDirection,Vector3.up).normalized;
                    var aim=p.Position+dir*distance;
                    if(!Physics.Raycast(aim+Vector3.up*1.15f,Vector3.down,out var hit,2.7f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore) ||
                        hit.normal.y<.85f || new ZoneFence(zone).Clearance(hit.point.x,hit.point.z)<.5 ||
                        Physics.Linecast(p.Position+Vector3.up*1.3f+dir*.6f,hit.point+Vector3.up*1.15f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                        throw new InvalidOperationException(L.T("Выберите свободное место внутри зоны"));
                    hire(type,hit.point+Vector3.up*.05f);
                    Message(L.T("Запрос наёмника отправлен"));
                }));
            }
            escortRow=rows.Count;
            var escort=CargoPlan.BlackDivision;
            rows.Add((escort.NameRu+L.T("    /    Сопровождение"),escort.Price,()=>{
                hire(escort,p.Position);
                Message(L.T("Запрошен боец Black Div."));
            }));
        }
        else
        {
            foreach(var pack in CargoPlan.Read<DropPack[]>("Airdrops.json"))
                rows.Add((L.T(pack.NameRu),pack.Price,()=>{
                    string? id=null;
                    if(pack.Items?.Any(e=>e.Id=="current_ammo")==true)
                    {
                        Ammunition(p);
                        id=ammo.Where(a=>a.pen<=60).OrderBy(a=>Array.IndexOf(new[]{2,1,0,3},a.tier)).FirstOrDefault().id;
                    }
                    var air=new AirDelivery();
                    air.Launch(world,zone,pack,id);
                    flight=air;
                    Message(L.T("Проверка загрузки самолёта"));
                }));
        }
    }

    void Repair(Player player,bool gun)
    {
        var jobs=new Dictionary<RepairableComponent,Item>();
        void Add(Item i,RepairableComponent? r) { if(r!=null && r.Durability<r.MaxDurability) jobs[r]=i; }
        if(gun)
        {
            if(Gun(player) is {} w) Add(w,w.Repairable);
        }
        else foreach(var slot in new[]{EquipmentSlot.ArmorVest,EquipmentSlot.TacticalVest})
        {
            var vest=player.Profile.Inventory.Equipment.GetSlot(slot)?.ContainedItem;
            if(vest==null) continue;
            Add(vest,vest.GetItemComponent<ArmorComponent>()?.Repairable);
            if(vest.TryCast<CompoundItem>() is {} c)
                foreach(var s in c.Slots)
                    if(s.ContainedItem is {} plate) Add(plate,plate.GetItemComponent<ArmorComponent>()?.Repairable);
        }
        if(jobs.Count==0) { Message(L.T("Нечего ремонтировать"));return; }
        if(!run.Bank.PaySupply(price)) return;
        foreach(var r in jobs.Keys) r.Durability=r.MaxDurability;
        foreach(var i in jobs.Values) i.RaiseRefreshEvent(true,false);
        Message(L.T("Ремонт выполнен"));
    }

    void Load(List<Item> items)
    {
        if(crate.Storage==null) throw new InvalidOperationException(L.T("Ящик недоступен"));
        var keys=new Il2CppSystem.Collections.Generic.List<ResourceKey>();
        foreach(var item in items)
            foreach(var part in item.GetAllItems())
                foreach(var key in new[]{part.Template.Prefab,part.Template.UsePrefab})
                    if(key!=null && !string.IsNullOrEmpty(key.path)) keys.Add(key);
        delivery=items;
        loading=Singleton<ObjectsFactory>.Instance.LoadBundlesAndCreatePools(
            ObjectsFactory.PoolsCategory.Raid,ObjectsFactory.AssemblyType.Local,
            keys.Cast<Il2CppSystem.Collections.Generic.ICollection<ResourceKey>>(),Diz.Jobs.JobYieldPriority.General,null,ObjectsFactory.DefaultCancellationToken);
        Message(L.T("Загрузка предметов"));
    }
    void Poll(Player player)
    {
        if(flight!=null && flight.Done)
        {
            var air=flight; flight=null;
            air.Release();
            if(air.Success) { air.VerifyLoot(); run.Bank.PaySupply(price); Message(L.T("Самолёт в пути")); }
            else { air.LogFailure(); Message(L.T("Сброс отменён, очки сохранены")); }
        }
        if(loading==null || !loading.IsCompleted) return;
        var job=loading; loading=null;
        if(job.IsFaulted || job.IsCanceled || player.IsInventoryOpened || run.Bank.Points<price)
            throw new InvalidOperationException(L.T("Заказ отменён, очки сохранены"));
        Items.Pack(crate.Storage!,delivery!);
        run.Bank.PaySupply(price);
        delivery=null;
        Message(L.T("Доставлено в ящик у места старта"));
    }
    float refresh;
    float orderTime;
    internal void Tick(Player player,bool allow,bool hiring)
    {
        try
        {
            if(!placed) { placed=true; ShopInput.Current=this; crate.Place(zone,world); }
            if(Busy && Time.unscaledTime-orderTime>90)
            {
                flight?.Release();
                flight=null;loading=null;delivery=null;
                Message(L.T("Истекло время заказа, очки сохранены"));
            }
            Poll(player);
            if(!allow || !run.ShopAvailable) { Hide();return; }
            bool buy=Input.GetKeyDown(KeyCode.Keypad5) || Input.GetKeyDown(KeyCode.KeypadEnter);
            if(!Open)
            {
                if(!buy && !Input.GetKeyDown(KeyCode.F6)) return;
                Open=true; status=""; Refresh(player); Draw();return;
            }
            if(rowsRussian!=L.Ru) { status=""; Refresh(player); Draw(); return; }
            if(Input.GetKeyDown(KeyCode.Keypad0) || Input.GetKeyDown(KeyCode.F6)) { Hide();return; }
            int tab=Input.GetKeyDown(KeyCode.Keypad4)?-1:Input.GetKeyDown(KeyCode.Keypad6)?1:0;
            int move=Input.GetKeyDown(KeyCode.Keypad8)?-1:Input.GetKeyDown(KeyCode.Keypad2)?1:0;
            int step=Input.GetKeyDown(KeyCode.LeftArrow)?-1:Input.GetKeyDown(KeyCode.RightArrow)?1:0;
            if(page==1 && magazine!=null)
            {
                if(Input.GetKeyDown(KeyCode.KeypadPlus)) { loadedMode=true; refresh=0; }
                if(Input.GetKeyDown(KeyCode.KeypadMinus)) { loadedMode=false; refresh=0; }
            }
            if(Cursor.visible && Input.mouseScrollDelta.y!=0) move=Input.mouseScrollDelta.y>0?-1:1;
            if(Cursor.visible && Input.GetMouseButtonDown(0))
            {
                int hit=Hit();
                if(hit==99) { Hide();return; }
                if(hit>=0 && hit<4) tab=hit-page;
                if(hit==90) buy=true;
                if(hit>=40 && hit<44 && page==0) step=hit-40-section;
                if(hit==50 || hit==51) step=hit==50?-1:1;
                if(hit>=10 && hit<40)
                {
                    int id=shownStart+hit%10;
                    if(id<rows.Count)
                    {
                        index=id; move=0; status=""; refresh=0;
                        if(hit>=20) { loadedMode=hit>=30; buy=true; }
                    }
                }
            }
            if(tab!=0) { page=(page+4+tab)%4;status="";Refresh(player); }
            else if(step!=0 && (page==0 || page==1 && choices.Count>1))
            {
                if(page==0) section=(section+step+sections.Length)%sections.Length;
                status=""; Refresh(player,page==1?step:0); refresh=0; buy=false;
            }
            if(move!=0 && rows.Count>0) { index=(index+rows.Count+move)%rows.Count; status=""; }
            if(page==2 && !EscortSelected) distance=Math.Clamp(distance+(Input.GetKeyDown(KeyCode.KeypadPlus)?.5f:Input.GetKeyDown(KeyCode.KeypadMinus)?-.5f:0),1.5f,10f);
            if(buy && rows.Count>0 && !Busy && !hiring)
            {
                price=page==1 && loadedMode ? MagPrice(index) : rows[index].price;
                if(price<0 || price>run.Bank.Points) Message(L.T("Недостаточно очков"));
                else { orderTime=Time.unscaledTime; rows[index].buy(); }
            }
            if(Open && (Time.unscaledTime>=refresh || buy || move!=0 || tab!=0)) { Draw();refresh=Time.unscaledTime+.25f; }
            if(Open) Highlight();
        }
        catch(Exception e) { Error(e); }
    }
}

