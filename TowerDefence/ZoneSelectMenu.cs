using System.IO;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TowerDefence;

public static class ZoneSelectMenu
{
    private static GameObject? menuObject;

    private static Image? mapImage;
    private static Image? zoneImage;

    private static Texture2D? mapTexture;
    private static Sprite? mapSprite;

    private static int selectedZone = -1;
    private static string hangarImageName = "HangarPlan.jpg";

    // Положение игровой зоны
    private static float zoneX = -258.89f;
    private static float zoneY = 11.90f;

    // Размер игровой зоны
    private static float zoneWidth = 33.38f;
    private static float zoneHeight = 72.75f;

    public static void Show(
        Transform parent,
        string locationName,
        string imageName
    )
    {
        if (menuObject != null)
            return;

        hangarImageName = imageName;
        bool schematic = imageName == "HangarPlan.jpg";
        zoneX = schematic ? -175f : -258.89f;
        zoneY = schematic ? 0f : 11.90f;
        zoneWidth = schematic ? 34f : 33.38f;
        zoneHeight = schematic ? 34f : 72.75f;
        selectedZone = -1;
        GameSession.Clear();

        // Создаём основную панель
        menuObject = new GameObject(
            "ZoneSelectMenu",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image)
        );

        menuObject.transform.SetParent(parent, false);
        menuObject.transform.SetAsLastSibling();

        var root = menuObject.GetComponent<RectTransform>();

        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = Vector2.zero;
        root.offsetMax = Vector2.zero;

        var background = menuObject.GetComponent<Image>();

        background.color = new Color(
            0.04f, 0.04f, 0.04f, 1f
        );

        // Заголовок меню
        CreateText(
            LocalizationManager.Get("zone.title"),
            menuObject.transform,
            new Vector2(-450, 350),
            new Vector2(900, 80),
            42
        );

        // Название выбранной локации
        CreateText(
            LocalizationManager.Get("location.customs"),
            menuObject.transform,
            new Vector2(650, 350),
            new Vector2(500, 60),
            32
        );

