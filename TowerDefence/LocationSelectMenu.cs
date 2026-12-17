using System.IO;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TowerDefence;

public static class LocationSelectMenu
{
    private static GameObject? menuObject;
    private static Image? mapImage;
    private static Button? nextButton;
    private static string? loadedImageName;

    // Ресурсы изображения карты
    private static Texture2D? mapTexture;
    private static Sprite? mapSprite;

    private static int selectedLocation = 0;

    private class Location
    {
        public string Name;
        public string Image;
        public bool Available;

        public Location(string name, string image, bool available)
        {
            Name = name;
            Image = image;
            Available = available;
        }
    }

    private static readonly Location[] locations =
    {
        new("ТАМОЖНЯ", "Customs.jpg", true),
    };

    public static void Show(Transform parent)
    {
        if (menuObject != null)
            return;

        menuObject = new GameObject(
            "LocationSelectMenu",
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
        background.color = new Color(0.04f, 0.04f, 0.04f, 1f);

        CreateText(
            LocalizationManager.Get("location.title"),
            menuObject.transform,
            new Vector2(-450, 350),
            new Vector2(700, 80),
            42
        );

        CreateText(
            LocalizationManager.Get("location.available"),
            menuObject.transform,
            new Vector2(650, 350),
            new Vector2(500, 60),
            30
        );

        // Область изображения карты
        var imageObject = new GameObject(
            "MapPreview",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image)
        );

        imageObject.transform.SetParent(menuObject.transform, false);

        var imageRect = imageObject.GetComponent<RectTransform>();

        imageRect.anchorMin = new Vector2(0.5f, 0.5f);
        imageRect.anchorMax = new Vector2(0.5f, 0.5f);
        imageRect.pivot = new Vector2(0.5f, 0.5f);
        imageRect.anchoredPosition = new Vector2(-450, 30);
        imageRect.sizeDelta = new Vector2(950, 570);

        mapImage = imageObject.GetComponent<Image>();
        mapImage.color = new Color(0.15f, 0.15f, 0.15f, 1f);
        mapImage.preserveAspect = true;

        // Список карт
        float startY = 250;

        for (int i = 0; i < locations.Length; i++)
        {
            int index = i;

            CreateButton(
                LocalizationManager.Get("location.customs"),
                menuObject.transform,
                new Vector2(650, startY - i * 85),
                () => SelectLocation(index)
            );
        }

        CreateButton(
            LocalizationManager.Get("menu.back"),
            menuObject.transform,
            new Vector2(-350, -370),
            Hide
        );

        nextButton = CreateButton(
            LocalizationManager.Get("menu.next"),
            menuObject.transform,
            new Vector2(350, -370),
            Next
        );

        SelectLocation(selectedLocation);

        TowerDefencePlugin.LogInfoStatic(
            "[TowerDefence] Меню выбора локации открыто!"
        );
    }

    private static void SelectLocation(int index)
    {
        if (index < 0 || index >= locations.Length)
            return;

        selectedLocation = index;
        loadedImageName = null;

        var location = locations[index];

        if (nextButton != null)
            nextButton.interactable = false;

        string pluginPath = Path.GetDirectoryName(
            Assembly.GetExecutingAssembly().Location
        ) ?? "";

        string imagePath = Path.Combine(
            pluginPath,
            "Assets",
            "Maps",
            location.Image
        );

        // Поддерживаем оба имени подготовленного изображения Таможни.
        if (index == 0 && !File.Exists(imagePath))
        {
            string alternatePath = Path.Combine(
                pluginPath, "Assets", "Maps", "Customs_Unity.jpg"
            );
            if (File.Exists(alternatePath))
                imagePath = alternatePath;
        }

        if (index == 0 && !File.Exists(imagePath))
            imagePath = Path.Combine(pluginPath, "Assets", "Maps", "HangarPlan.jpg");

        TowerDefencePlugin.LogInfoStatic(
            "[TowerDefence] Загрузка карты: " + location.Name
        );

        TowerDefencePlugin.LogInfoStatic(
            "[TowerDefence] Путь к изображению: " + imagePath
        );

        if (mapImage == null)
        {
            TowerDefencePlugin.LogInfoStatic(
                "[TowerDefence] ОШИБКА: mapImage отсутствует!"
            );
            return;
        }

        // Удаляем предыдущее изображение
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

        mapImage.color = new Color(0.15f, 0.15f, 0.15f, 1f);

        // Проверяем существование файла
        if (!File.Exists(imagePath))
        {
            TowerDefencePlugin.LogInfoStatic(
                "[TowerDefence] ОШИБКА: Файл не найден!"
            );
            return;
        }

        try
        {
            byte[] imageData = File.ReadAllBytes(imagePath);

            mapTexture = new Texture2D(2, 2);

            if (!mapTexture.LoadImage(imageData))
            {
                TowerDefencePlugin.LogInfoStatic(
                    "[TowerDefence] ОШИБКА: LoadImage не смог загрузить изображение!"
                );

                UnityEngine.Object.Destroy(mapTexture);
                mapTexture = null;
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
            mapImage.preserveAspect = true;
            loadedImageName = Path.GetFileName(imagePath);

            if (nextButton != null)
                nextButton.interactable = location.Available;

            TowerDefencePlugin.LogInfoStatic(
                "[TowerDefence] ИЗОБРАЖЕНИЕ УСПЕШНО ЗАГРУЖЕНО! "
                + mapTexture.width + "x" + mapTexture.height
            );
        }
        catch (System.Exception ex)
        {
            mapImage.sprite = null;
            loadedImageName = null;
            if (nextButton != null)
                nextButton.interactable = false;
            TowerDefencePlugin.LogInfoStatic(
                "[TowerDefence] ОШИБКА ЗАГРУЗКИ: " + ex
            );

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
        }
    }

    private static void Next()
    {
        if (menuObject == null || mapSprite == null || loadedImageName == null)
            return;

        var location = locations[selectedLocation];

        if (!location.Available)
            return;

        TowerDefencePlugin.LogInfoStatic(
            "[TowerDefence] Переход к выбору игровой зоны: " + location.Name
        );

        ZoneSelectMenu.Show(menuObject.transform, location.Name, "HangarPlan.jpg");
    }

    private static Button CreateButton(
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
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = new Vector2(480, 70);

        var image = obj.GetComponent<Image>();
        image.color = new Color(0.16f, 0.16f, 0.16f, 1f);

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

        return button;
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
        rect.pivot = new Vector2(0.5f, 0.5f);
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
        ZoneSelectMenu.Hide();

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
        nextButton = null;
        loadedImageName = null;
    }
}
