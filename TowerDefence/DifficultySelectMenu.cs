using System;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TowerDefence;

// Child overlay of ZoneSelectMenu. The actual raid plan comes from JSON.
public static class DifficultySelectMenu
{
    private static GameObject? root;
    private static TextMeshProUGUI? details;
    private static Button? startButton;
    private static Action<string>? onStart;
    private static string? selectedId;
    private static readonly string[] ids = { "child", "easy", "normal", "hard", "very_hard", SecretDifficultyProgress.Id };
    private static readonly string[] names = { "ДЕТСКАЯ", "ЛЁГКАЯ", "НОРМАЛЬНАЯ", "СЛОЖНАЯ", "ОЧЕНЬ СЛОЖНАЯ", "НЕВОЗМОЖНАЯ" };
    private static readonly string[] descriptions = {
        "5 волн Диких",
        "5 волн Диких",
        "3 волны Диких, 2 волны ЧВК",
        "Рейдеры, ЧВК, боссы • пауза 5 мин.",
        "Боссы и свита • пауза 5 мин.",
        "Волн: ? • Противников: ?"
    };
    private static readonly Color[] accents = {
        new Color(0.39f, 0.65f, 0.88f), new Color(0.53f, 0.76f, 0.36f),
        new Color(0.85f, 0.72f, 0.33f), new Color(0.92f, 0.55f, 0.28f),
        new Color(0.83f, 0.32f, 0.30f), new Color(0.68f, 0.38f, 0.86f)
    };
    private static readonly Image?[] backgrounds = new Image?[ids.Length];
    private static readonly DifficultyManager.Difficulty?[] plans = new DifficultyManager.Difficulty?[ids.Length];

