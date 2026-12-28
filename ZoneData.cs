using System.Text.Json;

namespace TowerDefence;

internal sealed record ZoneData(int SchemaVersion,string MapId,string ZoneId,ZoneData.Spawn PlayerSpawn,ZoneData.Perimeter Boundary,ZoneData.Vertex[] EnemySpawns,ZoneData.Vertex? AiTarget)
{
    internal sealed record Spawn(float X,float Y,float Z,float Yaw);
    internal sealed record Perimeter(bool Closed,Vertex[] Points);
    internal sealed record Vertex([property:System.Text.Json.Serialization.JsonRequired] float X,[property:System.Text.Json.Serialization.JsonRequired] float Y,[property:System.Text.Json.Serialization.JsonRequired] float Z);
    internal static ZoneData Load(DefenceZone zone)
    {
        var path=Path.Combine(Path.GetDirectoryName(typeof(ZoneData).Assembly.Location)!,"Assets","Zones",zone.Config);
        using var doc=JsonDocument.Parse(File.ReadAllText(path));
        var spawn=doc.RootElement.GetProperty("playerSpawn");
        foreach(var key in new[]{"x","y","z","yaw"})
            if(!float.IsFinite(spawn.GetProperty(key).GetSingle())) throw new InvalidDataException(path);
        var data=doc.RootElement.Deserialize<ZoneData>(JsonSerializerOptions.Web);
        if(data is not {SchemaVersion:1,MapId:"bigmap",PlayerSpawn:not null} ||
            !string.Equals(zone.Config,"Customs_"+data.ZoneId+".json",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(path);
        if(data.EnemySpawns is not {Length:>0} || data.EnemySpawns.Any(v=>v==null ||
            !float.IsFinite(v.X) || !float.IsFinite(v.Y) || !float.IsFinite(v.Z))) throw new InvalidDataException(path);
        _=new ZoneFence(data);
        return data;
    }
}


// Each edge normal points inward. Both Customs zones are convex.
internal sealed class ZoneFence
{
    readonly record struct Edge(double X,double Z,double Nx,double Nz)
    {
        public double Distance(double x,double z)=>(x-X)*Nx+(z-Z)*Nz;
    }
    readonly Edge[] edges;
    public ZoneFence(ZoneData data)
    {
        if(data.Boundary is not {Closed:true,Points.Length:>=3 and <=256})
            throw new InvalidDataException("Expected a closed zone");
        var points=data.Boundary.Points;
        if(points.Any(p=>p==null || !float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)) ||
           points.Select(p=>(p.X,p.Z)).Distinct().Count()!=points.Length)
            throw new InvalidDataException("Invalid zone vertices");
        edges=new Edge[points.Length];
        for(int i=0;i<points.Length;i++)
        {
            var a=points[i];
            var b=points[(i+1)%points.Length];
            double dx=(double)b.X-a.X, dz=(double)b.Z-a.Z;
            double length=Math.Sqrt(dx*dx+dz*dz);
            if(length<.01) throw new InvalidDataException("Degenerate edge");
            var edge=new Edge(a.X,a.Z,-dz/length,dx/length);
            if(edge.Distance(data.PlayerSpawn.X,data.PlayerSpawn.Z)<0)
                edge=new Edge(a.X,a.Z,-edge.Nx,-edge.Nz);
            if(points.Any(p=>edge.Distance(p.X,p.Z)<-.0001))
                throw new InvalidDataException("Expected convex zone");
            edges[i]=edge;
        }
        if(Clearance(data.PlayerSpawn.X,data.PlayerSpawn.Z)<.35)
            throw new InvalidDataException("Unsafe spawn");
    }

    public double Clearance(double x,double z)
    {
        double d=double.PositiveInfinity;
        foreach(var edge in edges) d=Math.Min(d,edge.Distance(x,z));
        return d;
    }

    public float Allowed(float x,float z,float dx,float dz)
    {
        double fraction=1;
        foreach(var edge in edges)
        {
            double toward=-(edge.Nx*dx+edge.Nz*dz);
            if(toward<=0) continue;
            double available=Math.Max(0,edge.Distance(x,z)-.15);
            fraction=Math.Min(fraction,available/toward);
        }
        return (float)fraction;
    }
}


