using EFT.UI;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using Il2CppInterop.Runtime;
using Object = UnityEngine.Object;

namespace TowerDefence;

[HarmonyPatch(typeof(MenuScreen))]
internal static class MainMenu
{
    static GameObject? entry, panel;
    static MenuScreen? raidMenu;
    internal static bool RaidMenuOpen=>raidMenu!=null && raidMenu.isActiveAndEnabled && raidMenu.gameObject.activeInHierarchy;
    static int zone, mode;
    static Location current = Location.All.First(l => l.Available);

    [HarmonyPatch(nameof(MenuScreen.ShowInRaid)), HarmonyPrefix]
    static void OnRaidMenu(MenuScreen __instance)
    {
        raidMenu=__instance;
        TowerDefencePlugin.Logger.LogInfo("[TD] Removing entry for raid menu");
        Clear();
    }

    static void Clear()
    {
        Close();
        if (entry != null) { entry.SetActive(false); Object.Destroy(entry); }
        entry = null;
    }

    [HarmonyPatch(nameof(MenuScreen.Show), new Type[]{typeof(MenuScreen.MainMenuBaseScreenController)}), HarmonyPostfix]
    static void Show(MenuScreen __instance, MenuScreen.MainMenuBaseScreenController __0)
    {
        Clear();
        try
        {
            // Esc and reconnect also use MenuScreen.Show. Never reset a raid from either.
            if (__0 == null || __0.TryCast<MenuScreen.MainMenuScreenController>() == null ||
                __instance._inGameScreenStatus)
            {
                TowerDefencePlugin.Logger.LogInfo("[TD] Skipping entry outside main menu");
                return;
            }
            raidMenu=null;
            RaidTools.Reset();
            SoloRaid.Reset();
            // Keep the entry outside the game's animated Play button layout.
            var rect=Box(__instance.transform,"TowerDefenceButton",0,0,292,58);
            entry=rect.gameObject;
            rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(0,1);
            rect.anchoredPosition=new Vector2(36,-44);
            entry.AddComponent<LayoutElement>().ignoreLayout=true;
            var bg=entry.AddComponent<Image>();
            bg.color=Gold;
            var button=entry.AddComponent<Button>();
            button.targetGraphic=bg;
            button.onClick.AddListener((UnityAction)(Action)(() => Open(__instance)));
            var caption=Box(rect,"Title",0,0,284,54).gameObject.AddComponent<TextMeshProUGUI>();
            caption.raycastTarget=false;
            caption.alignment=TextAlignmentOptions.Center;
            caption.fontSize=26;
            caption.color=Dark;
            caption.text="TOWER DEFENCE";
            rect.SetAsLastSibling();
            TowerDefencePlugin.Logger.LogInfo($"[TD] Main menu entry top left, active={entry.activeInHierarchy}, parent={__instance.name}, size={rect.rect.width}x{rect.rect.height}");
        }
        catch(Exception ex) { Clear(); TowerDefencePlugin.Logger.LogError(ex); }
    }

    static void Hide()
    {
        if(panel != null) { panel.SetActive(false); Object.Destroy(panel); }
        panel = null;
    }

    static RectTransform Box(Transform parent,string name,float x,float y,float width,float height)
    {
        var go = new GameObject(name, Il2CppType.Of<RectTransform>());
        var rect = go.GetComponent<RectTransform>();
        rect.SetParent(parent,false);
        rect.anchorMin = rect.anchorMax = new Vector2(.5f,.5f);
        rect.sizeDelta = new Vector2(width,height);
        rect.anchoredPosition = new Vector2(x,y);
        return rect;
    }

    enum Page { Home, Location, Zone, Plan, Difficulty }
    static readonly Color Gold = new(.85f,.74f,.53f);
    static readonly Color Dark = new(.065f,.083f,.085f);
    static readonly Color Muted = new(.69f,.74f,.72f);
    static readonly Dictionary<string,Texture2D> textures = new();
    static RectTransform layout = null!;

