using UnityEngine;

namespace TowerDefence;

public sealed class WaveHUD : MonoBehaviour
{
    private WaveManager? manager;
    private GUIStyle? header;
    private GUIStyle? body;
    private GUIStyle? button;

    internal void Bind(WaveManager value) => manager = value;

    private static string L(string key)
    {
        return LocalizationManager.Get(key);
    }

    private static string F(string key, params object[] args)
    {
        return LocalizationManager.Format(key, args);
    }

    private static string FormatCountdown(int seconds) =>
        (seconds / 60).ToString("00") + ":" +
        (seconds % 60).ToString("00");

    private void OnGUI()
    {
        var m = manager;

        if (m == null || !m.IsVisible)
            return;

        if (header == null)
        {
            header = new GUIStyle(GUI.skin.label)
            {
                fontSize = 17,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };

            body = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true
            };

            button = new GUIStyle(GUI.skin.button)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold
            };
        }

        // Размер HUD зависит от ID сложности,
        // а не от её переведённого названия.
        float width = Mathf.Min(
            Screen.width - 12f,
            (m.DifficultyId == "very_hard" ||
             m.IsSecretDifficulty) ? 540f : 300f
        );

        float x = (Screen.width - width) / 2f;

        const float y = 16f;

        bool secret = m.IsSecretDifficulty;
        bool prep = m.State == WaveManager.Phase.Preparing;
        bool victory = m.State == WaveManager.Phase.Victory;

        GUI.Box(
            new Rect(
                x, y, width,
                victory ? 148f : prep ? 124f : 96f
            ),
            GUIContent.none
        );

        // Заголовок HUD
        string waveTitle = secret
            ? F("hud.wave", "?", "?")
            : F("hud.wave", m.WaveNumber, m.WaveTotal);

        GUI.Label(
            new Rect(x, y + 5, width, 25),
            waveTitle + "   |   " + m.DifficultyDisplayName,
            header
        );

        string message;

        switch (m.State)
        {
            case WaveManager.Phase.Preparing:

                message =
                    L("hud.preparing") + " • " +
                    (secret
                        ? L("hud.enemies")
                        : m.EnemyComposition) +
                    "\n" +
                    (m.SecondsLeft.HasValue
                        ? F(
                            "hud.auto_start",
                            FormatCountdown(m.SecondsLeft.Value)
                        )
                        : L("hud.unlimited"));

                break;

            case WaveManager.Phase.Spawning:

                message =
                    L("hud.spawning") + "\n" +
                    (secret
                        ? L("hud.enemies")
                        : m.EnemyComposition);

                break;

            case WaveManager.Phase.Fighting:

                message = F(
                    "hud.remaining",
                    secret
                        ? "? / ?"
                        : m.Remaining + " / " + m.EnemyCount
                );

                break;

            case WaveManager.Phase.Victory:

                message = m.WaitingForGuests
                    ? L("hud.victory_host")
                    : L("hud.victory");

                break;

            case WaveManager.Phase.Exiting:

                message = L("hud.exiting");

                break;

            case WaveManager.Phase.Defeat:

                message = L("hud.defeat");

                break;

            default:

                message = m.ErrorText;

                break;
        }

        GUI.Label(
            new Rect(x + 6, y + 32, width - 12, 57),
            message,
            body!
        );

        // Запуск следующей волны
        if (prep && GUI.Button(
            new Rect(x + 20, y + 88, width - 40, 28),
            L("hud.start"),
            button!
        ))
        {
            m.RequestStart();
        }

        // Эвакуация после победы
        if (victory)
        {
            bool wasEnabled = GUI.enabled;

            try
            {
                GUI.enabled = wasEnabled && m.CanExit;

                if (GUI.Button(
                    new Rect(
                        x + 20, y + 88,
                        width - 40, 28
                    ),
                    L("hud.extract"),
                    button!
                ))
                {
                    m.RequestVictoryExit();
                }
            }
            finally
            {
                GUI.enabled = wasEnabled;
            }

            GUI.Label(
                new Rect(
                    x + 6, y + 116,
                    width - 12, 26
                ),
                m.WaitingForGuests
                    ? L("hud.wait_guests")
                    : L("hud.extract_hint"),
                body!
            );
        }
    }
}