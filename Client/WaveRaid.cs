using EFT;
using EFT.Game.Spawning;
using UnityEngine;
using UnityEngine.AI;
using HarmonyLib;
using ProfileJob=Il2CppSystem.Threading.Tasks.Task<BotCreationData>;

namespace TowerDefence;

[HarmonyPatch]
internal static class WaveRaid
{
    internal static bool Installed;
    static Session? current;
    internal static WaveRun? ForWorld(GameWorld world) =>
        current is {} s && s.World.Pointer==world.Pointer ? s.run : null;
    static void Log(string message)=>TowerDefencePlugin.Logger.LogInfo("[TD Waves] "+message);
    internal static void Clear()
    {
        var old=current;
        current=null;
        RaidSquad.Active=null;
        old?.shop?.Close();
        old?.Hud.Close();
    }
    internal static void Arm(GameWorld world,string id,ZoneData zone,WavePlan.Mode mode)
    {
        Clear();
        if(!Installed) return;
        current=new Session(world,id,zone,mode);
        RaidSquad.Active=current.squad;
        Log($"Armed {mode.Id}, {zone.ZoneId}, {zone.EnemySpawns.Length} lanes");
    }
    [HarmonyPrefix,HarmonyPatch(typeof(GameWorld),nameof(GameWorld.Dispose))]
    static void End(GameWorld __instance)
    {
        if(current?.World.Pointer==__instance.Pointer) Clear();
    }
    [HarmonyPostfix,HarmonyPatch(typeof(LocalGame),nameof(LocalGame.LateUpdate))]
    static void Frame(LocalGame __instance)
    {
        if(current is not {} s) return;
        try { s.Tick(__instance,null,null); }
        catch(Exception ex) { TowerDefencePlugin.Logger.LogError("[TD Waves] Stopped: "+ex); Clear(); }
    }
    [HarmonyPrefix,HarmonyPatch(typeof(LocalGame),nameof(LocalGame.CreateBotByProfile))]
    static void Redirect(LocalGame __instance,GameWorld __0,Profile __1,ref Vector3 __2) =>
        RedirectBot(__instance.Pointer,__0,__1,ref __2);

    internal static void HostFrame(BaseLocalGame<EftGamePlayerOwner> game,BotsController? controller,Action exit,bool wait)
    {
        if(current is {} s && s.World.Pointer==game.GameWorld.Pointer) s.Tick(game,controller,exit,wait);
    }
    internal static void RedirectBot(IntPtr game,GameWorld __0,Profile __1,ref Vector3 __2)
    {
        if(current is not {} s) return;
        try
        {
            if(__0?.Pointer!=s.World.Pointer || game!=s.Game || __1==null || !s.sent.TryGetValue(__1.Id,out var ticket)) return;
            if(Vector3.Distance(__2,ticket.anchor)>1.5f) { Log("Unexpected factory position"); return; }
            __2=ticket.target;
            ticket.redirected=true;
            s.squad.FactoryHelmet(__1);
        }
        catch(Exception ex) { TowerDefencePlugin.Logger.LogError(ex); }
    }

    sealed class Session(GameWorld world,string playerId,ZoneData zone,WavePlan.Mode mode)
    {
        internal readonly GameWorld World=world;
        internal readonly WavePanel Hud=new();
        internal readonly RaidSquad squad=new(world,playerId,zone);
        internal FieldShop? shop;
        Hire? hiring;
        Vector3 post;
        bool victory;
        float nextWarning;
        void HireGuard(Hire type,Vector3 position)
        {
            if(!run.ShopAvailable || hiring!=null || type.Price<=0 || type.Price>run.Bank.Points) throw new InvalidOperationException(L.T("Наём недоступен"));
            if(type.Escort) position=squad.EscortSpawn();
            squad.CheckPost(position);
            post=position; hiring=type;
            paused=false; fault="";
            batch.Add(new Ticket(new WaveRun.Slot(new WavePlan.Group(type.Role,"Savage",1,null,null),0),post));
        }
        internal IntPtr Game;
        internal sealed class Ticket(WaveRun.Slot slot,Vector3 position)
        {
            internal readonly WaveRun.Slot slot=slot;
            internal readonly Vector3 target=position;
            internal Vector3 anchor;
            internal bool redirected;
            internal string? id,profileId;
            internal ProfileJob? job;
            internal BotCreationData? data;
            internal float started,retry;
            internal int attempts;
        }
        readonly List<Ticket> batch=new();
        internal readonly Dictionary<string,Ticket> sent=new();
        internal readonly WaveRun run=new(mode,zone.EnemySpawns.Length,TowerDefencePlugin.Economy!,playerId);
        readonly Dictionary<string,Player> bots=new();
        readonly List<(BotZone zone,ISpawnPoint point)> anchors=new();
        readonly System.Random random=new();
        float nextPoll,nextOrder,nextEscort,paidUntil;
        int reward;
        bool paused,exiting,startedGame;
        string fault="";
        static Vector3 Point(ZoneData.Vertex v)=>new(v.X,v.Y,v.Z);

