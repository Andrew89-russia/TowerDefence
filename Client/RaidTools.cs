using System.Globalization;
using EFT;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Il2CppInterop.Runtime;
using HarmonyLib;

namespace TowerDefence;

#if TD_PUBLIC
internal static class RaidTools
{
    internal static bool Toggle=>false;
    internal static bool Visible=>false;
    internal static void Dismiss() { }
    internal static void Reset() { }
    internal static bool Blocked(Player player)=>player.IsInventoryOpened || MainMenu.RaidMenuOpen || Time.timeScale<=0;
}
internal static class ToolMenu
{
    internal static Camera? FindCamera()
    {
        foreach (var c in Camera.allCameras)
            if (c != null && c.isActiveAndEnabled && c.name == "FPS Camera") return c;
        var main = Camera.main;
        return main != null && main.isActiveAndEnabled ? main : null;
    }

}
#else
[HarmonyPatch]
internal static class RaidTools
{
    static ToolMenu? menu;
    static int handledFrame=-1;
    internal static bool Toggle=>Input.GetKeyDown(KeyCode.Keypad7) || Input.GetKeyDown(KeyCode.F7);
    internal static bool Dismiss()
    {
        if(!Visible) return false;
        handledFrame=Time.frameCount;
        menu!.HidePanel();
        TowerDefencePlugin.Logger.LogInfo("[TD Tools] Visible=False");
        return true;
    }
    internal static bool Blocked(Player player)=>player.IsInventoryOpened || MainMenu.RaidMenuOpen || Time.timeScale<=0;
    internal static bool Visible=>menu?.Visible==true;

    [HarmonyPrefix,HarmonyPatch(typeof(GameWorld),nameof(GameWorld.Dispose))]
    static void End(GameWorld __instance)
    {
        if(menu?.WorldId==__instance.Pointer) Reset();
    }
    internal static void Reset()
    {
        var old=menu;
        menu=null;
        old?.Close();
    }

    [HarmonyPostfix,HarmonyPatch(typeof(LocalGame),nameof(LocalGame.LateUpdate))]
    static void UpdateMenu(LocalGame __instance)
    {
        try
        {
            if(handledFrame==Time.frameCount) return;
            bool toggle=Toggle;
            if(Visible && (toggle || Input.GetKeyDown(KeyCode.Keypad0) || Input.GetKeyDown(KeyCode.Escape)))
            {
                Dismiss();
                return;
            }
            if(toggle) handledFrame=Time.frameCount;
            if(menu==null && !toggle) return;
            var world=__instance.GameWorld;
            if(world==null || __instance.Status!=GameStatus.Started) { Reset(); return; }
            if(menu!=null && menu.WorldId!=world.Pointer) Reset();
            var player=world.MainPlayer;
            if(player==null || !player.IsYourPlayer || player.HealthController?.IsAlive!=true)
            { Reset(); return; }
            bool blocked=Blocked(player) || (Cursor.visible && WaveRaid.ForWorld(world)==null);
            if(toggle) TowerDefencePlugin.Logger.LogInfo($"[TD Tools] Toggle blocked={blocked} inventory={player.IsInventoryOpened} menu={MainMenu.RaidMenuOpen} cursor={Cursor.visible}");
            if(blocked) { menu?.Suspend(); return; }
            if(menu==null && !toggle) return;
            menu??=new ToolMenu(world);
            menu.Tick(__instance,player,toggle);
            if(toggle) TowerDefencePlugin.Logger.LogInfo($"[TD Tools] Visible={menu.Visible}");
        }
        catch(Exception ex)
        {
            Reset();
            TowerDefencePlugin.Logger.LogError("[TD Tools] "+ex);
        }
    }
}

internal sealed class ToolMenu(GameWorld world)
{
    internal IntPtr WorldId=>world.Pointer;
    static BepInEx.Logging.ManualLogSource Logger=>TowerDefencePlugin.Logger;
    GameObject? overlay;
    Camera? raidCamera;
    readonly List<Marker> points=new();
    readonly Dictionary<BotOwner,Marker> bots=new();
    bool showBots,open;
    internal bool Visible=>open;
    float nextScan,nextRefresh;
    int pointId,selected;
    string notice="";
    RectTransform? panel;
    readonly TextMeshProUGUI[] rows=new TextMeshProUGUI[5];
    TextMeshProUGUI info=null!,footer=null!;
    static readonly Color Gold=new(.95f,.8f,.52f);
    static readonly Color Muted=new(.7f,.76f,.76f);

