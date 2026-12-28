using TowerDefence;
using Step=TowerDefence.EnemyRecovery.Action;
using V=System.Numerics.Vector3;
static void Check(bool ok, string name) { if (!ok) throw new Exception(name); }
var snapshots=new EnemyMarkers<int>();
Check(snapshots.Read("a",1,10)==10 && snapshots.Read("a",3.99f,11)==10 &&
    snapshots.Read("b",3.99f,15)==15 && snapshots.Read("a",4,12)==12,"3s world position");
snapshots.Forget("a");
Check(snapshots.Read("a",4.1f,13)==13,"no stale marker");
int twitchDraws=0;
CargoPlan.Fill(["regular","twitch"],110000,new Random(44),id=>{if(id=="twitch") twitchDraws++;return 1;},new HashSet<string>{"twitch"});
Check(twitchDraws is >9500 and <10500,"Twitch weight");
Console.WriteLine($"PASS 3s markers and Twitch weight {twitchDraws}/110000");
Check(HelmetRecovery.Decide(2,false,false,false,true,false)==HelmetRecovery.Action.Move,"own helmet moved");
Check(HelmetRecovery.Decide(2,false,false,false,false,true)==HelmetRecovery.Action.Attach,"detached helmet");
Check(HelmetRecovery.Decide(2,false,false,false,false,false)==HelmetRecovery.Action.Skip,"foreign or dropped helmet");
foreach(bool inGear in new[]{false,true})
{
    Check(HelmetRecovery.Decide(11,false,false,false,inGear,!inGear)==HelmetRecovery.Action.Skip,"late");
    Check(HelmetRecovery.Decide(2,true,false,false,inGear,!inGear)==HelmetRecovery.Action.Skip,"duplicate");
    Check(HelmetRecovery.Decide(2,false,true,false,inGear,!inGear)==HelmetRecovery.Action.Skip,"combat");
    Check(HelmetRecovery.Decide(2,false,false,true,inGear,!inGear)==HelmetRecovery.Action.Skip,"hit");
}
Console.WriteLine("PASS helmet recovery, ownership, combat, hit, timeout and duplicate prevention");
static void RecoveryChecks()
{
    var start=V.Zero;
    var target=new V(22,0,18);
    var state=new EnemyRecovery();
    Step Tick(float at,bool inside=false,bool busy=false,bool active=true)=>state.Tick(at,start,inside,false,active,busy);
    Check(Tick(0)==Step.None && Tick(29)==Step.None && Tick(30)==Step.Relocate,"outside timeout");
    Check(Tick(44)==Step.None && Tick(45)==Step.Relocate,"no safe point retries");
    state.Sent(45,target);
    Check(state.Tick(46,target+V.UnitY*4,true,false,true,false)==Step.None,"wrong floor");
    Check(state.Tick(47,target,true,false,true,false)==Step.Arrived,"arrival");
    Check(state.Tick(48,target+V.UnitY*3,true,false,true,false)==Step.None,"vertical movement ignored");
    Check(state.Tick(49,target+V.UnitX*2,true,false,true,false)==Step.Recovered,"horizontal progress");
    Check(state.Tick(108,target+V.UnitX*2,true,false,true,false)==Step.None,"inside grace");
    Check(state.Tick(109,target+V.UnitX*2,true,false,true,false)==Step.Relocate,"inside timeout");
    state.Sent(109,start);
    Check(Tick(110,true)==Step.Arrived && Tick(129,true)==Step.None,"wait after arrival");
    Check(Tick(130,true,true)==Step.None && Tick(149,true)==Step.None && Tick(150,true)==Step.Remove,"20s idle after combat");
    state.Removed=true;
    Check(Tick(300,true)==Step.None,"no duplicate removal");
    state=new();
    Tick(0);
    Check(Tick(30,false,true)==Step.None && Tick(34)==Step.None && Tick(35)==Step.Relocate,"5s after busy");
    state.Sent(35,target);
    Check(Tick(54)==Step.None && Tick(55)==Step.ArrivalFailed && Tick(56)==Step.Relocate,"retry failed arrival");
    state.Sent(56,target+V.UnitX*10);
    Check(Tick(76)==Step.ArrivalFailed && Tick(77)==Step.Remove,"bounded retries");
    state=new();
    for(int i=0;i<30;i++) Check(state.Tick(i,new V(i*3,0,0),false,true,true,false)==Step.None,"patrol");
    Check(state.Tick(30,new V(90,0,0),false,true,true,false)==Step.Relocate,"escaped while moving");
    state=new();
    Tick(0);
    Check(Tick(60,false,false,false)==Step.None && Tick(61)==Step.None,"inactive and reactivation");
    Console.WriteLine("PASS recovery, escaped patrol, grace, blocked return, confirmation, movement, cleanup");
}
RecoveryChecks();
var modes = WavePlan.Load().Difficulties;
var raiderExceptions=new HashSet<string>{
    "bossGluhar","bossKojaniy","bossBoar","followerBoar","bossBoarSniper","followerBoarClose1","followerBoarClose2",
    "bossKolontay","followerKolontaySecurity","followerKolontayAssault"
};
var configured=modes.SelectMany(m=>m.Waves).SelectMany(w=>w.Groups).Select(g=>g.Role).ToHashSet();
Check(raiderExceptions.IsSubsetOf(configured),"expected exceptions in wave config");
foreach(var role in configured.Concat(new[]{"blackDivision","followerGluharSnipe","unknown","sectantOni"}))
foreach(bool secret in new[]{false,true})
{
    bool expected=raiderExceptions.Contains(role) || (secret && (role=="sectantPriest" || role=="sectantWarrior"));
    Check(WavePlan.UseRaiderStrategy(true,role,secret)==expected,"strategy "+role);
    Check(!WavePlan.UseRaiderStrategy(false,role,secret),"allies and non-TD "+role);
}
Console.WriteLine($"PASS selective AI across {configured.Count} configured roles, 10 exceptions + 2 secret, allies excluded");
Check(modes.Length == 6 && modes.Sum(m => m.Waves.Length) == 26, "waves");
Check(modes.Single(m=>m.Id=="child").Waves.Select(w=>w.Groups.Sum(g=>g.Count)).SequenceEqual(new[]{4,8,12,16,20}),"child");
var rates = EconomySettings.Load(error=>throw new Exception(error));
var t = new RaidTreasury(rates);
Check(t.Points == 800 && !t.PaySupply(801) && t.PaySupply(800) && t.Points==0, "supply");
t.RefundDrop(800);
Check(t.Purchase("ally",100) && !t.Purchase("ally",100),"hire");
t.Observe("boss","bossBoar","ally",true,0);
Check(t.Confirm("boss").amount==100 && t.Confirm("boss").amount==0 && t.Points==800,"ally reward");
for(int i=1;i<=20;i++){
    t.Observe(i.ToString(),"assault","p",false,i);
    var k=t.Confirm(i.ToString());
    Check(k.count==i && k.amount==20 && k.bonus==(i switch {2=>100,5=>200,10=>500,20=>1000,_=>0}),"combo");
}
Check(t.Points==3000 && t.SecondsLeft("p",31)==0,"balance");
t.Observe("next","pmcUSEC","p",false,31);
Check(t.Confirm("next").count==1 && new RaidTreasury(rates).Points==800,"reset");
Console.WriteLine("PASS 6 modes, 26 waves, economy, streaks, new raid");
Check(Location.All.Length==6 && Location.All.Count(l=>l.Available)==1,"locations");
var assets=Path.Combine(AppContext.BaseDirectory,"Assets");
foreach(var map in Location.All.Where(l=>l.Available))
{
    Check(File.Exists(Path.Combine(assets,"Maps",map.Map)),map.Map);
    foreach(var z in map.Zones)
    {
        Check(z.X is >0 and <1 && z.Y is >0 and <1,z.Name);
        Check(File.Exists(Path.Combine(assets,"Maps",z.Plan)),z.Plan);
        Check(File.Exists(Path.Combine(assets,"Zones",z.Config)),z.Config);
    }
}
Console.WriteLine("PASS location catalog, markers, maps and zone files");
var customs=Location.All.Single(l=>l.Map=="Customs.jpg");
var points=customs.Zones.Select(ZoneData.Load).ToDictionary(d=>d.ZoneId,d=>d.PlayerSpawn);
Check(points["hangar"]==new ZoneData.Spawn(-187.52f,.94f,-113.319f,183.464f),"hangar spawn");
Check(points["dormitories"]==new ZoneData.Spawn(192.62f,5.832f,177.234f,186.712f),"dorm spawn");
Console.WriteLine("PASS both Customs spawn positions and yaw");
foreach(var zone in customs.Zones.Select(ZoneData.Load))
{
    var fence=new ZoneFence(zone);
    var start=zone.PlayerSpawn;
    void Attempt(float dx,float dz)
    {
        float f=fence.Allowed(start.X,start.Z,dx,dz);
        Check(f>=0 && f<1,"crossing blocked");
        float x=start.X+dx*f, z=start.Z+dz*f;
        Check(Math.Abs(fence.Clearance(x,z)-.15)<.001,"inside margin");
        Check(fence.Allowed(x,z,dx,dz)<.0001,"repeat blocked");
        Check(fence.Allowed(x,z,start.X-x,start.Z-z)==1,"inward movement");
        Check(fence.Clearance(start.X+dx,start.Z+dz)<0,"outside detected");
    }
    foreach(var v in zone.Boundary.Points) Attempt(2*(v.X-start.X),2*(v.Z-start.Z));
    for(int i=0;i<360;i++)
    {
        double angle=i*Math.PI/180;
        Attempt((float)Math.Cos(angle)*300,(float)Math.Sin(angle)*300);
    }
    Check(fence.Allowed(start.X,start.Z,.2f,.2f)==1,"normal step");
    Check(fence.Allowed(start.X,start.Z,0,0)==1,"stationary");
    Console.WriteLine($"PASS {zone.ZoneId}: {zone.Boundary.Points.Length} corners and 360 directions");
}
Check(WallShape.Alpha(10)==0 && WallShape.Alpha(12)==0 && WallShape.Alpha(2)==.24f &&
      WallShape.Alpha(0)==.24f && WallShape.Alpha(6)==.12f,"fade limits");