        internal void Tick(BaseLocalGame<EftGamePlayerOwner> game,BotsController? controller,Action? exit,bool wait=false)
        {
            if(World==null) { Clear(); return; }
            if(Game!=IntPtr.Zero && game.Pointer!=Game) return;
            var player=World.MainPlayer;
            if(player==null || !player.IsYourPlayer || player.ProfileId!=playerId) { Hud.Hide(); return; }
            if(game.Status!=GameStatus.Started || player.HealthController==null || !player.HealthController.IsAlive)
            { shop?.Hide(); Hud.Hide(); return; }
            Game=game.Pointer;
            if(!startedGame)
            {
                startedGame=true;
                shop=new FieldShop(World,zone,run,HireGuard);
                Log("Ready for F10");
                try { Log("World clock: "+World.GameDateTime.Calculate().ToString()); if(game.GameTimer.SessionTime.HasValue) Log($"Session minutes={game.GameTimer.SessionTime.Value.TotalMinutes}"); } catch(Exception e) { Log(e.Message); }
            }
            float now=Time.time;
            bool hidden=player.IsInventoryOpened || Cursor.visible;
            bool tools=RaidTools.Visible || RaidTools.Toggle;
            bool blocked=RaidTools.Blocked(player);
            bool shopKey=Input.GetKeyDown(KeyCode.Keypad5) || Input.GetKeyDown(KeyCode.F6) || Input.GetKeyDown(KeyCode.KeypadEnter);
            if(now>=nextPoll || (run.Alive>0 && shopKey)) { nextPoll=now+.1f; Observe(now); }
            if(shopKey)
                Log($"Shop key: remaining={run.Remaining}, inventory={player.IsInventoryOpened}, menu={MainMenu.RaidMenuOpen}, cursor={Cursor.visible}, tools={tools}, blocked={blocked}");

            bool wasOpen=shop!.Open;
            shop.Tick(player,!blocked && !tools,hiring!=null);
            if(shop.Open!=wasOpen) Log($"Shop visible={shop.Open}, wave={run.Index}");
            bool press=!hidden && !tools && !shop.Open && Input.GetKeyDown(KeyCode.F10);
            if(!wait && !hidden && run.Won && !exiting && !shop.Open && Input.GetKeyDown(KeyCode.F11))
            {
                RaidTools.Reset();
                exiting=true;
                Log("Victory exit requested");
                if(exit!=null) exit(); else game.Cast<LocalGame>().Stop(playerId,ExitStatus.Survived,"TD_"+zone.ZoneId+"_Victory",0f);
                return;
            }
            if(exiting) return;
            if(paused && press)
            {
                paused=false; fault=""; press=false;
                foreach(var ticket in batch) { ticket.attempts=0; ticket.started=now; ticket.retry=0; }
            }
            if(!paused && hiring==null && !shop.Busy && run.Start(press,now,random))
            {
                shop.Hide();
                Log($"Wave {run.Index}/{mode.Waves.Length}, count={run.Total}");
                anchors.Clear();
                foreach(var slot in run.Pending)
                    batch.Add(new Ticket(slot,SpawnPoint(slot)));
            }
            if(batch.Count>0 && !paused)
            {
                try { Dispatch(controller??game.Cast<LocalGame>().BotsController,player,now); }
                catch(Exception e)
                {
                    paused=true; fault=L.T("Ошибка спавна");
                    TowerDefencePlugin.Logger.LogError("[TD Waves] Batch: "+e);
                }
            }
            if(run.Won && !victory)
            {
                victory=true;
                if(mode.Id=="very_hard" && run.Initial==1 && run.Index==5) SecretDifficultyProgress.Unlock(playerId);
            }
            if(player.IsInventoryOpened) Hud.Hide();
            else
            {
                Hud.Draw(run,now,fault,now<paidUntil?reward:0,squad.Guards,hiring!=null,wait);
                Hud.Overlay(World,game,run,bots,squad,shop,now,hidden && !shop.Open);
            }
        }

