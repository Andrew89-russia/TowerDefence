namespace TowerDefence;

// Issue a route only on a real change of destination or a stalled move.
// Never send a stop command just because the next proximity check fired.
internal sealed class EscortMotion
{
    internal enum Command { None, Combat, Hold, Route }
    internal bool Routing {get;private set;}
    internal bool Sprint;
    internal bool PatrolPaused=false;
    internal float NextRoute;
    float resume;
    internal Command Update(float now,bool busy,float distance,bool connected,float movedByLeader,bool moving)
    {
        if(busy)
        {
            resume=now+1.6f;
            Routing=false;
            return Command.Combat;
        }
        if(now<resume) return Command.None;
        bool inBand=connected && CargoPlan.InEscortRange(distance);
        if(inBand && (!Routing || distance is >=6 and <=8.5f || !moving))
        {
            if(!Routing) return Command.None;
            Routing=false;
            return Command.Hold;
        }
        if(now<NextRoute || (Routing && moving && movedByLeader<2.5f)) return Command.None;
        NextRoute=now+1.4f;
        return Command.Route;
    }
    internal void Started()=>Routing=true;
    internal void Reset(){ Routing=false; Sprint=false; }
}