for(int i=1;i<=110;i++) Check(WallShape.Alpha(i/10f)<=WallShape.Alpha((i-1)/10f),"fade");
foreach(var data in customs.Zones.Select(ZoneData.Load))
{
    var pts=data.Boundary.Points;
    var (verts,indices)=WallShape.Build(pts);
    Check(indices.Length==(verts.Length/3-pts.Length)*12 && indices.All(i=>i>=0 && i<verts.Length),"mesh indices");
    int n=0;
    for(int i=0;i<pts.Length;i++)
    {
        var a=pts[i]; var b=pts[(i+1)%pts.Length];
        Check(Math.Abs(verts[n+2].Y-a.Y-4)<.001 && Math.Abs(verts[n].Y-a.Y+1.5)<.001,"height");
        do {
            Check(System.Numerics.Vector3.Distance(verts[n],verts[n+3])<=2.001,"segment");
            n+=3;
        } while(verts[n].X!=b.X || verts[n].Z!=b.Z);
        n+=3;
    }
    Check(n==verts.Length,"closed mesh");
    Console.WriteLine($"PASS {data.ZoneId} red wall: {verts.Length} vertices, {indices.Length/3} triangles, fade");
}
int simulated=0;
foreach(var zone in customs.Zones.Select(ZoneData.Load))
foreach(var mode in modes)
{
    var run=new WaveRun(mode,zone.EnemySpawns.Length,rates,"user");
    var rng=new Random(42);
    float now=0;
    Check(!run.Start(false,now,rng),"first wave must be manual");
    for(int w=0;w<mode.Waves.Length;w++)
    {
        Check(!run.Start(false,now+86400,rng),"no automatic wave after a full day");
        Check(run.Start(true,now,rng),"manual");
        Check(!run.Start(true,now,rng),"prevent overlap");
        Check(!run.ShopAvailable,"no shopping during a wave");
        var groups=mode.Waves[w].Groups;
        Check(run.Total>=groups.Sum(g=>g.Count) && run.Total<=groups.Sum(g=>g.MaxCount??g.Count),"wave size");
        var ids=new List<string>();
        var squads=new Dictionary<string,int>();
        var lanes=new HashSet<int>();
        while(run.Waiting>0)
        {
            var slot=run.Next;
            Check(slot.Lane>=0 && slot.Lane<zone.EnemySpawns.Length,"lane");
            lanes.Add(slot.Lane);
            if(slot.Group.Squad is string squad)
                Check(squads.TryAdd(squad,slot.Lane) || squads[squad]==slot.Lane,"squad");
            var id=$"{w}/{run.Waiting}";
            Check(run.Register(id) && !run.Register(id),"duplicate profile");
            ids.Add(id);
        }
        if(mode.Id=="child" && w==0) Check(lanes.Count==zone.EnemySpawns.Length,"first wave lanes");
        Check(run.Alive==run.Total && !run.Start(true,now,rng),"no start with living bots");
        int before=run.Bank.Points;
        Check(run.Death("unrelated","user",now)==0 && run.Alive==ids.Count,"unrelated death");
        foreach(var id in ids)
        {
            now+=1;
            Check(run.Death(id,"user",now)>0 && run.Death(id,"user",now)==0,"single payment");
        }
        if(mode.Id=="child" && w==0) Check(run.Bank.Points-before==180,"4 scavs and x2");
        Check(run.Remaining==0 && run.Won==(w==mode.Waves.Length-1),"completion");
        Check(run.ShopAvailable,"shop after every wave");
        if(run.Won) Check(run.Bank.PaySupply(1) && run.Won,"shop purchase after victory");
        simulated++;
    }
    Check(!run.Start(true,now,rng),"no wave after victory");
}
Console.WriteLine($"PASS {simulated} simulated waves, lanes, squads, F10, unlimited breaks, rewards and victory");
var mixed=new WavePlan.Mode("test","test","normal",[
    new WavePlan.Wave([new("assault","Savage",2,null,null),new("bossKilla","Savage",1,null,null)],true),
    new WavePlan.Wave([new("pmcBot","Savage",1,null,null)],true)]);