    static void Close()
    {
        Hide();
        foreach(var t in textures.Values) Object.Destroy(t);
        textures.Clear();
    }

    static void Label(string text,float x,float y,float width,float height,float size,Color color,
        TextAlignmentOptions align=TextAlignmentOptions.Left)
    {
        var label=Box(layout,"Text",x,y,width,height).gameObject.AddComponent<TextMeshProUGUI>();
        label.raycastTarget=false;
        label.alignment=align;
        label.fontSize=size;
        label.color=color;
        label.text=text;
    }

    static void Fill(float x,float y,float width,float height,Color color)
    {
        var img=Box(layout,"Rule",x,y,width,height).gameObject.AddComponent<Image>();
        img.color=color;
        img.raycastTarget=false;
    }

    static void Choice(string title,float x,float y,float width,Action run,bool active=false,float height=54)
    {
        var go=Box(layout,"Select",x,y,width,height).gameObject;
        var bg=go.AddComponent<Image>();
        bg.color=active ? Gold : new Color(.21f,.235f,.23f,.97f);
        var button=go.AddComponent<Button>();
        button.targetGraphic=bg;
        var colors=button.colors;
        colors.highlightedColor=new Color(1.35f,1.35f,1.35f);
        colors.colorMultiplier=1;
        button.colors=colors;
        button.onClick.AddListener((UnityAction)run);
        Label(title,x,y,width-6,height,21,active ? Dark : Color.white,TextAlignmentOptions.Center);
    }

    static bool Picture(string file,float x,float y,float w,float h)
    {
        Texture2D? pending=null;
        try
        {
            if(!textures.TryGetValue(file,out var tex))
            {
                var path=Path.Combine(Path.GetDirectoryName(typeof(MainMenu).Assembly.Location)!,"Assets","Maps",file);
                var bytes=File.ReadAllBytes(path);
                pending=new Texture2D(2,2);
                if(!ImageConversion.LoadImage(pending,bytes,true)) throw new InvalidDataException(path);
                textures[file]=tex=pending;
                pending=null;
            }
            float scale=Math.Min(w/tex.width,h/tex.height);
            var img=Box(layout,file,x,y,tex.width*scale,tex.height*scale).gameObject.AddComponent<RawImage>();
            img.raycastTarget=false;
            img.texture=tex;
            return true;
        }
        catch(Exception ex)
        {
            if(pending!=null) Object.Destroy(pending);
            TowerDefencePlugin.Logger.LogWarning($"[TD] {file}: {ex}");
            return false;
        }
    }

    static void Open(MenuScreen screen) => Draw(screen,Page.Home);