        void Observe(float now)
        {
            bool order=now>=nextOrder;
            if(order) nextOrder=now+1;
            foreach(var pair in bots.ToArray())
            {
                var bot=pair.Value;
                if(bot==null || (bot.HealthController!=null && !bot.HealthController.IsAlive))
                {
                    string? killer=bot==null || squad.RemovedByRecovery(pair.Key)?null:bot.LastAggressor?.ProfileId;
                    int amount=run.Death(pair.Key,killer,now,bot?.LastAggressor?.IsAI==false);
                    squad.Forget(pair.Key);
                    bots.Remove(pair.Key);
                    if(amount>0) { if(bot!=null) Hud.Popup(bot.Position,amount,now); reward=amount; paidUntil=now+1.5f; }
                    Log($"Death, reward={amount}, remaining={run.Remaining}");
                    continue;
                }
            }
            if(now>=nextEscort && squad.HasEscorts)
            {
                nextEscort=now+.4f;
                try { squad.Follow(now); }
                catch(Exception e) { if(now>nextWarning) { nextWarning=now+15; Log("Escort: "+e); } }
            }
            if(order)
            {
                squad.CheckHelmets(bots,now);
                try { squad.Orders(bots,now); }
                catch(Exception e) { if(now>nextWarning) { nextWarning=now+15; Log("Orders: "+e); } }
            }
        }

