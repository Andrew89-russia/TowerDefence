using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Il2CppInterop.Runtime;

namespace TowerDefence;

internal sealed partial class FieldShop
{
    const int Width=680,Height=728;
    static readonly Color Ink=new(.055f,.065f,.07f,.98f), Gold=new(.95f,.8f,.53f),
        White=new(.94f,.95f,.92f), Muted=new(.64f,.71f,.72f), Mint=new(.48f,.86f,.76f),
        Slate=new(.135f,.16f,.17f), Red=new(1,.54f,.45f);
    RectTransform sheet=null!;
    readonly List<Image> blocks=new();
    readonly List<TextMeshProUGUI> labels=new();
    readonly List<(Rect area,int id,Image image,Color normal)> targets=new();
    int hover=-1;
    int block,line,shownStart;
    float scale;

    int HoveredTarget()
    {
        if(root==null || scale<=0) return -1;
        var p=Input.mousePosition;
        Vector2 cursor=new(Width+(p.x-Screen.width)/scale+32,Height*.5f+(Screen.height*.5f-p.y)/scale);
        for(int i=targets.Count-1;i>=0;i--)
            if(targets[i].area.Contains(cursor)) return i;
        return -1;
    }
    int Hit()
    {
        int i=HoveredTarget();
        return i<0?-1:targets[i].id;
    }
    void Highlight()
    {
        int next=Cursor.visible?HoveredTarget():-1;
        if(next==hover) return;
        if(hover>=0) targets[hover].image.color=targets[hover].normal;
        hover=next;
        if(hover>=0) targets[hover].image.color=Color.Lerp(targets[hover].normal,Color.white,.16f);
    }
    T Element<T>(List<T> pool,int n,float x,float y,float w,float h) where T:Graphic
    {
        if(n==pool.Count)
        {
            var obj=new GameObject("TD Shop",Il2CppType.Of<RectTransform>());
            obj.transform.SetParent(sheet,false);
            var component=obj.AddComponent<T>();
            component.raycastTarget=false;
            pool.Add(component);
        }
        var el=pool[n];
        if(!el.gameObject.activeSelf) el.gameObject.SetActive(true);
        var rect=el.rectTransform;
        rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(0,1);
        rect.anchoredPosition=new Vector2(x,-y);
        rect.sizeDelta=new Vector2(w,h);
        return el;
    }
    void Box(float x,float y,float w,float h,Color color,int id=-1)
    {
        var image=Element(blocks,block++,x,y,w,h);
        image.color=color;
        if(id>=0) targets.Add((new Rect(x,y,w,h),id,image,color));
    }
    void Text(float x,float y,float w,float h,string value,float size,Color color,TextAlignmentOptions align=TextAlignmentOptions.Left)
    {
        var t=Element(labels,line++,x,y,w,h);
        t.fontSize=size;
        t.fontSizeMax=size;
        t.fontSizeMin=size*.72f;
        t.enableAutoSizing=true;
        t.color=color;
        t.alignment=align;
        if(t.text!=value) t.text=value;
    }
    void Cost(float x,float y,float w,int cost,bool selected,int hit)
    {
        bool ok=cost<=run.Bank.Points;
        Box(x,y,w,32,selected && ok?Gold:Slate,hit);
        Text(x,y,w,32,cost==0?L.T("Открыть"):cost.ToString(),18,!ok?Red:selected?Ink:White,TextAlignmentOptions.Center);
    }
    static readonly string[] contents=[
        "Аптечки, стимуляторы и перевязочные средства",
        "Оружие, броня, магазины и боезапас",
        "Патроны, медицина, гранаты, вода и еда",
        "Полный ящик случайных предметов. Возможны повторы."];
    void Draw()
    {
        if(root==null)
        {
            root=new GameObject("TD Shop",Il2CppType.Of<RectTransform>());
            var canvas=root.AddComponent<Canvas>();
            canvas.renderMode=RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder=110;
            sheet=new GameObject("Orders",Il2CppType.Of<RectTransform>()).GetComponent<RectTransform>();
            sheet.SetParent(root.transform,false);
            sheet.anchorMin=sheet.anchorMax=sheet.pivot=new Vector2(1,.5f);
            sheet.sizeDelta=new Vector2(Width,Height);
            blocks.Clear(); labels.Clear();
        }
        root.SetActive(true);
        scale=Math.Min(Screen.height/960f,Screen.width/920f);
        sheet.localScale=Vector3.one*scale;
        sheet.anchoredPosition=new Vector2(-32*scale,0);
        block=line=0;
        targets.Clear(); hover=-1;
        const TextAlignmentOptions center=TextAlignmentOptions.Center,right=TextAlignmentOptions.Right;
        Box(0,0,Width,Height,Ink);
        Box(0,0,Width,3,Gold);
        Box(24,22,5,32,Gold);
        Text(43,15,320,44,L.T("<b>ПОЛЕВОЙ МАГАЗИН</b>"),25,White);
        Text(360,14,208,46,(L.Ru?$"<b>{run.Bank.Points}</b>  <size=14>ОЧК.</size>":$"<b>{run.Bank.Points}</b>  <size=14>PTS</size>"),24,Mint,right);
        Box(591,20,65,33,Slate,99);
        Text(591,20,65,33,"ESC",15,White,center);
        for(int i=0;i<tabs.Length;i++)
        {
            int x=24+i*159;
            Box(x,74,155,42,i==page?Gold:Slate,i);
            Text(x,74,155,42,L.T(tabs[i]),18,i==page?Ink:White,center);
        }
        bool bullets=page==1,wide=page>=2;
        string heading=page switch {
            1=>magName,2 when EscortSelected=>L.T("Сопровождение   /   Боец сам займёт позицию рядом с вами"),2=>(L.Ru?$"Место бойца по направлению взгляда     /     {distance:0.0} м     [ − / + ]":$"Position along your line of sight     /     {distance:0.0} m     [ − / + ]"),
            3=>L.T("Доставка самолётом в зону обороны"),_=>L.T("Заберите покупку из ящика у места старта")};
        if(page==0)
        {
            for(int i=0;i<sections.Length;i++)
            {
                int x=24+i*159;
                Box(x,122,155,32,section==i?new Color(.14f,.28f,.26f):Slate,40+i);
                Text(x,122,155,32,L.T(sections[i]),16,section==i?Mint:White,center);
                if(section==i) Box(x,152,155,2,Mint);
            }
        }
        else if(bullets && magazine!=null)
        {
            if(choices.Count>1)
            {
                Box(24,122,38,32,Slate,50);
                Box(618,122,38,32,Slate,51);
                Text(24,122,38,32,"‹",26,White,center);
                Text(618,122,38,32,"›",26,White,center);
            }
            Text(68,121,420,34,magName,16,Mint,center);
            Text(492,121,120,34,(L.Ru?$"{capacity} шт.   +{CargoPlan.Surcharge(capacity)}":$"{capacity} rds   +{CargoPlan.Surcharge(capacity)}"),16,Gold,center);
        }
        else Text(25,120,630,33,heading,16,Mint);
        Text(37,156,300,26,bullets?L.T("ПАТРОН"):page==2?L.T("БОЕЦ"):page==3?L.T("СОСТАВ ГРУЗА"):L.T("ТОВАРЫ И УСЛУГИ"),14,Muted);
        if(bullets)
        {
            Text(358,156,80,26,L.T("ПРОБ."),14,Muted,center);
            Text(446,156,92,26,L.T("60 ШТ."),14,Muted,center);
        }
        Text(546,156,100,26,bullets && magazine!=null?(L.Ru?$"МАГ. ×{capacity}":$"MAG ×{capacity}"):bullets?L.T("МАГАЗИН"):L.T("ЦЕНА"),14,Muted,center);
        int limit=wide?4:8;
        shownStart=Math.Clamp(index-limit/2,0,Math.Max(0,rows.Count-limit));
        for(int k=0;k<limit && k+shownStart<rows.Count;k++)
        {
            int i=shownStart+k,y=186+k*(wide?90:45),h=wide?86:41;
            bool sel=i==index;
            var row=rows[i];
            Box(24,y,632,h,sel?new Color(.23f,.215f,.18f):new Color(.09f,.106f,.115f),10+k);
            if(sel) Box(24,y,3,h,Gold);
            Text(37,y+(wide?6:0),bullets?314:500,40,row.name,wide?21:18,sel?Gold:White);
            if(wide)
                Text(37,y+43,496,32,page==3 && i<contents.Length?L.T(contents[i]):page==2 && i==escortRow?L.T("Следует за вами на расстоянии 5–10 м"):page==2 && i==2?L.T("Броня 5–6 класса   •   Забрало   •   Здоровье ×2"):L.T("Защита выбранной позиции"),16,Muted);
            int cy=y+(h-32)/2;
            if(bullets)
            {
                Text(358,y,80,h,ammo[i].pen.ToString(),17,Mint,center);
                Cost(446,cy,92,row.price,sel && !loadedMode,20+k);
                if(magazine!=null) Cost(546,cy,100,MagPrice(i),sel && loadedMode,30+k);
                else Text(546,cy,100,32,"—",18,Muted,center);
            }
            else Cost(546,cy,100,row.price,sel,20+k);
        }
        if(rows.Count==0) Text(24,285,632,70,L.T("Нет доступных позиций"),22,Muted,center);
        Text(26,546,530,32,bullets && magazine!=null?L.T("Num −   60 шт.     Num +   Магазин     ← / →   Модель"):L.T("Выберите товар или нажмите на цену для заказа"),15,Muted);
        Text(564,546,90,32,$"{(rows.Count==0?0:index+1)} / {rows.Count}",16,Muted,right);
        Box(24,583,632,1,Slate);
        if(rows.Count>0)
        {
            int cost=bullets && loadedMode?MagPrice(index):rows[index].price;
            string verb=Busy?L.T("Загрузка…"):cost==0?L.T("Открыть"):page==2?L.T("Нанять"):page==3?L.T("Вызвать"):L.T("Купить");
            Text(25,593,399,48,rows[index].name,19,White);
            bool enabled=!Busy && cost<=run.Bank.Points;
            Box(437,593,219,48,enabled?Gold:Slate,90);
            Text(437,593,219,48,verb+(cost==0 || Busy?"":$"   /   {cost}"),19,enabled?Ink:Muted,center);
        }
                string note=status;
        if(note=="" && bullets && magazine!=null && rows.Count>0)
        {
            int fee=CargoPlan.Surcharge(capacity);
            note=(L.Ru?$"{capacity} патр. за {MagPrice(index)-fee}  +  магазин за {fee}  =  {MagPrice(index)} очк.":$"{capacity} rounds for {MagPrice(index)-fee}  +  magazine for {fee}  =  {MagPrice(index)} pts");
        }
        if(note=="" && page==0) note=L.T("Сменить категорию можно стрелками влево и вправо");
        Text(25,646,630,35,note,17,Gold);
        Box(0,685,Width,43,new Color(.09f,.11f,.12f));
        Text(24,685,632,43,L.T("NUM   4 / 6   Раздел      8 / 2   Выбор      5   Заказ      0   Закрыть"),15,Muted,center);
        for(int i=block;i<blocks.Count;i++) blocks[i].gameObject.SetActive(false);
        for(int i=line;i<labels.Count;i++) labels[i].gameObject.SetActive(false);
        // Keep text above rectangles even when switching between layouts.
        if(line>0 && labels[0].transform.GetSiblingIndex()<block)
            foreach(var label in labels) label.transform.SetAsLastSibling();
    }
}