        // Создаём область карты
        var imageObject = new GameObject(
            "MapPreview",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image)
        );

        imageObject.transform.SetParent(
            menuObject.transform, false
        );

        var imageRect = imageObject.GetComponent<RectTransform>();

        imageRect.anchorMin = new Vector2(0.5f, 0.5f);
        imageRect.anchorMax = new Vector2(0.5f, 0.5f);
        imageRect.pivot = new Vector2(0.5f, 0.5f);

        imageRect.anchoredPosition = new Vector2(-450, 30);
        imageRect.sizeDelta = new Vector2(950, 570);

        mapImage = imageObject.GetComponent<Image>();

        mapImage.color = new Color(
            0.15f, 0.15f, 0.15f, 1f
        );

        mapImage.preserveAspect = true;

        // Загружаем выбранную карту
        LoadMap(imageName);

        // Игровые зоны Таможни
        if (locationName == "ТАМОЖНЯ")
        {
            CreateButton(
                LocalizationManager.Get("zone.hangar"),
                menuObject.transform,
                new Vector2(650, 250),
                () => SelectZone(0)
            );

            CreateButton(
                LocalizationManager.Get("zone.dormitories"),
                menuObject.transform,
                new Vector2(650, 160),
                () => SelectZone(1)
            );
        }

        // Кнопка возвращения
        CreateButton(
            LocalizationManager.Get("menu.back"),
            menuObject.transform,
            new Vector2(-350, -370),
            Hide
        );

        // Кнопка продолжения
        CreateButton(
            LocalizationManager.Get("menu.next"),
            menuObject.transform,
            new Vector2(350, -370),
            Next
        );

        TowerDefencePlugin.LogInfoStatic(
            "[TowerDefence] Меню выбора зоны открыто: "
            + locationName
        );
    }

    private static void LoadMap(string imageName)
    {
        if (mapImage == null)
            return;

        string pluginPath = Path.GetDirectoryName(
            Assembly.GetExecutingAssembly().Location
        ) ?? "";

        string imagePath = Path.Combine(
            pluginPath,
            "Assets",
            "Maps",
            imageName
        );

        if (!File.Exists(imagePath))
        {
            TowerDefencePlugin.LogInfoStatic(
                "[TowerDefence] Карта не найдена: " + imagePath
            );

            return;
        }

        try
        {
            byte[] imageData = File.ReadAllBytes(imagePath);

            mapTexture = new Texture2D(2, 2);

            if (!mapTexture.LoadImage(imageData))
            {
                UnityEngine.Object.Destroy(mapTexture);
                mapTexture = null;

                TowerDefencePlugin.LogInfoStatic(
                    "[TowerDefence] Ошибка загрузки карты!"
                );

                return;
            }

            mapSprite = Sprite.Create(
                mapTexture,
                new Rect(
                    0,
                    0,
                    mapTexture.width,
                    mapTexture.height
                ),
                new Vector2(0.5f, 0.5f)
            );

            mapImage.sprite = mapSprite;
            mapImage.color = Color.white;

            // Подгоняем область карты под пропорции изображения
            float scale = Mathf.Min(
                950f / mapTexture.width,
                570f / mapTexture.height
            );

            mapImage.rectTransform.sizeDelta = new Vector2(
                mapTexture.width * scale,
                mapTexture.height * scale
            );

            TowerDefencePlugin.LogInfoStatic(
                "[TowerDefence] Карта игровой зоны загружена!"
            );
        }
        catch (System.Exception ex)
        {
            TowerDefencePlugin.LogInfoStatic(
                "[TowerDefence] Ошибка загрузки карты: " + ex
            );
        }
    }

    private static void SelectZone(int index)
    {
        if (menuObject == null || mapImage == null)
            return;

        if (index != 0 && index != 1)
            return;

        if (selectedZone == index && mapSprite != null)
            return;

        GameSession.Clear();
        selectedZone = -1;

        // Освобождаем предыдущее изображение.
        mapImage.sprite = null;

        if (mapSprite != null)
        {
            UnityEngine.Object.Destroy(mapSprite);
            mapSprite = null;
        }

        if (mapTexture != null)
        {
            UnityEngine.Object.Destroy(mapTexture);
            mapTexture = null;
        }

        string imageName = index == 0
            ? hangarImageName
            : "DormitoriesPlan.jpg";

        LoadMap(imageName);

        if (mapSprite == null)
        {
            TowerDefencePlugin.LogInfoStatic(
                "[TowerDefence] Не удалось загрузить схему: "
                + imageName
            );

            return;
        }

        selectedZone = index;

        string zoneName = index == 0
            ? LocalizationManager.Get("zone.hangar")
            : LocalizationManager.Get("zone.dormitories");

        TowerDefencePlugin.LogInfoStatic(
            "[TowerDefence] Выбрана игровая зона: "
            + zoneName
        );
    }

    private static void UpdateZone()
    {
        if (mapImage == null || mapSprite == null)
            return;

        if (zoneImage == null)
        {
            var zoneObject = new GameObject(
                "GameZone",
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(Image)
            );

            zoneObject.transform.SetParent(
                mapImage.transform, false
            );

            zoneImage = zoneObject.GetComponent<Image>();

            zoneImage.color = new Color(
                1f, 0f, 0f, 0.35f
            );

            zoneImage.raycastTarget = false;
        }

        var rect = zoneImage.rectTransform;

        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);

        rect.anchoredPosition = new Vector2(
            zoneX,
            zoneY
        );

        rect.sizeDelta = new Vector2(
            zoneWidth,
            zoneHeight
        );

        zoneImage.gameObject.SetActive(
            selectedZone == 0
        );
    }

    private static void Next()
    {
        // Не перезаписываем активную сессию, даже если меню осталось открытым.
        if (!RaidLauncher.CanOpenMenu)
            return;

        if (selectedZone == -1 || mapSprite == null)
        {
            TowerDefencePlugin.LogInfoStatic(
                "[TowerDefence] Сначала выберите игровую зону!"
            );

            return;
        }

        // Доступные игровые зоны Таможни.
        if (selectedZone != 0 && selectedZone != 1)
            return;

        if (menuObject == null) return;
        string zoneId = selectedZone == 0
            ? "hangar"
            : "dormitories";

        DifficultySelectMenu.Show(
            menuObject.transform,
            StartWithDifficulty,
            zoneId
        );
    }

    private static void StartWithDifficulty(string difficultyId)
    {
        if (!RaidLauncher.CanOpenMenu ||
            menuObject == null ||
            (selectedZone != 0 && selectedZone != 1))
            return;

        string zoneId = selectedZone == 0
            ? "hangar"
            : "dormitories";

        string zoneName = selectedZone == 0
            ? "АНГАР"
            : "ОБЩЕЖИТИЯ";

        GameSession.Confirm(new GameSessionSettings(
            "customs",
            "ТАМОЖНЯ",
            zoneId,
            zoneName,
            zoneX,
            zoneY,
            zoneWidth,
            zoneHeight,
            difficultyId
        ));

        TowerDefencePlugin.LogInfoStatic(
            "[TD Difficulty] CONFIRMED: "
            + difficultyId
            + "; zone=" + zoneId
        );

        _ = RaidLauncher.LaunchAsync();
    }

    private static void CreateButton(
        string text,
        Transform parent,
        Vector2 position,
        UnityEngine.Events.UnityAction action
    )
    {
        var obj = new GameObject(
            text,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image),
            typeof(Button)
        );

        obj.transform.SetParent(parent, false);

        var rect = obj.GetComponent<RectTransform>();

        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = new Vector2(480, 70);

        var image = obj.GetComponent<Image>();

        image.color = new Color(
            0.16f, 0.16f, 0.16f, 1f
        );

        var button = obj.GetComponent<Button>();

        button.targetGraphic = image;
        button.onClick.AddListener(action);

        CreateText(
            text,
            obj.transform,
            Vector2.zero,
            new Vector2(460, 65),
            27
        );
    }

    private static void CreateText(
        string text,
        Transform parent,
        Vector2 position,
        Vector2 size,
        float fontSize
    )
    {
        var obj = new GameObject(
            "Text",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(TextMeshProUGUI)
        );

        obj.transform.SetParent(parent, false);

        var rect = obj.GetComponent<RectTransform>();

        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;

        var label = obj.GetComponent<TextMeshProUGUI>();

        label.text = text;
        label.fontSize = fontSize;
        label.alignment = TextAlignmentOptions.Center;
        label.color = Color.white;
        label.raycastTarget = false;
    }

    public static void Hide()
    {
        DifficultySelectMenu.Hide();
        if (menuObject == null)
            return;

        if (mapImage != null)
            mapImage.sprite = null;

        if (mapSprite != null)
        {
            UnityEngine.Object.Destroy(mapSprite);
            mapSprite = null;
        }

        if (mapTexture != null)
        {
            UnityEngine.Object.Destroy(mapTexture);
            mapTexture = null;
        }

        UnityEngine.Object.Destroy(menuObject);

        menuObject = null;
        mapImage = null;
        zoneImage = null;

        selectedZone = -1;
        GameSession.Clear();

        TowerDefencePlugin.LogInfoStatic(
            "[TowerDefence] Меню выбора зоны закрыто!"
        );
    }
}
