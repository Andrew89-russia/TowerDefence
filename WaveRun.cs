namespace TowerDefence;

internal sealed class WaveRun(WavePlan.Mode mode,int lanes,EconomySettings rates,string player)
{
    internal record Slot(WavePlan.Group Group,int Lane);
    internal readonly RaidTreasury Bank=new(rates);
    internal readonly WavePlan.Mode Mode=mode;
    readonly HashSet<string> used=new();
    readonly Dictionary<string,string> living=new();
    readonly List<Slot> queue=new();
    internal IReadOnlyList<Slot> Pending=>queue;
    internal int Index {get;private set;}
    internal int Initial {get;private set;}=1;
    internal bool ChooseInitial(int number)
    {
        if(Index!=0 || number<1 || number>Mode.Waves.Length) return false;
        Initial=number;
        return true;
    }
    internal int Total {get;private set;}
    internal int Waiting=>queue.Count;
    internal int Alive=>living.Count;
    internal int Remaining=>Waiting+Alive;
    internal bool ShopAvailable=>Remaining==0;
    internal bool Won=>Index==Mode.Waves.Length && Remaining==0;
    internal int Combo {get;private set;}
    internal float ComboLeft(float now)=>Bank.SecondsLeft(player,now);
    internal Slot Next=>queue[0];
    internal bool CanUse(string id)=>!string.IsNullOrEmpty(id) && !used.Contains(id);

    internal bool Start(bool manual,float now,Random rng)
    {
        if(Won || Remaining!=0 || !manual) return false;
        if(Index==0) Index=Initial-1;
        var wave=Mode.Waves[Index];
        var groups=wave.Groups.Select(g=>(group:g,n:rng.Next(g.Count,(g.MaxCount??g.Count)+1))).ToArray();
        var rows=Enumerable.Range(0,lanes).Select(_=>new Queue<Slot>()).ToArray();
        if(groups.All(g=>!string.IsNullOrEmpty(g.group.Squad)))
        {
            foreach(var squad in groups.GroupBy(g=>g.group.Squad).OrderByDescending(s=>s.Sum(g=>g.n)))
            {
                int lane=Enumerable.Range(0,lanes).MinBy(i=>rows[i].Count);
                foreach(var g in squad)
                    for(int i=0;i<g.n;i++) rows[lane].Enqueue(new(g.group,lane));
            }
        }
        else
        {
            int n=0,total=groups.Sum(g=>g.n);
            for(int i=0;i<groups.Max(g=>g.n);i++)
                foreach(var g in groups.Where(g=>g.n>i))
                {
                    int lane=wave.SpreadSpawns ? n%lanes : n*lanes/total;
                    rows[lane].Enqueue(new(g.group,lane));
                    n++;
                }
        }
        while(rows.Any(r=>r.Count>0))
            foreach(var row in rows) if(row.TryDequeue(out var slot)) queue.Add(slot);
        Total=Waiting;
        Index++;
        Bank.BeginWave();
        return true;
    }

    internal bool Register(string id,Slot? slot=null)
    {
        if(Waiting==0 || !CanUse(id)) return false;
        int position=slot==null?0:queue.FindIndex(s=>ReferenceEquals(s,slot));
        if(position<0) return false;
        used.Add(id);
        living.Add(id,queue[position].Group.Role);
        queue.RemoveAt(position);
        return true;
    }

    internal int Death(string id,string? killer,float now,bool human=false)
    {
        if(!living.Remove(id,out var role)) return 0;
        int reward=0;
        if(!string.IsNullOrEmpty(killer))
        {
            Bank.Observe(id,role,killer,!human && killer!=player,now);
            var paid=Bank.Confirm(id);
            reward=paid.amount+paid.bonus;
            if(paid.count>0) Combo=paid.count;
        }
        return reward;
    }
}



internal sealed class EnemyMarkers<T>
{
    readonly Dictionary<string,(float next,T point)> samples=new();
    internal T Read(string id,float now,T position)
    {
        if(samples.TryGetValue(id,out var sample) && now<sample.next) return sample.point;
        samples[id]=(now+3f,position);
        return position;
    }
    internal void Forget(string id)=>samples.Remove(id);
}
