using UnityEngine;

namespace TowerDefence;

// Diagnostic IMGUI HUD. F10 starts a wave; F11 extracts after victory.
public sealed class WaveHUD : MonoBehaviour
{
    private WaveManager? manager;
    private GUIStyle? header;
    private GUIStyle? body;
    private GUIStyle? button;
    internal void Bind(WaveManager value) => manager = value;
    private static string FormatCountdown(int seconds) =>
        (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00");

    private void OnGUI()
    {
        var m = manager;
        if (m == null || !m.IsVisible) return;
        if (header == null)
        {
            header = new GUIStyle(GUI.skin.label) { fontSize = 17, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            body = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            button = new GUIStyle(GUI.skin.button) { fontSize = 14, fontStyle = FontStyle.Bold };
        }
        float width = Mathf.Min(Screen.width - 12f, (m.DifficultyName == "Очень сложная" || m.IsSecretDifficulty) ? 540f : 300f);
        float x = (Screen.width - width) / 2f;
        const float y = 16f;
        bool secret = m.IsSecretDifficulty;
        bool prep = m.State == WaveManager.Phase.Preparing;
        bool victory = m.State == WaveManager.Phase.Victory;
        GUI.Box(new Rect(x, y, width, victory ? 148f : prep ? 124f : 96f), GUIContent.none);
        GUI.Label(new Rect(x, y + 5, width, 25), (secret ? "ВОЛНА ? / ?" : "ВОЛНА " + m.WaveNumber + " / " + m.WaveTotal) + "   |   " + m.DifficultyName, header);
        string message;
        switch (m.State)
        {
            case WaveManager.Phase.Preparing:
                message = "Подготовка • " + (secret ? "Противники: ?" : m.EnemyComposition) + "\n" +
                    (m.SecondsLeft.HasValue ? "Автозапуск: " + FormatCountdown(m.SecondsLeft.Value) : "Время не ограничено"); break;
            case WaveManager.Phase.Spawning: message = "Создание противников…\n" + (secret ? "Противники: ?" : m.EnemyComposition); break;
            case WaveManager.Phase.Fighting: message = "Осталось врагов: " + (secret ? "? / ?" : m.Remaining + " / " + m.EnemyCount); break;
            case WaveManager.Phase.Victory: message = m.WaitingForGuests
                ? "ПОБЕДА! Сначала выходят гости.\nХост выходит последним."
                : "ПОБЕДА! Все волны пройдены.\nЭвакуация доступна."; break;
            case WaveManager.Phase.Exiting: message = "Завершение рейда…"; break;
            case WaveManager.Phase.Defeat: message = "ПОРАЖЕНИЕ"; break;
            default: message = m.ErrorText; break;
        }
        GUI.Label(new Rect(x + 6, y + 32, width - 12, 57), message, body!);
        if (prep && GUI.Button(new Rect(x + 20, y + 88, width - 40, 28), "НАЧАТЬ ВОЛНУ [F10]", button!))
            m.RequestStart();
        if (victory)
        {
            bool wasEnabled = GUI.enabled;
            try
            {
                GUI.enabled = wasEnabled && m.CanExit;
                if (GUI.Button(new Rect(x + 20, y + 88, width - 40, 28), "ПОКИНУТЬ РЕЙД [F11]", button!))
                    m.RequestVictoryExit();
            }
            finally { GUI.enabled = wasEnabled; }
            GUI.Label(new Rect(x + 6, y + 116, width - 12, 26), m.WaitingForGuests ? "Ждём отключения гостей" : "F11 или кнопка при свободном курсоре", body!);
        }
    }
}
