using Fika.Core.Networking.LiteNetLib.Utils;
namespace TowerDefence.Coop;
public struct WaveState : INetSerializable
{
    public string Zone, Mode;
    public int Index, Left, Points;
    public bool Won;
    public void Serialize(NetDataWriter w)
    {
        w.Put(Zone); w.Put(Mode); w.Put(Index); w.Put(Left); w.Put(Points); w.Put(Won);
    }
    public void Deserialize(NetDataReader r)
    {
        Zone=r.GetString(64); Mode=r.GetString(64); Index=r.GetInt(); Left=r.GetInt(); Points=r.GetInt(); Won=r.GetBool();
    }
}


