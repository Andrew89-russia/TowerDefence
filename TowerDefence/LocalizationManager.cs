using System;
using System.IO;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace TowerDefence;

internal static class LocalizationManager
{
    private static string? loadedLanguage;

    private static Dictionary<string, string> translations = new();
    private static Dictionary<string, string> fallbackTranslations = new();

    // Определяем язык, выбранный в Таркове
    public static string GameLanguage =>
        EFT.LocalizationManager.Instance.Culture;

    // Определяем язык нашего мода
    public static string CurrentLanguage =>
        string.Equals(GameLanguage, "ru", StringComparison.OrdinalIgnoreCase)
            ? "ru"
            : "en";

    // Загружаем словарь из JSON
    private static Dictionary<string, string> LoadDictionary(string language)
    {
        string path = Path.Combine(
            Path.GetDirectoryName(
                typeof(TowerDefencePlugin).Assembly.Location
            )!,
            "Assets",
            "Localization",
            language + ".json"
        );

        try
        {
            return JsonConvert.DeserializeObject<Dictionary<string, string>>(
                File.ReadAllText(path)
            ) ?? new Dictionary<string, string>();
        }
        catch (Exception ex)
        {
            TowerDefencePlugin.LogInfoStatic(
                "[TD Localization] LOAD_ERROR: " + path + " | " + ex.Message
            );

            return new Dictionary<string, string>();
        }
    }

    // Обновляем словари при изменении языка
    public static void Refresh()
    {
        string language = CurrentLanguage;

        if (loadedLanguage == language)
            return;

        fallbackTranslations = LoadDictionary("en");

        translations = language == "en"
            ? fallbackTranslations
            : LoadDictionary(language);

        loadedLanguage = language;

        TowerDefencePlugin.LogInfoStatic(
            "[TD Localization] Game: " + GameLanguage +
            " | Mod: " + language +
            " | Keys: " + translations.Count
        );
    }

    // Получаем переведённый текст
    public static string Get(string key)
    {
        Refresh();

        if (translations.TryGetValue(key, out string? value))
            return value;

        if (fallbackTranslations.TryGetValue(key, out value))
            return value;

        return key;
    }

    // Получаем текст с подстановкой переменных
    public static string Format(string key, params object[] args)
    {
        return string.Format(Get(key), args);
    }
}