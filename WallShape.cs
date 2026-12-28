using System.Numerics;

namespace TowerDefence;

internal static class WallShape
{
    internal static float Alpha(float distance)
    {
        float t=Math.Clamp((10f-distance)/8f,0f,1f);
        return .24f*t*t*(3f-2f*t);
    }

    internal static (Vector3[] Vertices,int[] Indices) Build(ZoneData.Vertex[] points)
    {
        var vertices=new List<Vector3>();
        var indices=new List<int>();
        for(int i=0;i<points.Length;i++)
        {
            var a=points[i];
            var b=points[(i+1)%points.Length];
            var from=new Vector3(a.X,a.Y,a.Z);
            var to=new Vector3(b.X,b.Y,b.Z);
            float length=Vector3.Distance(from,to);
            if(!float.IsFinite(length) || length>10000) throw new InvalidDataException("Invalid wall length");
            int steps=Math.Max(1,(int)MathF.Ceiling(length/2));
            for(int j=0;j<=steps;j++)
            {
                var p=Vector3.Lerp(from,to,(float)j/steps);
                int right=vertices.Count;
                vertices.Add(p-Vector3.UnitY*1.5f);
                vertices.Add(p+Vector3.UnitY*.8f);
                vertices.Add(p+Vector3.UnitY*4f);
                if(j==0) continue;
                for(int row=0;row<2;row++)
                {
                    int r=right+row, l=r-3;
                    indices.AddRange([l,r,l+1,r,r+1,l+1]);
                }
            }
        }
        return (vertices.ToArray(),indices.ToArray());
    }
}
