using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using EFT;
using BepInEx.Configuration;
using Object=UnityEngine.Object;

namespace TowerDefence;

internal sealed class WavePanel
{
    GameObject? root;
    RectTransform panel=null!,timer=null!,progress=null!;
    TextMeshProUGUI title=null!,status=null!,money=null!,action=null!;
    static readonly Color Gold=new(.94f,.79f,.51f);
    const float Width=644;
    RectTransform streak=null!,details=null!;
    TextMeshProUGUI difficulty=null!,combo=null!;
    bool failed;
    float refresh;
    internal static ConfigEntry<float>? X,Y;
    internal static ConfigEntry<bool>? Compact;
    bool dragging;
    Vector2 offset,relative=new(.5f,.03f);
    TextMeshProUGUI clock=null!;
    readonly List<TextMeshProUGUI> pool=new();
    readonly List<(Vector3 pos,int amount,float start)> rewards=new();
    Camera? cam;
    int used;
    bool broken;
    internal void Popup(Vector3 point,int amount,float now)=>rewards.Add((point,amount,now));

    void Mark(Vector3 pos,string name,Color color,float size)
    {
        if(cam==null) return;
        var screen=cam.WorldToScreenPoint(pos);
        if(screen.z<=0 || screen.x<0 || screen.x>Screen.width || screen.y<0 || screen.y>Screen.height) return;
        if(used==pool.Count)
        {
            var rect=Box(root!.transform,0,0,320,36);
            rect.anchorMin=rect.anchorMax=Vector2.zero;
            rect.pivot=new Vector2(.5f,.5f);
            var label=rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.raycastTarget=false;
            label.alignment=TextAlignmentOptions.Center;
            pool.Add(label);
        }
        var mark=pool[used++];
        if(!mark.gameObject.activeSelf) mark.gameObject.SetActive(true);
        mark.rectTransform.anchoredPosition=new Vector2(screen.x,screen.y);
        mark.fontSize=size*Math.Clamp(Screen.height/1080f,.85f,2);
        mark.color=color;
        if(mark.text!=name) mark.text=name;
    }