    static void Draw(MenuScreen screen,Page page)
    {
        Hide();
        if(entry==null || !entry.activeInHierarchy || screen==null) return;
        if(screen._inGameScreenStatus) { Clear(); return; }
        try
        {
            var root=Box(screen.transform,"TowerDefenceMenu",0,0,0,0);
            panel=root.gameObject;
            root.anchorMin=Vector2.zero;
            root.anchorMax=Vector2.one;
            panel.AddComponent<Image>().color=Dark;
            layout=Box(root,"Content",0,0,1440,810);
            float scale=Math.Min(root.rect.width/1440f,root.rect.height/810f);
            layout.localScale=Vector3.one*(scale>0 ? scale : 1);
            void Go(Page target) => Draw(screen,target);
            var modes=TowerDefencePlugin.Plan!.Difficulties;
            if(page==Page.Difficulty && !TowerDefencePlugin.RevealSecret && !SecretDifficultyProgress.IsUnlockedForCurrentProfile())
                modes=modes.Where(m=>m.Id!=SecretDifficultyProgress.Id).ToArray();
            if(mode>=modes.Length) mode=0;
            var selected=modes[mode];
            if(page==Page.Home)
            {
                Picture(current.Map,0,0,1440,810);
                Fill(0,0,1440,810,new Color(.025f,.04f,.04f,.74f));
                Fill(-611,62,5,120,Gold);
                Label("SPT    /    "+L.T(current.Name), -240,104,688,36,23,Gold);
                Label("TOWER DEFENCE",-165,38,840,100,82,Color.white);
                Choice(L.T("ВЫБРАТЬ ЛОКАЦИЮ"),-430,-96,310,()=>Go(Page.Location),true);
                Choice(L.T("НАЗАД"),-430,-164,310,Close);
                Label("SPT 5.0.0    /    "+TowerDefencePlugin.BuildVersion+"     •     "+(SoloRaid.CoopEnabled?"Fika":L.T("Одиночная оборона")),0,-333,1170,44,19,Muted);
                return;
            }
            var zones=current.Zones;
            string title=page switch
            {
                Page.Location=>L.T("01    /    ВЫБОР ЛОКАЦИИ"),
                Page.Zone=>L.T("02    /    ЗОНА ОБОРОНЫ"),
                Page.Plan=>L.T("03    /    ПЛАН ЗОНЫ"),
                _=>L.T("04    /    СЛОЖНОСТЬ")
            };
            Label(title,-325,334,650,60,35,Gold);
            string context=page switch
            {
                Page.Location=>(L.Ru?$"ДОСТУПНО    {Location.All.Count(l=>l.Available)} / {Location.All.Length}":$"AVAILABLE    {Location.All.Count(l=>l.Available)} / {Location.All.Length}"),
                Page.Zone=>L.T(current.Name),
                _=>L.T(current.Name)+"    /    "+L.T(zones[zone].Name).ToUpperInvariant()
            };
            Label(context,345,334,610,50,24,Muted,TextAlignmentOptions.Right);
            Fill(0,289,1300,2,Gold);
            Fill(0,-283,1300,1,Muted);
            Choice(L.T("НАЗАД"),-510,-340,280,()=>Go(page-1));
            if(page!=Page.Difficulty)
            {
                string next=page switch {Page.Location=>L.T("ВЫБРАТЬ ЗОНУ"),Page.Zone=>L.T("ПЛАН ЗОНЫ"),_=>L.T("СЛОЖНОСТЬ")};
                Choice(next,510,-340,280,()=>Go(page+1),true);
            }
            if(page==Page.Location)
            {
                for(int i=0;i<Location.All.Length;i++)
                {
                    var item=Location.All[i];
                    float y=213-78*i;
                    if(item.Available)
                    {
                        Choice(L.T(item.Name),-459,y,382,()=>{
                            if(current!=item) {current=item; zone=0;}
                            Go(page);
                        },current==item,62);
                    }
                    else
                    {
                        Fill(-459,y,382,62,new Color(.115f,.135f,.14f));
                        Label(L.T(item.Name),-523,y,216,54,19,Muted);
                        Label(L.T("В ПЛАНАХ"),-344,y,112,54,15,Muted,TextAlignmentOptions.Right);
                    }
                }
                Label(L.T(current.Name),213,225,874,52,30,Color.white);
                if(!Picture(current.Map,213,-10,874,390))
                    Label(L.T("Карта недоступна"),213,0,500,60,26,Muted);
                Label(L.T("ЗОНЫ    /    ")+string.Join("    •    ",zones.Select(z=>L.T(z.Name))),213,-238,874,44,21,Gold);
            }
            else if(page==Page.Zone)
            {
                void Select(int index) {zone=index; Go(page);}
                Label(L.T(current.Name),-508,208,284,50,30,Color.white);
                bool visible=Picture(current.Map,170,0,960,510);
                if(!visible) Label(L.T("Карта недоступна"),170,0,500,60,26,Muted);
                for(int i=0;i<zones.Length;i++)
                {
                    int index=i;
                    var point=zones[i];
                    string number=(i+1).ToString("00");
                    Choice(number+"    "+L.T(point.Name),-508,117-67*i,284,()=>Select(index),zone==i);
                    if(!visible) continue;
                    var tex=textures[current.Map];
                    float k=Math.Min(960f/tex.width,510f/tex.height);
                    Choice(number,170+(point.X-.5f)*tex.width*k,(.5f-point.Y)*tex.height*k,52,()=>Select(index),zone==i,44);
                }
            }
            else if(page==Page.Plan)
            {
                if(!Picture(zones[zone].Plan,0,0,1250,540))
                    Label(L.T("Схема недоступна"),0,0,400,60,26,Muted);
            }
            else
            {
                for(int i=0;i<modes.Length;i++)
                {
                    int index=i;
                    Choice(L.T(modes[i].Name),-485,207-i*77,330,()=>{mode=index; Go(page);},mode==i);
                }
                string timer=(L.Ru?$"Рейд {WavePlan.RaidMinutes} мин    /    Волны вручную по F10":$"{WavePlan.RaidMinutes} min raid    /    Press F10 to start each wave");
                Label((selected.Id=="impossible"?"02:00":"12:00")+"    /    "+timer,202,234,895,50,24,Gold);
                Label(L.T("ВОЛНА"), -196,159,102,40,18,Muted);
                Label(L.T("ПРОТИВНИКИ"),194,159,680,40,18,Muted);
                Label(L.T("ВСЕГО"),596,159,108,40,18,Muted,TextAlignmentOptions.Right);
                for(int i=0;i<selected.Waves.Length;i++)
                {
                    var groups=selected.Waves[i].Groups;
                    int min=groups.Sum(g=>g.Count), max=groups.Sum(g=>g.MaxCount??g.Count);
                    float y=102-i*76;
                    Fill(202,y+37,895,1,new Color(.29f,.32f,.31f));
                    Label($"{i+1:00}",-196,y,102,60,25,Gold);
                    Label(string.Join(", ",groups.Select(Describe).Distinct()),194,y,680,70,21,Color.white);
                    Label(min==max?$"{min}":$"{min}–{max}",596,y,108,60,24,Gold,TextAlignmentOptions.Right);
                }
                if(SoloRaid.Ready)
                {
                    Label(WaveRaid.Installed ? L.T("ЧВК    /    F10 — начать волну") : L.T("Волны недоступны"),0,-340,650,48,21,Muted,TextAlignmentOptions.Center);
                    Choice(L.T("ПОДГОТОВКА"),510,-340,280,()=>{
                        if(screen==null || screen._inGameScreenStatus || panel==null) { Clear(); return; }
                        string? error=SoloRaid.OpenInsurance(zones[zone],selected);
                        if(error==null) Close();
                        else
                        {
                            Fill(0,-340,680,56,Dark);
                            Label(error,0,-340,674,54,19,Gold,TextAlignmentOptions.Center);
                        }
                    },true);
                }
                else Label(L.T("Запуск недоступен. См. LogOutput.log"),225,-340,850,50,22,Muted,TextAlignmentOptions.Right);
            }
        }
        catch(Exception ex) { Close(); TowerDefencePlugin.Logger.LogError(ex); }
    }

    static string Describe(WavePlan.Group g) => g.Squad is {} squad ? L.T(squad) : (g.Role switch
    {
        "assault"=>L.T("Дикие"), "pmcBot"=>L.T("Рейдеры"), "pmcUSEC"=>"USEC", "pmcBEAR"=>"BEAR",
        "bossBoar"=>L.T("Кабан"), "bossKilla"=>L.T("Килла"), "bossPartisan"=>L.T("Партизан"),
        "bossTagilla"=>L.T("Тагилла"), "bossZryachiy"=>L.T("Зрячий"), "sectantPriest"=>L.T("Жрец"),
        "sectantWarrior"=>L.T("Сектанты"), _=>g.Role
    });
}