var parallel=new WaveRun(mixed,1,rates,"user");
Check(parallel.Start(true,0,new Random(1)),"batch");
var pending=parallel.Pending.ToArray();
var boss=pending.Single(s=>s.Group.Role=="bossKilla");
var scavs=pending.Where(s=>s!=boss).ToArray();
Check(parallel.Register("boss",boss) && parallel.Register("second",scavs[1]) &&
    !parallel.Register("duplicate",scavs[1]) && parallel.Register("first",scavs[0]),"out-of-order registration");
Check(parallel.Death("boss","user",1)==200 && parallel.Death("first","user",20)==20 &&
    parallel.Death("second","user",40)==20 && parallel.Remaining==0 && !parallel.Won,"intermission");
Check(!parallel.Start(false,41,new Random(2)) && parallel.Start(true,42,new Random(3)),"next batch");
Console.WriteLine("PASS out-of-order batch, duplicate slots, original rewards and first intermission");
int selections=0;
foreach(var mode in modes)
{
    for(int number=1;number<=mode.Waves.Length;number++)
    {
        var test=new WaveRun(mode,4,rates,"user");
        Check(test.Initial==1 && !test.ChooseInitial(0) && !test.ChooseInitial(mode.Waves.Length+1),"initial bounds");
        Check(test.ChooseInitial(number) && test.Index==0 && test.Initial==number,"set first wave");
        Check(!test.Start(false,500,new Random(3)) && test.Start(true,501,new Random(3)),"initial waits for F10");
        Check(test.Index==number && !test.ChooseInitial(1) && test.Bank.Points==800,"selection locked");
        int count=test.Total;
        for(int i=0;i<count;i++)
        {
            string id="dev"+i;
            Check(test.Register(id),"dev spawn");
            test.Death(id,null,502);
        }
        Check(!test.ChooseInitial(1) && test.Won==(number==mode.Waves.Length),"victory after chosen last wave");
        if(!test.Won) Check(test.Start(true,503,new Random(4)) && test.Index==number+1,"next after override");
        selections++;
    }
}
Console.WriteLine($"PASS {selections} starting waves, selection lock, manual start, victory and new session");
var packs=CargoPlan.Read<DropPack[]>("Airdrops.json");
Check(packs.Length==4 && packs.All(p=>p.Price>0) && packs.Count(p=>p.RandomLoadout)==1 && packs.Count(p=>p.UniformCount>0)==1,"airdrop variants");
var roll=packs.Single(p=>p.UniformCount>0);
Check(roll.UniformCount>0 && !roll.RandomLoadout && roll.Items==null,"uniform cargo");
var supplies=CargoPlan.Read<Supplies>("Supplies.json");
foreach(var (pen,dmg,speed,expected) in new[]{
    (49,50,900,157),(50,50,900,240),(53,42,1013,251),(54,58,295,208),
    (61,50,900,289),(17,65,303,51),(28,71,290,78),(28,56,890,95),
    (44,49,945,141),(50,50,342,192),(50,50,343,240),(50,50,0,240)})
    Check(CargoPlan.AmmoPrice(pen,dmg,speed)==expected,"ammo formula "+pen+" / "+speed);
