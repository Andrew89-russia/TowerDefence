namespace TowerDefence;

internal static class HelmetRecovery
{
    internal const float Window=10;
    internal enum Action { Skip, Move, Attach }
    internal static Action Decide(float age,bool attempted,bool busy,bool hit,bool inGear,bool detached)
    {
        if(age<0 || age>Window || attempted || busy || hit) return Action.Skip;
        if(inGear) return Action.Move;
        return detached?Action.Attach:Action.Skip;
    }
}
