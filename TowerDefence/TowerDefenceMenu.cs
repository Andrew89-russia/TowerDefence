
using System.IO;
using System.Reflection;
using EFT.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TowerDefence;

public static class TowerDefenceMenu
{
    private static GameObject? menuObject = null;
    private static Texture2D? backgroundTexture;
    private static Sprite? backgroundSprite;

    public static void Show(MenuScreen menuScreen)
    {
        if (menuObject != null)
            return;

        // Создаём основную панель
        menuObject = new GameObject(
            "TowerDefenceMenu",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image)
        );

        menuObject.transform.SetParent(menuScreen.transform, false);
        menuObject.transform.SetAsLastSibling();

        var panelRect = menuObject.GetComponent<RectTransform>();

        // Растягиваем панель на весь экран
        panelRect.anchorMin = Vector2.zero;
        panelRect.anchorMax = Vector2.one;
        panelRect.offsetMin = Vector2.zero;
        panelRect.offsetMax = Vector2.zero;

        // Загружаем собственный фон
        var background = menuObject.GetComponent<Image>();

        string pluginPath = Path.GetDirectoryName(
            Assembly.GetExecutingAssembly().Location
        ) ?? "";

        string imagePath = Path.Combine(
            pluginPath,
            "Assets",
            "TowerDefence.jpg"
        );

        background.color = new Color(0.06f, 0.11f, 0.14f, 1f);
        if (File.Exists(imagePath))
        {
            byte[] imageData = File.ReadAllBytes(imagePath);

            backgroundTexture = new Texture2D(2, 2);

            if (backgroundTexture.LoadImage(imageData))
            {
                backgroundSprite = Sprite.Create(
                    backgroundTexture,
                    new Rect(
                        0,
                        0,
                        backgroundTexture.width,
                        backgroundTexture.height
                    ),
                    new Vector2(0.5f, 0.5f)
                );

                background.sprite = backgroundSprite;
                background.color = Color.white;
                background.preserveAspect = false;

                TowerDefencePlugin.LogInfoStatic(
                    "[TowerDefence] Фоновое изображение загружено!"
                );
            }
            else
            {
                TowerDefencePlugin.LogInfoStatic(
                    "[TowerDefence] ОШИБКА: Не удалось прочитать изображение!"
                );
            }
        }
        background.raycastTarget = true;

        // Заголовок
        CreateText(
            "TOWER DEFENCE",
            menuObject.transform,
            new Vector2(0, 220),
            new Vector2(700, 100),
            55
        );

        // Кнопки меню
        CreateButton(
            LocalizationManager.Get("menu.new_game"),
            menuObject.transform,
            new Vector2(0, 70),
            () =>
            {
                LocationSelectMenu.Show(menuObject.transform);
            }
        );

        CreateButton(
            LocalizationManager.Get("menu.back"),
            menuObject.transform,
            new Vector2(0, -40),
            Hide
        );

        TowerDefencePlugin.LogInfoStatic(
            "[TowerDefence] Внутреннее меню открыто!"
        );
    }

    private static void CreateButton(
        string text,
        Transform parent,
        Vector2 position,
        UnityEngine.Events.UnityAction action
    )
    {
        var buttonObject = new GameObject(
            text,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image),
            typeof(Button)
        );

        buttonObject.transform.SetParent(parent, false);

        var rect = buttonObject.GetComponent<RectTransform>();

        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = new Vector2(500, 80);

        var image = buttonObject.GetComponent<Image>();
        image.color = new Color(0.15f, 0.15f, 0.15f, 1f);

        var button = buttonObject.GetComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(action);

        CreateText(
            text,
            buttonObject.transform,
            Vector2.zero,
            new Vector2(480, 70),
            32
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
        var textObject = new GameObject(
            "Text",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(TextMeshProUGUI)
        );

        textObject.transform.SetParent(parent, false);

        var rect = textObject.GetComponent<RectTransform>();

        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;

        var label = textObject.GetComponent<TextMeshProUGUI>();

        label.text = text;
        label.fontSize = fontSize;
        label.alignment = TextAlignmentOptions.Center;
        label.color = Color.white;
        label.raycastTarget = false;
    }

    public static void Hide()
    {
        if (menuObject == null)
            return;

        UnityEngine.Object.Destroy(menuObject);
        menuObject = null;

        TowerDefencePlugin.LogInfoStatic(
            "[TowerDefence] Внутреннее меню закрыто!"
        );
    }
}