    internal void Overlay(GameWorld world,BaseLocalGame<EftGamePlayerOwner> game,WaveRun run,Dictionary<string,Player> bots,RaidSquad team,FieldShop shop,float now,bool hidden)
    {
        if(failed || root==null || broken) return;
        try
        {
            float scale=panel.localScale.x;
            float dx=Math.Max(1,Screen.width-Width*scale),dy=Math.Max(1,Screen.height-panel.sizeDelta.y*scale);
            Vector2 mouse=new(Input.mousePosition.x,Screen.height-Input.mousePosition.y);
            var origin=new Vector2(relative.x*dx,relative.y*dy);
            if(hidden && Input.GetMouseButtonDown(1) && new Rect(origin.x,origin.y,Width*scale,panel.sizeDelta.y*scale).Contains(mouse))
            { dragging=true; offset=mouse-origin; }
            if(dragging)
            {
                relative=new Vector2(Mathf.Clamp01((mouse.x-offset.x)/dx),Mathf.Clamp01((mouse.y-offset.y)/dy));
                if(!hidden || !Input.GetMouseButton(1))
                {
                    dragging=false;
                    if(X!=null && Y!=null) { X.Value=relative.x;Y.Value=relative.y; }
                }
            }
            panel.anchoredPosition=new Vector2(relative.x*dx-dx*.5f,-relative.y*dy);
            if(Time.unscaledTime>=nextClock)
            {
                nextClock=Time.unscaledTime+1;
                try
                {
                    var date=world.GameDateTime.Calculate();
                    string text=(L.Ru?$"Карта  {date.Hour:00}:{date.Minute:00}":$"Map  {date.Hour:00}:{date.Minute:00}");
                    if(game.GameTimer.SessionTime.HasValue)
                    {
                        var sec=Math.Max(0,(int)(game.GameTimer.SessionTime.Value.TotalSeconds-game.GameTimer.PastTime.TotalSeconds));
                        text+=(L.Ru?$"   •   Рейд  {sec/60:00}:{sec%60:00}":$"   •   Raid  {sec/60:00}:{sec%60:00}");
                    }
                    clock.text=text;
                }
                catch { clock.text=""; }
            }
            used=0;
            rewards.RemoveAll(r=>now-r.start>=.75f);
            if(!hidden)
            {
                if(cam==null || !cam.isActiveAndEnabled) cam=ToolMenu.FindCamera();
                foreach(var reward in rewards)
                {
                    float t=(now-reward.start)/.75f;
                    Mark(reward.pos+Vector3.up*(1.3f+t),$"+{reward.amount}",new Color(1,1,1,.88f*(1-t)),20);
                }
                if(run.Waiting==0 && run.Alive is >0 and <=5)
                    foreach(var (id,b) in bots) if(b!=null) Mark(team.MarkerPoint(id,b.Position)+Vector3.up*2.35f,"◆",new Color(1,.21f,.14f,.9f),16);
                foreach(var g in team.GuardsForHud)
                {
                    if(g.player==null || g.player.HealthController==null) continue;
                    var hp=g.player.HealthController.GetBodyPartHealth(EBodyPart.Common,false);
                    Mark(g.player.Position+Vector3.up*2.15f,$"{L.T(g.name)}    {hp.Current:0}/{hp.Maximum:0}",new Color(.35f,1,.45f,.83f),15);
                }
                if(shop.BoxPoint is {} box && Vector3.Distance(world.MainPlayer.Position,box)<40)
                    Mark(box,L.T("Снабжение"),Gold,14);
                if(shop.Spot(world.MainPlayer) is {} spot) Mark(spot,L.T("+  Позиция"),Gold,18);
            }
            for(int i=used;i<pool.Count;i++) if(pool[i].gameObject.activeSelf) pool[i].gameObject.SetActive(false);
        }
        catch(Exception e) { broken=true; TowerDefencePlugin.Logger.LogWarning("[TD Labels] "+e); }
    }
    float nextClock;
    static RectTransform Box(Transform parent,float x,float y,float width,float height)
    {
        var rect=new GameObject("TD",Il2CppType.Of<RectTransform>()).GetComponent<RectTransform>();
        rect.SetParent(parent,false);
        rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(0,1);
        rect.sizeDelta=new Vector2(width,height);
        rect.anchoredPosition=new Vector2(x,-y);
        return rect;
    }
    RectTransform Bar(float x,float y,float w,float h,Color color,Transform? parent=null)
    {
        var rect=Box(parent??panel,x,y,w,h);
        var bg=rect.gameObject.AddComponent<Image>();
        bg.color=color;
        bg.raycastTarget=false;
        return rect;
    }
    TextMeshProUGUI Text(float x,float y,float w,float size,Color color,bool right=false,Transform? parent=null)
    {
        var t=Box(parent??panel,x,y,w,32).gameObject.AddComponent<TextMeshProUGUI>();
        t.raycastTarget=false;
        t.fontSize=size; t.fontSizeMin=size*.72f; t.fontSizeMax=size; t.enableAutoSizing=true;
        t.alignment=right?TextAlignmentOptions.Right:TextAlignmentOptions.Left;
        t.color=color;
        return t;
    }
    void Build()
    {
        root=new GameObject("TD_Waves",Il2CppType.Of<RectTransform>());
        var canvas=root.AddComponent<Canvas>();
        canvas.renderMode=RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder=95;
        panel=Box(root.transform,0,24,Width,82);
        panel.anchorMin=panel.anchorMax=panel.pivot=new Vector2(.5f,1);
        Color ink=new(.045f,.055f,.06f,.91f),muted=new(.73f,.78f,.77f),line=new(1,1,1,.15f);
        Bar(0,0,Width,47,ink);
        Bar(0,0,144,47,new Color(.65f,.49f,.25f,.19f));
        Bar(0,0,4,47,Gold);
        Bar(144,11,1,25,line);
        Bar(435,11,1,25,line);
        title=Text(15,8,121,21,Gold);
        status=Text(161,8,260,21,Color.white);
        money=Text(445,8,182,21,Gold,true);
        details=Box(panel,0,47,Width,35);
        Bar(0,0,Width,35,new Color(.035f,.043f,.05f,.83f),details);
        difficulty=Text(15,0,126,15,muted,false,details);
        action=Text(161,0,268,16,muted,false,details);
        clock=Text(436,0,191,15,muted,true,details);
        Bar(0,0,Width,3,new Color(.25f,.28f,.28f));
        progress=Bar(0,0,0,3,new Color(.36f,.83f,.73f));
        relative=new Vector2(Mathf.Clamp01(X?.Value??.5f),Mathf.Clamp01(Y?.Value??.03f));
        streak=Box(root.transform,0,0,280,42);
        streak.anchorMin=streak.anchorMax=streak.pivot=new Vector2(.5f,0);
        Bar(0,0,280,42,ink,streak);
        combo=Text(8,3,264,19,Color.white,false,streak);
        combo.alignment=TextAlignmentOptions.Center;
        Bar(0,38,280,4,new Color(.77f,.25f,.2f),streak);
        timer=Bar(0,38,280,4,new Color(.29f,.69f,1),streak);
    }
    internal void Close()
    {
        if(root!=null) { root.SetActive(false); Object.Destroy(root); }
        root=null;
    }
    internal void Hide() { if(root!=null && root.activeSelf) root.SetActive(false); }
    internal void Guest(WavePlan.Mode mode,int wave,int remaining,int points,bool won)
    {
        if(root==null) Build();
        root!.SetActive(true);
        panel.localScale=Vector3.one*Math.Min(Screen.width/(Width+16),Math.Clamp(Screen.height/1080f,.7f,2f));
        streak.gameObject.SetActive(false);
        title.text=(L.Ru?"ВОЛНА ":"WAVE ")+wave+" / "+mode.Waves.Length;
        difficulty.text=L.T(mode.Name);
        money.text=points+(L.Ru?" ОЧК.":" PTS");
        status.text=won?(L.Ru?"ПОБЕДА   F11 Выход":"VICTORY   F11 Exit"):
            remaining>0?(L.Ru?"Осталось ":"Remaining ")+remaining:(L.Ru?"Ожидание хоста":"Waiting for host");
        action.text=L.Ru?"Волны и покупки у хоста":"Host controls waves and shop";
        clock.text="Fika";
    }
    internal void Draw(WaveRun run,float now,string fault,int reward,int guards,bool hiring,bool wait=false)
    {
        if(failed || now<refresh) return;
        refresh=now+.1f;
        try
        {
            if(root==null) Build();
            if(!root!.activeSelf) root.SetActive(true);
            float scale=Math.Min(Screen.width/(Width+16),Math.Clamp(Screen.height/1080f,.7f,2f));
            panel.localScale=streak.localScale=Vector3.one*scale;
            streak.anchoredPosition=new Vector2(0,Screen.height*.15f);
            int wave=run.Index==0 ? run.Initial : Math.Min(run.Index+(run.Remaining==0?1:0),run.Mode.Waves.Length);
            bool compact=Compact?.Value==true;
            panel.sizeDelta=new Vector2(Width,compact?47:82);
            if(details.gameObject.activeSelf==compact) details.gameObject.SetActive(!compact);
            title.text=(L.Ru?$"<size=13>ВОЛНА</size>  <b>{wave:00}</b><size=15> / {run.Mode.Waves.Length:00}</size>":$"<size=13>WAVE</size>  <b>{wave:00}</b><size=15> / {run.Mode.Waves.Length:00}</size>");
            difficulty.text=L.T(run.Mode.Name);
            money.text=(reward>0?$"<size=15><color=#76DFC0>+{reward}</color></size>   ":"")+(L.Ru?$"<b>{run.Bank.Points}</b> <size=14>ОЧК.</size>":$"<b>{run.Bank.Points}</b> <size=14>PTS</size>");
            float left=run.ComboLeft(now);
            bool show=left>0 && run.Combo>0 && !run.Won;
            if(streak.gameObject.activeSelf!=show) streak.gameObject.SetActive(show);
            if(show)
            {
                timer.sizeDelta=new Vector2(280*Mathf.Clamp01(left/run.Bank.Window),4);
                combo.text=(L.Ru?$"<color=#81CFFF>СЕРИЯ  <b>×{run.Combo}</b></color>     {left:0.0} с":$"<color=#81CFFF>STREAK  <b>×{run.Combo}</b></color>     {left:0.0} s")+(reward>0?$"     +{reward}":"");
            }
            progress.sizeDelta=new Vector2(run.Total==0?0:Width*Mathf.Clamp01(1f-(float)run.Remaining/run.Total),3);
            status.text=run.Won && wait?(L.Ru?"Победа • Ждём выхода гостей":"Victory • Guests exit first"):fault!=""?$"<color=#FF8979>{fault}</color>   F10":run.Won?L.T("<color=#76DFC0>ПОБЕДА</color>   F11  Выход"):
                run.Remaining>0?(L.Ru?$"Осталось   <b>{run.Remaining}</b> <color=#B2BDBA>/ {run.Total}</color>":$"Remaining   <b>{run.Remaining}</b> <color=#B2BDBA>/ {run.Total}</color>"):(L.Ru?$"<color=#F0CA82>F10</color>   Начать волну":$"<color=#F0CA82>F10</color>   Start wave");
            action.text=fault!=""?L.T("Повторить попытку"):run.Won?(L.Ru?"Num 5 / F6   Магазин":"Num 5 / F6   Shop"):
                run.Remaining>0?(L.Ru?$"В бою  {run.Alive}    •    В пути  {run.Waiting}    •    Союзники  {guards}":$"Active  {run.Alive}    •    Incoming  {run.Waiting}    •    Allies  {guards}"):
                hiring?L.T("Наём бойца…"):(L.Ru?$"Num 5 / F6   Магазин   •   Союзники  {guards}":$"Num 5 / F6   Shop   •   Allies  {guards}");
        }
        catch(Exception e) { failed=true; Close(); TowerDefencePlugin.Logger.LogError("[TD HUD] "+e); }
    }
}
