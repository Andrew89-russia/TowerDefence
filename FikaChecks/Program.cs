using TowerDefence.Coop;
using Fika.Core.Networking.LiteNetLib.Utils;
int trials=0;
foreach(var zone in new[]{"hangar","dormitories"})
foreach(var mode in new[]{"child","easy","normal","hard","very_hard","impossible"})
for(int index=0;index<=5;index++)
foreach(int remaining in new[]{0,1,32})
{
    var packet=new WaveState{Zone=zone,Mode=mode,Index=index,Left=remaining,Points=1250,Won=index==5 && remaining==0};
    var writer=new NetDataWriter();
    packet.Serialize(writer);
    var reader=new NetDataReader(writer.CopyData());
    var result=new WaveState();
    result.Deserialize(reader);
    if(!result.Equals(packet) || reader.AvailableBytes!=0) throw new Exception("Wave state mismatch");
    trials++;
}
Console.WriteLine($"PASS {trials} Fika 3.0.0 wave packet round trips");
