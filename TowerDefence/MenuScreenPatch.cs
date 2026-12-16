using EFT.UI;
using HarmonyLib;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;
using static EFT.UI.MenuScreen;

namespace TowerDefence;

[HarmonyPatch]
public static class MenuScreenPatch
{
    private static GameObject? towerDefenceButtonObject = null;
    private static MenuScreen? activeMenuScreen;

    public static MethodBase TargetMethod()
    {
        return AccessTools.Method(
            typeof(MenuScreen),
            "Show",
            new[] { typeof(MainMenuBaseScreenController) }
        );
    }

    [HarmonyPostfix]
    public static void Postfix(MenuScreen __instance)
    {
        // В рейде MenuScreen используется и для меню ESC.
        // Скрываем даже ранее созданную кнопку и не создаём новую.
        if (!RaidLauncher.CanOpenMenu)
        {
            if (towerDefenceButtonObject != null)
            {
                towerDefenceButtonObject.SetActive(false);
                RefreshLayout(towerDefenceButtonObject.transform.parent);
            }
            return;
        }

        if (__instance == null)
            return;

        CoopLink.ReturnedToMenu?.Invoke();
        activeMenuScreen = __instance;
        var originalButton = __instance._playButton;
        if (originalButton == null)
            return;

        var originalObject = originalButton.gameObject;
        var parent = originalObject.transform.parent;
        if (parent == null)
            return;

        // При возвращении в главное меню возвращаем кнопку.
        // Если игровое меню было пересоздано, создаём новую копию.
        if (towerDefenceButtonObject != null)
        {
            if (towerDefenceButtonObject.transform.parent == parent)
            {
                var existingButton = towerDefenceButtonObject.GetComponent<DefaultUIButton>();
                if (existingButton != null)
                {
                    BindClick(existingButton, __instance);
                    towerDefenceButtonObject.SetActive(true);
                    RefreshLayout(parent);
                    return;
                }
            }

            towerDefenceButtonObject.SetActive(false);
            UnityEngine.Object.Destroy(towerDefenceButtonObject);
            towerDefenceButtonObject = null;
        }

        towerDefenceButtonObject = UnityEngine.Object.Instantiate(
            originalObject, parent
        );
        towerDefenceButtonObject.name = "TowerDefenceButton";

        var newButton = towerDefenceButtonObject.GetComponent<DefaultUIButton>();
        if (newButton == null)
        {
            UnityEngine.Object.Destroy(towerDefenceButtonObject);
            towerDefenceButtonObject = null;
            return;
        }

        newButton.SetText("TOWER DEFENCE", 45, false);
        BindClick(newButton, __instance);

        // Сохраняем исходное расположение кнопки.
        var originalRect = originalObject.GetComponent<RectTransform>();
        var newRect = towerDefenceButtonObject.GetComponent<RectTransform>();

        if (originalRect != null && newRect != null)
        {
            newRect.anchoredPosition = originalRect.anchoredPosition
                + Vector2.up * (originalRect.rect.height + 140f);
        }

        towerDefenceButtonObject.transform.SetSiblingIndex(
            originalObject.transform.GetSiblingIndex() + 1
        );
        towerDefenceButtonObject.SetActive(true);
        RefreshLayout(parent);

        TowerDefencePlugin.LogInfoStatic(
            "[TowerDefence] Кнопка успешно создана!"
        );
    }

    private static void BindClick(DefaultUIButton button, MenuScreen screen)
    {
        button.OnClick.RemoveAllListeners();
        button.OnClick.AddListener(() =>
        {
            // Повторная проверка непосредственно при нажатии.
            if (!RaidLauncher.CanOpenMenu || screen == null)
                return;

            TowerDefenceMenu.Show(screen);
        });
    }

    // A real Play click creates the native lobby and its server ID.
    internal static bool OpenFikaLobby()
    {
        var screen = activeMenuScreen;
        if (!RaidLauncher.CanOpenMenu || screen == null || screen._playButton == null ||
            !screen._playButton.gameObject.activeInHierarchy)
        {
            TowerDefencePlugin.LogInfoStatic("[TD Fika] LOBBY_UNAVAILABLE");
            return false;
        }

        var play = screen._playButton;
        LocationSelectMenu.Hide();
        TowerDefenceMenu.Hide();
        TowerDefencePlugin.LogInfoStatic("[TD Fika] LOBBY_OPEN: native Play");
        play.OnClick.Invoke();
        return true;
    }

    private static void RefreshLayout(Transform parent)
    {
        if (parent is RectTransform rect &&
            parent.GetComponent<VerticalLayoutGroup>() != null)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(rect);
        }
    }
}
