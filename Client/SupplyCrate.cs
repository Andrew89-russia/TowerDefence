using System;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.CameraControl;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TowerDefence;

internal sealed class SupplyCrate
{
    private const string Template = "5d6fd45b86f774317075ed43";
    private GameObject? root;
    internal EFT.InventoryLogic.Grid? Storage { get; private set; }
    internal Vector3 Position => root!.transform.position;
    private Vector3 marker;

    internal void Place(ZoneData session, GameWorld world)
    {
        try
        {
            var p=session.PlayerSpawn;
            var start=new Vector3(p.X,p.Y,p.Z);
            var rotation=Quaternion.Euler(0,p.Yaw,0);
            var fence=new ZoneFence(session);
            foreach (float left in new[]{2f,1.6f,2.5f,3f})
            foreach (float forward in new[]{0f,.85f,-.85f,1.6f,-1.6f})
            {
                var probe = start + rotation * new Vector3(-left,0,forward);
                if (!Physics.Raycast(probe+Vector3.up, Vector3.down, out var hit, 2f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) || hit.normal.y < .9f ||
                    fence.Clearance(hit.point.x,hit.point.z)<1 ||
                    Physics.CheckBox(hit.point+Vector3.up*.39f,new Vector3(.56f,.33f,.36f),rotation,
                        Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)) continue;
                bool supported = true;
                foreach (float x in new[]{-.47f,.47f})
                foreach (float z in new[]{-.27f,.27f})
                    if (!Physics.Raycast(hit.point+rotation*new Vector3(x,.16f,z),Vector3.down,.32f,
                        Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)) supported=false;
                if (!supported) continue;
                Create(world,hit.point,rotation);
                TowerDefencePlugin.Logger.LogInfo("[TD Supply] READY "+hit.point);
                return;
            }
            throw new InvalidOperationException("No safe floor near "+start);
        }
        catch(Exception ex)
        {
            if(root!=null) Object.Destroy(root);
            Storage=null;
            TowerDefencePlugin.Logger.LogInfo("[TD Supply] CRATE_ERROR "+ex);
        }
    }

    internal void Create(GameWorld world, Vector3 pos, Quaternion rotation, CompoundItem? received=null)
    {
        var item = received ?? Items.Make(Template).Cast<CompoundItem>();
        if(item.StringTemplateId!=Template) throw new InvalidOperationException("Unexpected crate template");
        var grid = item.Grids[0];
        root = new GameObject("TD Supply");

        root.transform.SetPositionAndRotation(pos,rotation);
        marker = pos + Vector3.up*.8f;
        void Block(Vector3 center,Vector3 size,Color color)
        {
            var obj = GameObject.CreatePrimitive(PrimitiveType.Cube);
            obj.transform.SetParent(root.transform,false);
            obj.transform.localPosition=center;
            obj.transform.localScale=size;
            obj.GetComponent<Collider>().enabled=false;
            var properties = new MaterialPropertyBlock();
            properties.SetColor("_Color",color);
            obj.GetComponent<Renderer>().SetPropertyBlock(properties);
        }
        var olive=new Color(.21f,.26f,.15f);
        var black=new Color(.07f,.08f,.062f);
        Block(new Vector3(0,.29f,0),new Vector3(1,.54f,.6f),olive);
        Block(new Vector3(0,.57f,0),new Vector3(1.04f,.09f,.64f),black);
        foreach (float x in new[]{-.38f,.38f})
        {
            Block(new Vector3(x,.32f,0),new Vector3(.065f,.61f,.65f),black);
            Block(new Vector3(x,.5f,0),new Vector3(.08f,.12f,.67f),new Color(.83f,.65f,.3f));
        }
        Block(new Vector3(0,.32f,0),new Vector3(.25f,.065f,.61f),Color.white);
        Block(new Vector3(0,.32f,0),new Vector3(.065f,.25f,.61f),Color.white);
        var lid=new GameObject("TD Supply Lid");
        lid.SetActive(false);
        lid.transform.SetParent(root.transform,false);
        lid.layer=LayersMaskController.DoorLayer;
        var physical=lid.AddComponent<BoxCollider>();
        physical.center=Vector3.up*.31f;
        physical.size=new Vector3(1.04f,.62f,.65f);
        var box=lid.AddComponent<LootableContainer>();
        box.Id = "td_supply_"+item.Id;
        box.Template=Template;
        box.IsAlwaysLootable=box.IsAlwaysSpawn=true;
        box._doorState=EDoorState.Shut;
        box._openInteraction=EInteraction.ContainerOpenDefault;
        box._closeInteraction=EInteraction.ContainerCloseDefault;
        box.OpenAngle=box.CloseAngle=0;
        box.ClosedPosition=box.OpenPosition=Vector3.zero;
        box.TriggersMap=Array.Empty<WorldInteractiveObject.TriggerOnStatePair>();
        box.OpenSound=box.SqueakSound=box.ShutSound=Array.Empty<AudioClip>();
        box.interactWithoutAnimation=true;
        lid.SetActive(true);
        LootItem.CreateLootContainer(box,item,"TD Supply",world,box.Id);
        Storage=grid;
        Contents=item;
    }
    internal CompoundItem? Contents;
    internal void Close() { if(root!=null) Object.Destroy(root); }
    internal void Open(Player player)
    {
        if(root==null || Contents==null || Vector3.Distance(Position,player.Position)>2.5f)
            throw new InvalidOperationException(L.T("Подойдите к ящику снабжения"));
        foreach(var obj in Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<GamePlayerOwner>()))
        {
            var owner=obj.Cast<GamePlayerOwner>();
            if(owner.Player?.Pointer!=player.Pointer) continue;
            owner.ShowInventoryScreenLoot(Contents,(Il2CppSystem.Action)(Action)(()=>{}),false);
            return;
        }
        throw new InvalidOperationException(L.T("Нет доступа к ящику"));
    }
}
