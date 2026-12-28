using EFT;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace TowerDefence;

internal sealed class ZoneBoundaryVisuals(ZoneData.Vertex[] points)
{
    GameObject? root;
    Mesh? mesh;
    Material? material;
    MeshRenderer? renderer;
    Vector3[] vertices=[];
    Il2CppStructArray<Color> colors=null!;
    bool failed;

    void Create()
    {
        var shader=Shader.Find("Sprites/Default");
        if(shader==null || !shader.isSupported) shader=Shader.Find("UI/Default");
        if(shader==null || !shader.isSupported) throw new InvalidOperationException("Transparent shader unavailable");
        var shape=WallShape.Build(points);
        vertices=Array.ConvertAll(shape.Vertices,v=>new Vector3(v.X,v.Y,v.Z));
        colors=new Il2CppStructArray<Color>(vertices.Length);
        root=new GameObject("TD_BoundaryVisuals");
        material=new Material(shader);
        material.color=Color.white;
        material.mainTexture=Texture2D.whiteTexture;
        mesh=new Mesh();
        mesh.name="TD_BoundaryMesh";
        mesh.MarkDynamic();
        if(vertices.Length>65535) mesh.indexFormat=IndexFormat.UInt32;
        mesh.vertices=vertices;
        mesh.triangles=shape.Indices;
        mesh.uv=new Vector2[vertices.Length];
        mesh.RecalculateBounds();
        root.AddComponent<MeshFilter>().sharedMesh=mesh;
        renderer=root.AddComponent<MeshRenderer>();
        renderer.enabled=false;
        renderer.sharedMaterial=material;
        renderer.shadowCastingMode=ShadowCastingMode.Off;
        renderer.receiveShadows=false;
        TowerDefencePlugin.Logger.LogInfo($"[TD Wall] Ready: {vertices.Length} vertices, {shader.name}");
    }

    internal void Update(Player? player,Vector3 position,double clearance)
    {
        if(failed) return;
        try
        {
            if(player==null || clearance>=10 || player.HealthController==null || !player.HealthController.IsAlive)
            {
                if(renderer!=null && renderer.enabled) renderer.enabled=false;
                return;
            }
            if(renderer==null) Create();
            bool visible=false;
            for(int i=0;i<vertices.Length;i+=3)
            {
                float x=vertices[i].x-position.x,z=vertices[i].z-position.z;
                float alpha=WallShape.Alpha(MathF.Sqrt(x*x+z*z));
                colors[i]=new Color(.95f,.14f,.12f,alpha*.65f);
                colors[i+1]=new Color(.95f,.14f,.12f,alpha);
                colors[i+2]=new Color(.95f,.14f,.12f,0);
                visible|=alpha>.001f;
            }
            if(visible) mesh!.colors=colors;
            renderer!.enabled=visible;
        }
        catch(Exception e)
        {
            failed=true;
            TowerDefencePlugin.Logger.LogError("[TD Wall] Visuals disabled: "+e);
            Release();
        }
    }

    internal void Release()
    {
        try
        {
            if(root!=null) { root.SetActive(false); Object.Destroy(root); }
            if(mesh!=null) Object.Destroy(mesh);
            if(material!=null) Object.Destroy(material);
        }
        catch(Exception e) { TowerDefencePlugin.Logger.LogWarning(e); }
        root=null;
        renderer=null;
        mesh=null;
        material=null;
    }
}