    internal void Close()
    {
        if(overlay!=null) { overlay.SetActive(false); UnityEngine.Object.Destroy(overlay); }
    }

    internal void HidePanel()
    {
        open=false;
        if(panel!=null) panel.gameObject.SetActive(false);
    }

    internal void Suspend()
    {
        open=false;
        if(panel!=null) panel.gameObject.SetActive(false);
        if(overlay!=null && overlay.activeSelf) overlay.SetActive(false);
    }

    TextMeshProUGUI Line(float y,float size,string value,Color color)
    {
        var go=new GameObject("TD Tool",Il2CppType.Of<RectTransform>());
        var rect=go.GetComponent<RectTransform>();
        rect.SetParent(panel,false);
        rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(0,1);
        rect.anchoredPosition=new Vector2(20,-y);
        rect.sizeDelta=new Vector2(406,36);
        var text=go.AddComponent<TextMeshProUGUI>();
        text.fontSize=size;
        text.alignment=TextAlignmentOptions.Left;
        text.raycastTarget=false;
        text.color=color;
        text.text=value;
        return text;
    }

    void Build()
    {
        EnsureOverlay();
        var go=new GameObject("TD Developer menu",Il2CppType.Of<RectTransform>());
        panel=go.GetComponent<RectTransform>();
        panel.SetParent(overlay!.transform,false);
        panel.anchorMin=panel.anchorMax=panel.pivot=new Vector2(0,.5f);
        panel.anchoredPosition=new Vector2(28,0);
        panel.sizeDelta=new Vector2(446,386);
        var bg=go.AddComponent<Image>();
        bg.color=new Color(.035f,.055f,.054f,.94f);
        bg.raycastTarget=false;
        Line(12,21,L.T("TD    /    РАЗРАБОТЧИК               NUM 7 / F7"),Gold);
        info=Line(49,16,"",Muted);
        for(int i=0;i<rows.Length;i++) rows[i]=Line(96+i*38,19,"",Color.white);
        footer=Line(291,16,"",Gold);
        Line(336,16,L.T("8/2 Выбор    5 Действие    7 / 0 / Esc Закрыть"),Muted);
    }

    static bool Key(KeyCode a,KeyCode b)=>Input.GetKeyDown(a)||Input.GetKeyDown(b);

    internal void Tick(LocalGame game,Player player,bool toggle)
    {
        if(toggle)
        {
            if(panel==null) Build();
            open=true;
            panel!.gameObject.SetActive(open);
            notice="";
            nextRefresh=0;
        }
        if(!open && points.Count==0 && !showBots) return;
        if(overlay!=null && !overlay.activeSelf) overlay.SetActive(true);
        if(open)
        {
            var run=WaveRaid.ForWorld(world);
            int step=Key(KeyCode.Keypad8,KeyCode.UpArrow)?-1:Key(KeyCode.Keypad2,KeyCode.DownArrow)?1:0;
            if(step!=0) { selected=(selected+5+step)%5; notice=""; nextRefresh=0; }
            bool apply=Key(KeyCode.Keypad5,KeyCode.KeypadEnter)||Input.GetKeyDown(KeyCode.Return);
            int change=Key(KeyCode.Keypad4,KeyCode.LeftArrow)?-1:Key(KeyCode.Keypad6,KeyCode.RightArrow)?1:0;
            if(apply || (selected==4 && change!=0))
            {
                nextRefresh=0;
                switch(selected)
                {
                    case 0: RecordPosition(); break;
                    case 1: AddPoint(); notice=(L.Ru?$"Метка {pointId} установлена":$"Marker {pointId} placed"); break;
                    case 2: ClearPoints(); notice=L.T("Метки удалены. Записи CSV сохранены."); break;
                    case 3:
                        showBots=!showBots;
                        if(!showBots) ClearBots();
                        nextScan=0;
                        notice=showBots?L.T("Показаны ближайшие боты, до 32"):L.T("Подсветка выключена");
                        break;
                    case 4:
                        if(run==null || run.Index!=0) { notice=L.T("Доступно до начала волн в Tower Defence"); break; }
                        int n=run.Mode.Waves.Length;
                        run.ChooseInitial((run.Initial-1+(change==0?1:change)+n)%n+1);
                        notice=(L.Ru?$"Старт с волны {run.Initial}    /    F10 — запустить":$"Starting wave {run.Initial}    /    F10 to start");
                        Logger.LogInfo("[TD Tools] Initial wave "+run.Initial);
                        break;
                }
            }
            if(Time.unscaledTime>=nextRefresh)
            {
                nextRefresh=Time.unscaledTime+.15f;
                panel!.SetAsLastSibling();
                panel.localScale=Vector3.one*Math.Clamp(Screen.height/1080f,.7f,2f);
                var p=player.Position;
                info.text=FormattableString.Invariant($"{world.LocationId}    X {p.x:F2}    Y {p.y:F2}    Z {p.z:F2}");
                string[] titles=[L.T("Записать координаты в CSV"),L.T("Поставить метку"),(L.Ru?$"Очистить метки   ({points.Count})":$"Clear markers   ({points.Count})"),
                    L.T("Подсветка ботов    ")+(showBots?L.T("ВКЛ"):L.T("ВЫКЛ")),
                    run==null?L.T("Стартовая волна    /    только TD"):run.Index!=0?L.T("Стартовая волна    /    бой начат"):(L.Ru?$"Стартовая волна    <  {run.Initial} / {run.Mode.Waves.Length}  >":$"Starting wave    <  {run.Initial} / {run.Mode.Waves.Length}  >")];
                for(int i=0;i<rows.Length;i++)
                {
                    rows[i].color=i==selected?Gold:i==4 && run?.Index!=0?Muted:Color.white;
                    rows[i].text=(i==selected?">   ":"     ")+titles[i];
                }
                footer.text=notice!=""?notice:selected==4?L.T("4 / 6    Переключить волну"):L.T("Метки видны до конца рейда");
            }
        }
        if(showBots && Time.unscaledTime>=nextScan) { nextScan=Time.unscaledTime+.35f; RefreshBots(game); }
        if(points.Count==0 && bots.Count==0) return;
        var camera=GetCamera();
        var pos=player.Position;
        foreach(var m in points) Render(m,m.Position,m.Position+Vector3.up*.4f,pos,camera);
        foreach(var pair in bots)
        {
            if(!IsLiveMarkerTarget(pair.Key)) { Hide(pair.Value); continue; }
            var bot=pair.Key.GetPlayer; var b=RaidSquad.Active?.MarkerPoint(bot.ProfileId,bot.Position)??bot.Position;
            Render(pair.Value,b,b+Vector3.up*2.1f,pos,camera);
        }
    }
    private const int MaxBotMarkers = 32;

