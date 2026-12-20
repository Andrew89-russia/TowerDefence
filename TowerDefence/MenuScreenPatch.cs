using EFT;
using EFT.Bots;
using EFT.UI;
using HarmonyLib;
using JsonType;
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

    private static string lastMenuDebug = "";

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
        if (__instance == null)
            return;

        activeMenuScreen = __instance;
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

        RaidLauncher.ClearPendingSolo();
        CoopLink.ReturnedToMenu?.Invoke();

        EnsureButton(__instance);
    }

    private static void EnsureButton(MenuScreen __instance)
    {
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

    internal static void CheckButton()
    {
        var screen = activeMenuScreen;

        string worldType = "NULL";

        if (global::Comfort.Common.Singleton<GameWorld>.Instantiated)
        {
            var world = global::Comfort.Common.Singleton<GameWorld>.Instance;

            if (world != null)
                worldType = world.GetType().FullName ?? "Unknown";
        }

        string debug =
            "[TD Menu] DEBUG:" +
            " World=" + worldType +
            " | IsLaunching=" + RaidLauncher.IsLaunching +
            " | IsRaidActive=" + RaidLauncher.IsRaidActive +
            " | CanOpenMenu=" + RaidLauncher.CanOpenMenu +
            " | ScreenExists=" + (screen != null) +
            " | ScreenActive=" +
            (screen != null && screen.gameObject.activeInHierarchy) +
            " | PlayButtonActive=" +
            (screen != null &&
             screen._playButton != null &&
             screen._playButton.gameObject.activeInHierarchy) +
            " | TDExists=" + (towerDefenceButtonObject != null) +
            " | TDActive=" +
            (towerDefenceButtonObject != null &&
             towerDefenceButtonObject.activeInHierarchy);

        if (lastMenuDebug != debug)
        {
            lastMenuDebug = debug;
            TowerDefencePlugin.LogInfoStatic(debug);
        }

        if (screen == null)
            return;

        // Запрещаем кнопку во время рейда.
        if (!RaidLauncher.CanOpenMenu)
        {
            if (towerDefenceButtonObject != null &&
                towerDefenceButtonObject.activeSelf)
            {
                towerDefenceButtonObject.SetActive(false);
                RefreshLayout(towerDefenceButtonObject.transform.parent);
            }

            return;
        }

        // Проверяем, что главное меню действительно открыто.
        if (!screen.gameObject.activeInHierarchy)
            return;

        var playButton = screen._playButton;

        if (playButton == null ||
            !playButton.gameObject.activeInHierarchy)
            return;

        var parent = playButton.transform.parent;

        if (parent == null)
            return;

        // Если кнопка существует и отображается,
        // никаких дополнительных действий не требуется.
        if (towerDefenceButtonObject != null &&
            towerDefenceButtonObject.activeInHierarchy &&
            towerDefenceButtonObject.transform.parent == parent)
            return;

        // Восстанавливаем или пересоздаём кнопку.
        EnsureButton(screen);

        if (towerDefenceButtonObject != null &&
            towerDefenceButtonObject.activeInHierarchy)
        {
            TowerDefencePlugin.LogInfoStatic(
                "[TD Menu] BUTTON_RECOVERED"
            );
        }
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
        return OpenInsurance(false);
    }

    internal static bool OpenInsurance(bool solo)
    {
        if (!RaidLauncher.CanOpenMenu)
            return false;

        if (!TarkovApplication.Exist(out var application))
            return false;

        if (!application.TryGetLocationById("bigmap", out var location))
            return false;

        var operation = AccessTools.Field(
            typeof(TarkovApplication),
            "_menuOperation"
        )?.GetValue(application) as MainMenuShowOperation;

        if (operation == null)
        {
            TowerDefencePlugin.LogInfoStatic(
                "[TD Insurance] MENU_OPERATION_NOT_FOUND"
            );

            return false;
        }

        var settings = operation.raidSettings_0;
        var offlineSettings = operation.raidSettings_1;

        settings.Side = ESideType.Pmc;
        settings.SelectedLocation = location;
        settings.SelectedDateTime = EDateTime.CURR;
        settings.RaidMode = solo
            ? ERaidMode.Local
            : ERaidMode.Online;
        settings.IsPveOffline = false;
        settings.KeyId = null;

        offlineSettings.Side = ESideType.Pmc;
        offlineSettings.SelectedLocation = location;
        offlineSettings.SelectedDateTime = EDateTime.CURR;

        if (solo)
        {
            offlineSettings.RaidMode = ERaidMode.Local;
        }

        LocationSelectMenu.Hide();
        TowerDefenceMenu.Hide();

        operation.method_49();
        operation.method_51();

        TowerDefencePlugin.LogInfoStatic(
            "[TD Insurance] INSURANCE_OPEN: bigmap"
        );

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