Check(CargoPlan.LoadedPrice(CargoPlan.AmmoPrice(53,42,1013),30)==145,"M995 full mag");
Console.WriteLine("PASS ammo price thresholds, subsonic stacking, M995, 61 penetration");
Check(WavePlan.RaidMinutes==120,"2 hour TD session");
foreach(var (count,fee) in new[]{(1,20),(30,20),(31,40),(60,40),(61,60),(100,60),(120,60)})
{
    foreach(int price in new[]{50,100,200,300})
        Check(CargoPlan.LoadedPrice(price,count)==(int)Math.Floor(price*count/60m)+fee,"magazine price "+count);
}
Check(CargoPlan.LoadedPrice(50,30)==45 && CargoPlan.LoadedPrice(200,60)==240 &&
    CargoPlan.LoadedPrice(100,100)==226,"loaded mag totals");
var categoryCounts=supplies.Items.GroupBy(i=>CargoPlan.Category(i.Id)).OrderBy(g=>g.Key).Select(g=>g.Count());
Check(categoryCounts.SequenceEqual(new[]{16,2,5}),"supply categories");
Console.WriteLine("PASS 120 minutes, 28 magazine price cases, 16 medical, 2 provisions, 5 grenades");
Check(supplies.Items.Length==23 && supplies.Items.All(i=>i.Price>0 && !string.IsNullOrEmpty(i.NameRu)),"store");
foreach(var file in new[]{"Heavy","Light","Medium"})
{
    var model=CargoPlan.Defender(file);
    var baseline=CargoPlan.Read<Hire>($"Bots/Defenders/{file}.json");
    Check(model.Heavy==(file=="Heavy") && model.HealthMultiplier==baseline.HealthMultiplier*(file=="Heavy"?2:1)
        && model.Price==baseline.Price,"heavy-only HP multiplier");
    Check(model.Price>0 && model.HealthMultiplier>0 && model.Equipment.Count>0 && model.Clothing.Count>0,"defenders");
}
Check(Language.Russian("ru") && Language.Russian("RU-ru") && !Language.Russian("de") && !Language.Russian("en"),"EFT language");
var labels=Location.All.Select(x=>x.Name).Concat(Location.All.SelectMany(x=>x.Zones).Select(x=>x.Name))
    .Concat(modes.Select(x=>x.Name))
    .Concat(modes.SelectMany(x=>x.Waves).SelectMany(x=>x.Groups).Select(x=>x.Squad??""))
    .Concat(supplies.Items.Select(x=>x.NameRu)).Concat(packs.Select(x=>x.NameRu))
    .Concat(new[]{"Light","Medium","Heavy"}.SelectMany(x=>new[]{CargoPlan.Defender(x).NameRu,CargoPlan.Defender(x).Nickname}));