    private sealed class Marker
    {
        public RectTransform Rect = null!;
        public TextMeshProUGUI Label = null!;
        public Vector3 Position;
        public string Name = "";
        public bool TypeOnly;
    }

    internal static Camera? FindCamera()
    {
        foreach (var c in Camera.allCameras)
            if (c != null && c.isActiveAndEnabled && c.name == "FPS Camera") return c;
        var main = Camera.main;
        return main != null && main.isActiveAndEnabled ? main : null;
    }

    private Camera? GetCamera()
    {
        if (raidCamera == null || !raidCamera.isActiveAndEnabled) raidCamera = FindCamera();
        return raidCamera;
    }

    private void RecordPosition()
    {
        var p = world!.MainPlayer.Position;
        var c = GetCamera();
        // Направление взгляда камеры, а не неподтверждённое поле поворота EFT.
        float? yaw = c != null ? c.transform.eulerAngles.y : null;
        string x = p.x.ToString("F3", CultureInfo.InvariantCulture);
        string y = p.y.ToString("F3", CultureInfo.InvariantCulture);
        string z = p.z.ToString("F3", CultureInfo.InvariantCulture);
        string angle = yaw.HasValue ? yaw.Value.ToString("F3", CultureInfo.InvariantCulture) : "";
        string map = world.LocationId ?? "unknown";
        if (map=="unknown" && TarkovApplication.Exist(out var app) && app.CurrentRaidSettings != null)
            map = app.CurrentRaidSettings.LocationId ?? "unknown";
        Logger.LogInfo($"[RDT] POSITION: MAP={map}; X={x}; Y={y}; Z={z}; CAMERA_YAW={(yaw.HasValue ? angle : "unavailable")}");
        try
        {
            string path = Path.Combine(BepInEx.Paths.ConfigPath, "RaidDevTools_Positions.csv");
            Directory.CreateDirectory(BepInEx.Paths.ConfigPath);
            if (!File.Exists(path) || new FileInfo(path).Length == 0)
                File.AppendAllText(path, "utc,map,x,y,z,camera_yaw\n");
            File.AppendAllText(path, DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)
                + ",\"" + map.Replace("\"", "\"\"") + "\"," + x + "," + y + "," + z + "," + angle + "\n");
            notice=L.T("Координаты записаны в CSV");
            Logger.LogInfo("[RDT] POSITION_SAVED: " + path);
        }
        catch (Exception ex) { notice=L.T("Ошибка записи CSV. См. лог"); Logger.LogWarning("[RDT] CSV_ERROR: " + ex.Message); }
    }

    private void AddPoint()
    {
        var pos = world!.MainPlayer.Position;
        var marker = CreateMarker(L.T("ТОЧКА ") + (++pointId), new Color(0.25f, 1f, 0.95f, 1f));
        marker.Position = pos;
        points.Add(marker);
        Logger.LogInfo("[RDT] POINT_ADDED: " + marker.Name + "; " + pos.ToString());
    }

    private void EnsureOverlay()
    {
        if (overlay != null) return;
        overlay = new GameObject("RDT_Overlay", Il2CppType.Of<RectTransform>());
        var canvas = overlay.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 10000;
        canvas.scaleFactor = 1f;
        // Без GraphicRaycaster, не перехватываем ввод.
    }

    private Marker CreateMarker(string name, Color color, bool typeOnly = false)
    {
        EnsureOverlay();
        var panel = new GameObject("RDT_" + name, Il2CppType.Of<RectTransform>());
        try
        {
            panel.transform.SetParent(overlay!.transform, false);
            var rect = panel.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.zero;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = typeOnly ? new Vector2(110f, 29f) : new Vector2(220f, 58f);
            if (!typeOnly)
            {
                var image = panel.AddComponent<Image>();
                image.color = new Color(0f, 0f, 0f, 0.8f);
                image.raycastTarget = false;
            }
            var textObject = new GameObject("Label", Il2CppType.Of<RectTransform>());
            textObject.transform.SetParent(panel.transform, false);
            var textRect = textObject.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;
            var text = textObject.AddComponent<TextMeshProUGUI>();
            text.text = name;
            text.fontSize = typeOnly ? 11f : 22f;
            text.color = color;
            text.alignment = TextAlignmentOptions.Center;
            text.raycastTarget = false;
            panel.SetActive(false);
            return new Marker { Rect = rect, Label = text, Name = name, TypeOnly = typeOnly };
        }
        catch
        {
            UnityEngine.Object.Destroy(panel);
            throw;
        }
    }

    private static bool IsLiveMarkerTarget(BotOwner bot)
    {
        if (bot == null || bot.IsDead) return false;
        var player = bot.GetPlayer;
        if (player == null) return false;
        var health = player.HealthController;
        return health != null && health.IsAlive;
    }

    private void RefreshBots(LocalGame game)
    {
        var owners=game.BotsController?.Bots?.BotOwners;
        if (owners == null) { ClearBots(); return; }
        // Сохраняем не более 32 ближайших живых ботов.
        var nearest = new List<BotOwner>();
        foreach (var bot in owners)
        {
            // Проверяем и CLR-null, и уничтоженный Unity-объект.
            if (bot is null || !IsLiveMarkerTarget(bot)) continue;
            nearest.Add(bot!);
        }
        var pos = world!.MainPlayer.Position;
        nearest.Sort((a, b) => (a.Position - pos).sqrMagnitude.CompareTo((b.Position - pos).sqrMagnitude));
        if (nearest.Count > MaxBotMarkers) nearest.RemoveRange(MaxBotMarkers, nearest.Count - MaxBotMarkers);
        var wanted = new HashSet<BotOwner>(nearest);
        var stale = new List<BotOwner>();
        foreach (var entry in bots)
        {
            if (!wanted.Contains(entry.Key!) || entry.Key == null || entry.Key.IsDead || entry.Value.Rect == null)
            {
                // Dictionary не допускает CLR-null в ключах. Уничтоженный
                // Unity-объект сохраняет ссылку, необходимую для удаления метки.
                stale.Add(entry.Key!);
            }
        }
        foreach (var bot in stale)
        {
            DestroyMarker(bots[bot]);
            bots.Remove(bot);
        }
        foreach (var bot in nearest)
        {
            string type = GetBotTypeLabel(bot);
            if (!bots.TryGetValue(bot, out var marker))
                bots.Add(bot, CreateMarker(type, new Color(1f, 0.85f, 0.1f, 0.5f), typeOnly: true));
            else if (marker.Name != type)
                marker.Name = type;
        }
    }

    // Используем роль профиля, а не фракцию или текущий AI brain.
    // Сравнение строк не требует наличия всех значений WildSpawnType в данной версии EFT.
    private static string GetBotTypeLabel(BotOwner bot)
    {
        string role;
        try
        {
            var profile = bot.GetPlayer?.Profile;
            if (profile?.Info == null) return L.T("Бот");
            role = profile.Info.Settings.Role.ToString().ToLowerInvariant();
        }
        catch (NullReferenceException) { return L.T("Бот"); }

        switch (role)
        {
            case "assault":
            case "assaultgroup":
            case "cursedassault":
            case "crazyassaultevent": return L.T("Дикий");
            case "marksman": return L.T("Снайпер");
            case "pmcbear":
            case "pmcusec":
            case "bear":
            case "usec": return L.T("ЧВК");
            case "pmcbot": return L.T("Рейдер");
            case "exusec": return L.T("Отступник");
            case "bossboarsniper": return L.T("Свита");
            case "sectantpriest":
            case "ravangezryachiyevent": return L.T("Босс");
            case "sectantwarrior":
            case "sectantoni":
            case "sectantpredvestnik":
            case "sectantprizrak": return L.T("Сектант");
            case "arenafighterevent": return L.T("Контрабандист");
            case "arenafighter": return L.T("Боец арены");
            case "gifter": return L.T("Дед Мороз");
            case "shooterbtr": return L.T("БТР");
            case "peacemaker":
            case "skier": return L.T("Ивентовый");
        }
        if (role.StartsWith("infected", StringComparison.Ordinal)) return L.T("Зомби");
        if (role.StartsWith("boss", StringComparison.Ordinal)) return L.T("Босс");
        if (role.StartsWith("follower", StringComparison.Ordinal)) return L.T("Свита");
        if (role.StartsWith("sectant", StringComparison.Ordinal)) return L.T("Сектант");
        return L.T("Бот");
    }

    private static void Render(Marker m, Vector3 pos, Vector3 head, Vector3 playerPos, Camera? c)
    {
        if (m.Rect == null || m.Label == null) return;
        if (c == null) { Hide(m); return; }
        Vector3 screen = c.WorldToScreenPoint(head);
        float width = Screen.width, height = Screen.height;
        float marginX = Mathf.Min(m.TypeOnly ? 59f : 114f, width * 0.45f);
        float marginY = Mathf.Min(m.TypeOnly ? 19f : 33f, height * 0.45f);
        bool behind = screen.z <= 0f;
        bool inside = !behind && screen.x >= marginX && screen.x <= width - marginX
            && screen.y >= marginY && screen.y <= height - marginY;
        Vector2 point;
        string direction = "";
        if (inside) point = new Vector2(screen.x, screen.y);
        else
        {
            Vector3 local = c.transform.InverseTransformPoint(head);
            Vector2 d = behind ? new Vector2(local.x, local.y)
                : new Vector2(screen.x - width * 0.5f, screen.y - height * 0.5f);
            if (d.sqrMagnitude < 0.0001f) d = Vector2.down;
            float rx = Mathf.Max(1f, width * 0.5f - marginX);
            float ry = Mathf.Max(1f, height * 0.5f - marginY);
            float scale = 1f / Mathf.Max(Mathf.Abs(d.x) / rx, Mathf.Abs(d.y) / ry);
            point = new Vector2(width * 0.5f, height * 0.5f) + d * scale;
            direction = behind ? L.T(" / СЗАДИ") : Mathf.Abs(d.x) / rx >= Mathf.Abs(d.y) / ry
                ? (d.x < 0f ? L.T(" / СЛЕВА") : L.T(" / СПРАВА")) : (d.y < 0f ? L.T(" / ВНИЗ") : L.T(" / ВВЕРХ"));
        }
        m.Rect.anchoredPosition = point;
        string text = m.TypeOnly ? (inside ? m.Name : m.Name + " *") : m.Name + "\n" + Mathf.RoundToInt(Vector3.Distance(playerPos, pos)) + " m" + direction;
        if (m.Label.text != text) m.Label.text = text;
        if (!m.Rect.gameObject.activeSelf) m.Rect.gameObject.SetActive(true);
    }

    private static void Hide(Marker marker)
    {
        if (marker.Rect != null && marker.Rect.gameObject.activeSelf) marker.Rect.gameObject.SetActive(false);
    }

    private static void DestroyMarker(Marker marker)
    {
        if (marker.Rect != null) UnityEngine.Object.Destroy(marker.Rect.gameObject);
    }

    private void ClearPoints()
    {
        foreach (var m in points) DestroyMarker(m);
        points.Clear();
        Logger.LogInfo("[RDT] POINTS_CLEARED");
    }

    private void ClearBots()
    {
        foreach (var m in bots.Values) DestroyMarker(m);
        bots.Clear();
    }

}

#endif