        Vector3 SpawnPoint(WaveRun.Slot slot)
        {
            var origin=Point(zone.EnemySpawns[slot.Lane]);
            if(zone.ZoneId=="dormitories" && NavMesh.SamplePosition(origin,out var ground,3,NavMesh.AllAreas))
                origin=ground.position;
            if(!batch.Any(t=>t.slot.Lane==slot.Lane)) return origin;
            for(int i=1;i<=64;i++)
            {
                float angle=i*2.39996f;
                var point=origin+new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle))*Mathf.Sqrt(i)*1.25f;
                if(NavMesh.SamplePosition(point,out var hit,1.3f,NavMesh.AllAreas) &&
                   Math.Abs(hit.position.y-origin.y)<1.6f &&
                   !NavMesh.Raycast(origin,hit.position,out _,NavMesh.AllAreas) &&
                   batch.All(t=>(t.target-hit.position).sqrMagnitude>1.44f)) return hit.position;
            }
            return origin;
        }

        void Retry(Ticket t,float now,string reason)
        {
            Log($"Retry {t.slot.Group.Role}: {reason}");
            if(t.id!=null) { sent.Remove(t.id); squad.Forget(t.id); }
            if(t.data!=null && !t.data.SpawnStopped) t.data.StopSpawn();
            if(t.id==null && t.profileId!=null) squad.Forget(t.profileId);
            t.job=null; t.data=null; t.id=null; t.profileId=null; t.redirected=false; t.retry=now+1;
            if(++t.attempts<4) return;
            if(hiring!=null)
            {
                hiring=null; batch.Remove(t);
                shop?.Report(L.T("Наём отменён, очки сохранены"));
                return;
            }
            paused=true; fault=L.T("Ошибка спавна");
        }

        void Dispatch(BotsController controller,Player player,float now)
        {
            var spawner=controller?.BotSpawner;
            if(spawner==null || spawner._botCreator==null) throw new InvalidOperationException("BotSpawner is not ready");
            // Start every request before waiting. Keep each profile bound to its own wave slot.
            foreach(var t in batch.ToArray())
            {
                if(t.id is {} id)
                {
                    var bot=World.GetEverExistedPlayerByProfileId(id);
                    if(bot!=null && (bot.AIData?.BotOwner!=null || bot.HealthController?.IsAlive==false))
                    {
                        if(hiring is {} type)
                        {
                            if(!run.Bank.Purchase(id,type.Price)) throw new InvalidOperationException("Hire payment failed");
                            hiring=null;
                            squad.Assign(bot,post,type);
                            shop?.Report(L.T("В строю: ")+L.T(type.Nickname));
                        }
                        else
                        {
                            if(!run.Register(id,t.slot)) throw new InvalidOperationException("Duplicate profile or slot");
                            bots.Add(id,bot);
                            Log($"Registered {t.slot.Group.Role}, lane={t.slot.Lane+1}, redirected={t.redirected}, pending={run.Waiting}, elapsed={now-t.started:F2}s");
                        }
                        sent.Remove(id); batch.Remove(t);
                    }
                    else if(bot==null && !t.redirected && t.data?.SpawnStopped==true) Retry(t,now,"cancelled before factory");
                    else if(now-t.started>45) { paused=true; fault=L.T("Ожидание бота"); }
                    continue;
                }
                if(t.data!=null || now<t.retry) continue;
                try
                {
                    var group=t.slot.Group;
                    var role=Enum.Parse<WildSpawnType>(group.Role,true);
                    if(t.job==null)
                    {
                        var parameters=new GetProfileDataParams(Enum.Parse<EPlayerSide>(group.Side,true),role,
                            Enum.Parse<BotDifficulty>(hiring?.Difficulty??mode.BotDifficulty,true),0f,new BotSpawnParams(),false);
                        t.started=now;
                        t.job=BotCreationData.Create(parameters.Cast<IGetProfileData>(),spawner._botCreator,1,spawner.Cast<ITokenGetter>());
                    }
                    if(!t.job.IsCompleted)
                    {
                        if(now-t.started>60) { paused=true; fault=L.T("Ожидание профиля"); }
                        continue;
                    }
                    if(t.job.IsCanceled || t.job.IsFaulted) throw new InvalidOperationException("Profile: "+t.job.Exception?.Message);
                    t.data=t.job.Result;
                    t.job=null;
                    var profile=t.data?.Profiles?.Count==1?t.data.Profiles[0]:null;
                    if(t.data==null || t.data.SpawnStopped || profile?.Info?.Settings==null ||
                        !run.CanUse(profile.Id) || batch.Any(other=>other!=t && other.profileId==profile.Id) ||
                        (role!=WildSpawnType.assault && profile.Info.Settings.Role!=role))
                        throw new InvalidOperationException("Unavailable profile for "+role);
                    if(hiring!=null) t.data=RaidSquad.Configure(t.data,hiring);
                    squad.PrepareHelmet(t.data.Profiles[0]);
                    t.profileId=profile.Id;
                }
                catch(Exception error) { Retry(t,now,error.Message); }
            }
            if(paused || batch.Count==0 || batch.Any(t=>t.data==null) || batch.All(t=>t.id!=null)) return;
            var ready=batch.Where(t=>t.id==null).ToArray();
            Log($"Dispatching {ready.Length} in frame {Time.frameCount}");
            foreach(var t in ready)
            {
                if(anchors.Count==0)
                {
                    var zones=spawner._allBotZones;
                    if(zones==null || zones.Length==0) throw new InvalidOperationException("Bot zones not loaded");
                    foreach(var z in zones)
                    {
                        if(z==null || z.SpawnPoints==null || (zone.ZoneId=="dormitories" && z.SnipeZone)) continue;
                        foreach(var p in z.SpawnPoints)
                            if(p!=null && !p.SpawnBlocked && (zone.ZoneId!="dormitories" || !p.IsSnipeZone) &&
                                Vector3.Distance(p.Position,player.Position)>=40 &&
                                !sent.Values.Any(other=>(other.anchor-p.Position).sqrMagnitude<9)) anchors.Add((z,p));
                    }
                }
                var available=anchors.Where(a=>!a.point.SpawnBlocked).ToArray();
                if(available.Length==0) { anchors.Clear(); Retry(t,now,"No free spawn anchor"); return; }
                var anchor=available.MinBy(a=>(a.point.Position-t.target).sqrMagnitude);
                t.anchor=anchor.point.Position;
                anchors.RemoveAll(a=>(a.point.Position-t.anchor).sqrMagnitude<9);
                var list=new Il2CppSystem.Collections.Generic.List<ISpawnPoint>();
                list.Add(anchor.point);
                t.id=t.profileId!;
                sent.Add(t.id,t);
                squad.Track(t.id,hiring!=null);
                t.started=now;
                try { spawner.TryToSpawnInZoneAndDelay(anchor.zone,t.data!,false,true,list,true); }
                catch(Exception e)
                {
                    if(!t.redirected && World.GetEverExistedPlayerByProfileId(t.id)==null) Retry(t,now,e.Message);
                    else Log("Factory already started: "+e.Message);
                }
            }
        }
    }
}
