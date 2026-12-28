using System.Numerics;

namespace TowerDefence;

// One state per registered attacker. Vertical animation and jumps are not movement.
internal sealed class EnemyRecovery
{
    internal enum Action { None, Relocate, Arrived, Recovered, ArrivalFailed, Remove }
    enum Phase { Watching, Travelling, Checking, Failed }
    Phase phase;
    Vector3 origin,destination;
    bool started;
    int failedArrivals;
    float moved,busySince,phaseSince,nextAttempt,escapedSince=-1,activeSince=-1;
    internal bool Removed { get; set; }
    static float DistanceSquared(Vector3 a,Vector3 b)=>(a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z);

    internal void Sent(float now,Vector3 target)
    {
        phase=Phase.Travelling;
        destination=target;
        phaseSince=now;
    }

    internal Action Tick(float now,Vector3 at,bool inside,bool outsideTerritory,bool active,bool busy)
    {
        if(Removed) return Action.None;
        if(!started)
        {
            started=true;
            origin=at;
            moved=busySince=now;
        }
        if(!active) activeSince=-1;
        else if(activeSince<0) activeSince=now;
        busy|=!active || now-activeSince<5;
        if(busy) busySince=now;
        if(!outsideTerritory) escapedSince=-1;
        else if(escapedSince<0) escapedSince=now;
        if(phase==Phase.Travelling)
        {
            if(inside && DistanceSquared(at,destination)<=25 && MathF.Abs(at.Y-destination.Y)<=3)
            {
                phase=Phase.Checking;
                phaseSince=moved=now;
                origin=at;
                return Action.Arrived;
            }
            if(now-phaseSince<20) return Action.None;
            phase=++failedArrivals<2?Phase.Watching:Phase.Failed;
            return Action.ArrivalFailed;
        }
        bool progress=DistanceSquared(at,origin)>=4;
        if(phase==Phase.Checking)
        {
            if(inside && progress)
            {
                phase=Phase.Watching;
                failedArrivals=0;
                origin=at;
                moved=busySince=now;
                nextAttempt=now+30;
                return Action.Recovered;
            }
            if(busy) phaseSince=now;
            if(now-phaseSince<20) return Action.None;
        }
        else if(progress)
        {
            origin=at;
            moved=now;
            if(inside) { phase=Phase.Watching; failedArrivals=0; }
        }
        if(busy || now-busySince<5 || now<nextAttempt) return Action.None;
        bool escaped=escapedSince>=0 && now-escapedSince>=30;
        if(phase!=Phase.Checking && !escaped && now-moved<(inside?60:30)) return Action.None;
        nextAttempt=now+15;
        return phase==Phase.Watching?Action.Relocate:Action.Remove;
    }
}