foreach(var value in labels.Concat(Language.English.Keys))
    Check(Language.Translate(value,true)==value && !Language.Translate(value,false).Any(c=>c>=0x400 && c<=0x4FF),"translation "+value);
Console.WriteLine($"PASS ru/en, English fallback, {Language.English.Count} UI entries, maps, waves, shop and allies");
var movement=new EscortMotion();
Check(movement.Update(0,false,16,false,10,false)==EscortMotion.Command.Route,"start escort");
movement.Started();
for(int i=1;i<=10;i++)
    Check(movement.Update(i*.4f,false,12,false,.5f,true)==EscortMotion.Command.None,"no duplicate route");
Check(movement.Update(4.4f,false,8,true,.5f,true)==EscortMotion.Command.Hold,"arrived once");
for(int i=12;i<30;i++)
    Check(movement.Update(i*.4f,false,8,true,1,true)==EscortMotion.Command.None,"no repeated stops");
Check(movement.Update(12,false,12,false,4,true)==EscortMotion.Command.Route,"catch up");
movement.Started();
Check(movement.Update(12.4f,true,19,false,7,true)==EscortMotion.Command.Combat && !movement.Routing,"yield to combat");
Check(movement.Update(18,true,25,false,10,false)==EscortMotion.Command.Combat &&
    movement.Update(19,false,25,false,10,false)==EscortMotion.Command.None &&
    movement.Update(20,false,25,false,10,false)==EscortMotion.Command.Route,"resume after combat");