    public static void Show(Transform parent, Action<string> callback)
    {
        if (!RaidLauncher.CanOpenMenu || root != null) return;
        selectedId = null;
        onStart = callback;
        root = new GameObject("TD_DifficultySelect", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        root.transform.SetParent(parent, false);
        root.transform.SetAsLastSibling();
        var rect = root.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        root.GetComponent<Image>().color = new Color(0.045f, 0.05f, 0.05f, 1f);
        var panel = root.transform;
        Label(panel, "ВЫБОР СЛОЖНОСТИ", 0.1f, 0.88f, 0.9f, 0.96f, 38, Color.white);
        Label(panel, "ТАМОЖНЯ  /  АНГАР", 0.1f, 0.81f, 0.9f, 0.88f, 23, new Color(.72f, .73f, .70f));
        int visibleCount = SecretDifficultyProgress.IsUnlockedForCurrentProfile() ? ids.Length : ids.Length - 1;
        float spacing = visibleCount == ids.Length ? 0.103f : 0.116f;
        for (int i = 0; i < visibleCount; i++)
        {
            int index = i;
            if (i < plans.Length)
            {
                try { plans[i] = DifficultyManager.Preview(ids[i]); }
                catch (Exception ex)
                {
                    plans[i] = null;
                    TowerDefencePlugin.LogInfoStatic("[TD Difficulty] CONFIG_ERROR: " + ids[i] + "; " + ex);
                }
            }
            bool available = i < plans.Length && plans[i] != null;
            float top = 0.79f - i * spacing;
            Button b = MakeButton(panel, ids[i], 0.06f, top - spacing + 0.017f, 0.53f, top, () => Select(index));
            backgrounds[i] = b.GetComponent<Image>();
            b.interactable = available;
            Label(b.transform, names[i], 0.03f, 0.48f, 0.97f, 0.97f, 29,
                available ? accents[i] : new Color(.55f, .55f, .55f));
            Label(b.transform, available ? (ids[i] == SecretDifficultyProgress.Id ? descriptions[i] : descriptions[i] + " • Противников: " + plans[i]!.TotalText) : (i < plans.Length ? "Ошибка конфигурации" : descriptions[i]),
                0.03f, 0.03f, 0.97f, 0.48f, 20, new Color(.74f, .75f, .73f));
        }
        details = Label(panel, "Выберите сложность", 0.56f, 0.26f, 0.95f, 0.79f, 27, Color.white);
        details.alignment = TextAlignmentOptions.Left;
        var back = MakeButton(panel, "Back", 0.06f, 0.06f, 0.30f, 0.14f, Hide);
        Label(back.transform, "НАЗАД", 0, 0, 1, 1, 27, Color.white);
        startButton = MakeButton(panel, "Start", 0.67f, 0.06f, 0.94f, 0.14f, Start);
        Label(startButton.transform, CoopLink.FikaInstalled ? "ЛОББИ FIKA" : "НАЧАТЬ ИГРУ", 0, 0, 1, 1, 27, Color.white);
        if (CoopLink.FikaInstalled)
            Label(panel, "ЧВК  •  Таможня  •  Хост задаёт сложность", .31f, .059f, .66f, .145f, 18, Color.white);
        startButton.interactable = false;
        if (plans[0] != null) Select(0);
        else if (plans[1] != null) Select(1);
        else if (plans[2] != null) Select(2);
        else if (plans[3] != null) Select(3);
        else if (plans[4] != null) Select(4);
        else if (plans[5] != null) Select(5);
        else details.text = "Нет доступных сложностей.\nПроверьте Difficulties.json.";
        TowerDefencePlugin.LogInfoStatic("[TD Difficulty] MENU_OPEN");
    }

    private static void Select(int i)
    {
        if (root == null || !RaidLauncher.CanOpenMenu || i < 0 || i >= plans.Length || plans[i] == null) return;
        var plan = plans[i]!;
        selectedId = plan.Id;
        for (int j = 0; j < backgrounds.Length; j++)
            if (backgrounds[j] != null)
                backgrounds[j]!.color = j == i ? new Color(.20f, .25f, .19f) : new Color(.13f, .14f, .14f);
        if (details != null)
            details.text = plan.Id == SecretDifficultyProgress.Id
                ? plan.Name.ToUpperInvariant() + "\n\n" +
                    "Волн: ?\nПротивников: ?\nПо волнам: ?\n\n" +
                    "ИИ: ?\nВремя: ?\nАвтозапуск между волнами: ?\n" +
                    "Запуск волн: F10 или кнопка\n\n" +
                    "После победы: выход по F11 или кнопке."
                : plan.Name.ToUpperInvariant() + "\n\n" +
                "Волн: " + plan.Waves!.Count + "\n" +
                "Противников: " + plan.TotalText + "\n" +
                "По волнам:\n" + string.Join("\n", plan.Waves!.Select((w, j) => (j + 1) + ". " + w.Composition)) + "\n\n" +
                "ИИ: " + plan.BotLevel + "\n" +
                "Автозапуск между волнами: " + (plan.AutoStartSeconds.HasValue ? (plan.AutoStartSeconds.Value / 60).ToString("00") + ":" + (plan.AutoStartSeconds.Value % 60).ToString("00") : "нет") + "\n" +
                "Запуск волн: F10 или кнопка\n\n" +
                "После победы: выход по F11 или кнопке.";
        if (startButton != null) startButton.interactable = true;
        TowerDefencePlugin.LogInfoStatic("[TD Difficulty] SELECTED: " + selectedId);
    }

    private static void Start()
    {
        if (root == null || selectedId == null || !RaidLauncher.CanOpenMenu || onStart == null) return;
        // Validate again before entering the native loading screen.
        try { DifficultyManager.Preview(selectedId); }
        catch (Exception ex)
        {
            if (details != null) details.text = "Ошибка конфигурации. См. лог.";
            TowerDefencePlugin.LogInfoStatic("[TD Difficulty] CONFIG_ERROR: " + ex);
            return;
        }
        if (CoopLink.FikaInstalled && CoopLink.Open == null)
        {
            if (details != null) details.text = "Fika найдена. Модуль TowerDefence.Fika не загружен. Проверьте LogOutput.log.";
            return;
        }
        var callback = onStart;
        string id = selectedId;
        callback(id);
    }

    internal static void Message(string text)
    {
        if (details != null) details.text = text;
    }

    public static void Hide()
    {
        if (root != null) { root.SetActive(false); UnityEngine.Object.Destroy(root); }
        root = null;
        details = null;
        startButton = null;
        onStart = null;
        selectedId = null;
        Array.Clear(backgrounds, 0, backgrounds.Length);
        Array.Clear(plans, 0, plans.Length);
    }

    private static void Place(RectTransform r, float l, float b, float right, float top)
    {
        r.anchorMin = new Vector2(l, b);
        r.anchorMax = new Vector2(right, top);
        r.offsetMin = r.offsetMax = Vector2.zero;
    }
    private static Button MakeButton(Transform parent, string name, float l, float b, float r, float t, UnityEngine.Events.UnityAction click)
    {
        var obj = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        obj.transform.SetParent(parent, false);
        Place(obj.GetComponent<RectTransform>(), l, b, r, t);
        var image = obj.GetComponent<Image>();
        image.color = new Color(.13f, .14f, .14f);
        var button = obj.GetComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(click);
        return button;
    }
    private static TextMeshProUGUI Label(Transform parent, string text, float l, float b, float r, float t, float size, Color color)
    {
        var obj = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        obj.transform.SetParent(parent, false);
        Place(obj.GetComponent<RectTransform>(), l, b, r, t);
        var label = obj.GetComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = size;
        label.enableAutoSizing = true;
        label.fontSizeMin = 14;
        label.fontSizeMax = size;
        label.alignment = TextAlignmentOptions.Center;
        label.color = color;
        label.raycastTarget = false;
        return label;
    }
}