Console.WriteLine("PASS escort route stability, single stop, combat priority and resume");
var escort=CargoPlan.BlackDivision;
Check(escort.Escort && !escort.Heavy && escort.Price==800 && escort.Role=="blackDivision","Black Division hire");
Check(new[]{"Light","Medium","Heavy"}.All(x=>!CargoPlan.Defender(x).Escort),"stationary guards");
Check(!CargoPlan.InEscortRange(4.99f) && CargoPlan.InEscortRange(5) && CargoPlan.InEscortRange(7.5f)
    && CargoPlan.InEscortRange(10) && !CargoPlan.InEscortRange(10.01f),"escort boundaries");
var escortRun=new WaveRun(modes[0],4,rates,"user");
Check(escortRun.Bank.Purchase("escort",escort.Price) && escortRun.Bank.Points==0 &&
    !escortRun.Bank.Purchase("other",escort.Price),"escort cost and insufficient balance");
Check(escortRun.Start(true,0,new Random(1)) && escortRun.Register("target") &&
    escortRun.Death("target","escort",1)==10 && escortRun.Bank.Points==10,"escort kill payout");
Console.WriteLine("PASS Black Div. 800 points, escort boundaries 5-10, ally reward, fixed guards");
var party=new WaveRun(modes[0],4,rates,"host");
int startingPoints=party.Bank.Points;
Check(party.Start(true,0,new Random(1)) && party.Register("foe") && party.Death("foe","guest",1,true)==20 &&
    party.Death("foe","guest",1,true)==0 && party.Bank.Points==startingPoints+20,"guest reward once");
Console.WriteLine("PASS guest reward in team treasury");
var cleanup=new WaveRun(modes[0],4,rates,"user");
Check(cleanup.Start(true,0,new Random(3)),"cleanup start");
int untouched=cleanup.Bank.Points;
while(cleanup.Waiting>0)
{
    var id="stuck"+cleanup.Waiting;
    Check(cleanup.Register(id) && cleanup.Death(id,null,20)==0,"cleanup death");
}
Check(cleanup.Remaining==0 && cleanup.Bank.Points==untouched && cleanup.Combo==0 && cleanup.Start(true,21,new Random(1)),"no reward and next wave");
Console.WriteLine("PASS cleanup ends wave without points or streak");
var teamRun=new WaveRun(modes[0],4,rates,"user");
Check(teamRun.Bank.Purchase("hire",150) && teamRun.Start(true,0,new Random(1)),"hire");
Check(teamRun.Register("enemy") && teamRun.Death("enemy","hire",3)==10 && teamRun.Combo==0,"half reward for ally");
Check(teamRun.Register("enemy2") && teamRun.Death("enemy2","third",4)==0,"no reward for stranger");
Check(teamRun.Bank.Points==660 && teamRun.Remaining==2,"team treasury");
Console.WriteLine("PASS 4 drops, 23 supplies, 3 defenders, ally kill and treasury");
if(args.Length>0)
{
    var botPath=Path.Combine(Path.GetDirectoryName(args[0])!,"..","bots","types",escort.Role.ToLowerInvariant()+".json");
    if(File.Exists(botPath))
    {
        using var native=System.Text.Json.JsonDocument.Parse(File.ReadAllText(botPath));
        var bot=native.RootElement;
        Check(bot.GetProperty("difficulty").TryGetProperty(escort.Difficulty,out _) &&
            bot.GetProperty("inventory").GetProperty("equipment").GetProperty("FirstPrimaryWeapon").EnumerateObject().Any(),"escort profile");
        Console.WriteLine("PASS native blackDivision profile, difficulty and weapon pool");
    }
    using var doc=System.Text.Json.JsonDocument.Parse(File.ReadAllText(args[0]));
    System.Text.Json.JsonElement Props(string id)=>doc.RootElement.GetProperty(id).GetProperty("_props");
    System.Text.Json.JsonElement Filter(string id,string slot)=>Props(id).GetProperty("Slots").EnumerateArray()
        .Single(x=>x.GetProperty("_name").GetString()==slot).GetProperty("_props").GetProperty("filters")[0];
    if(File.Exists(botPath))
    {
        using var nativeKit=System.Text.Json.JsonDocument.Parse(File.ReadAllText(botPath));
        var helmets=nativeKit.RootElement.GetProperty("inventory").GetProperty("equipment").GetProperty("Headwear").EnumerateObject().ToArray();
        foreach(var helmet in helmets)
        {
            var armorSlots=Props(helmet.Name).GetProperty("Slots").EnumerateArray().Where(x=>x.GetProperty("_name").GetString()!.StartsWith("helmet_",StringComparison.OrdinalIgnoreCase)).ToArray();
            Check(armorSlots.Length>=2,"helmet slots");
            foreach(var slot in armorSlots)
            {
                var filter=slot.GetProperty("_props").GetProperty("filters")[0];
                var plate=filter.GetProperty("Plate").GetString()!;
                Check(filter.GetProperty("Filter").EnumerateArray().Any(v=>v.GetString()==plate)
                    && int.Parse(Props(plate).GetProperty("armorClass").ToString())>0,"helmet insert");
            }
        }
        Console.WriteLine($"PASS {helmets.Length} Black Division helmets, insert compatibility");
    }
    foreach(var vest in CargoPlan.HeavyArmor)
    foreach(var slot in CargoPlan.PlateSlots)
    {
        var filter=Filter(vest,slot);
        var plate=filter.GetProperty("Plate").GetString()!;
        Check(filter.GetProperty("Filter").EnumerateArray().Any(v=>v.GetString()==plate)
            && int.Parse(Props(plate).GetProperty("armorClass").ToString())>=5,"heavy "+vest+" "+slot);
    }
    foreach(var (helmet,visor) in CargoPlan.HeavyHelmets)
    {
        Check(Filter(helmet,"mod_equipment").GetProperty("Filter").EnumerateArray().Any(v=>v.GetString()==visor)
            && Props(visor).GetProperty("HasHinge").GetBoolean() && int.Parse(Props(visor).GetProperty("armorClass").ToString())>=5,
            "heavy visor "+helmet);
    }
    Check(doc.RootElement.GetProperty(CargoPlan.HeavyRig).GetProperty("_parent").GetString()==CargoPlan.Rig,"heavy unarmored rig");
    Console.WriteLine("PASS heavy HP x2 only, 8 class 5+ plates, 3 compatible armored visors, fallback rig");
    var catalog=doc.RootElement.EnumerateObject().Where(e=>e.Value.GetProperty("_type").GetString()=="Item")
        .Select(e=>e.Value.GetProperty("_id").GetString()!).ToArray();
    var names=catalog.ToHashSet();
    int missionCount=0,twitchCount=0;
    foreach(var tpl in doc.RootElement.EnumerateObject().Select(e=>e.Value).Where(t=>t.GetProperty("_type").GetString()=="Item"))
    {
        var parent=tpl.GetProperty("_parent").GetString();
        var internalName=tpl.GetProperty("_name").GetString()!;
        bool quest=tpl.GetProperty("_props").TryGetProperty("QuestItem",out var flag) && flag.ValueKind==System.Text.Json.JsonValueKind.True;
        if(CargoPlan.Mission(parent,internalName,quest)) missionCount++;
        if(CargoPlan.Twitch(parent,internalName)) twitchCount++;
    }
    Check(missionCount>0 && twitchCount>0,"filtered database");
    Console.WriteLine($"PASS mission exclusions {missionCount}, weighted Twitch cases {twitchCount}");
    Check(catalog.Length==names.Count && catalog.Length>1000,"database");
    foreach(var id in supplies.Items.Select(i=>i.Id).Concat(packs.SelectMany(p=>p.Items??[]).Select(e=>e.Id))
        .Concat(new[]{"6223349b3136504a544d1608","5d6fd45b86f774317075ed43"}))
        Check(id=="current_ammo" || names.Contains(id),"unknown template "+id);
    var groups=doc.RootElement.EnumerateObject().Where(e=>names.Contains(e.Name))
        .ToLookup(e=>e.Value.GetProperty("_parent").GetString(),e=>e.Name);
    foreach(var parent in new[]{CargoPlan.Rig,CargoPlan.Head,CargoPlan.Armor,CargoPlan.Bag,CargoPlan.Kit,CargoPlan.Treatment,CargoPlan.Injector})
        Check(groups[parent].Any(),"empty equipment category "+parent);
    var ruPath=Path.Combine(Path.GetDirectoryName(args[0])!,"..","locales","global","ru.json");
    if(File.Exists(ruPath))
    {
        var ru=CargoPlan.ItemNames(ruPath);
        var en=CargoPlan.ItemNames(Path.Combine(Path.GetDirectoryName(ruPath)!,"en.json"));
        foreach(var parent in new[]{"5485a8684bdc2da71d8b4567","5448bc234bdc2d3c308b4569"})
        {
            var ids=groups[parent].ToArray();
            Check(ids.All(en.ContainsKey),"missing EN name");
            Console.WriteLine($"PASS en {ids.Length}, {en[ids[0]]}");
        }
        var inserts=groups[CargoPlan.Insert].Where(id=>ru.TryGetValue(id,out var name) && CargoPlan.IsAramid(name)).ToHashSet();
        Check(inserts.Count>0 && inserts.Count<groups[CargoPlan.Insert].Count(),"selective aramid filter");
        Check(ru.Any(p=>p.Value=="Арамидная ткань" && !inserts.Contains(p.Key)) &&
            groups[CargoPlan.Head].Any(id=>ru.TryGetValue(id,out var n) && CargoPlan.IsAramid(n) && !inserts.Contains(id)),"keep cloth and helmets");
        Console.WriteLine($"PASS excluded {inserts.Count} aramid inserts, kept cloth and helmets, ammo packs checked at runtime");
        foreach(var parent in new[]{"5485a8684bdc2da71d8b4567","5448bc234bdc2d3c308b4569"})
        {
            var ids=groups[parent].ToArray();
            int found=ids.Count(ru.ContainsKey);
            Check(found>0,"no item names for "+parent);
            Console.WriteLine($"PASS ru {found}/{ids.Length}, {ru[ids.First(ru.ContainsKey)]}");
        }
    }
    Console.WriteLine($"PASS gear categories, rigs={groups[CargoPlan.Rig].Count()}, helmets={groups[CargoPlan.Head].Count()}");
    var tickets=new AllTickets(names.Count);
    var seen=new HashSet<string>();
    CargoPlan.Fill(catalog.Append(catalog[0]),catalog.Length,tickets,id=>{Check(seen.Add(id),"duplicate ticket");return 1;});
    Check(seen.SetEquals(names),"missing template");
    Check(CargoPlan.Fill(["only"],120,new Random(1),_=>1)==120,"repeat draws");
    for(int seed=0;seed<1000;seed++)
    {
        int left=120;
        CargoPlan.Fill(["large","medium","small","empty","blocked"],120,new Random(seed),id=>{
            int size=id switch {"large"=>28,"medium"=>6,"small"=>1,_=>0};
            if(size>left) return 0;
            left-=size;
            return size;
        });
        Check(left==0,"partial crate");
    }
    bool rejected=false;
    try { CargoPlan.Fill(["invalid"],120,new Random(0),_=>0); }
    catch(InvalidDataException) { rejected=true; }
    Check(rejected,"empty pool terminates");
    Console.WriteLine("PASS 1000 simulated full crates of 120 cells, rejected unavailable items");
    Console.WriteLine($"PASS {names.Count} distinct template IDs, exactly one index per template, all configured items found");
}

sealed class AllTickets(int limit):Random
{
    int next;
    public override int Next(int maxValue)=>maxValue==limit?next++:throw new Exception("inconsistent ticket count");
}
