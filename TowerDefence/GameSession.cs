namespace TowerDefence;

// Подтверждённые параметры будущего рейда.
public sealed class GameSessionSettings
{
    // Внутренние идентификаторы мода, не идентификаторы рейда EFT.
    public string LocationId { get; }
    public string LocationName { get; }
    public string ZoneId { get; }
    public string ZoneName { get; }
    public string DifficultyId { get; }

    // Файл конфигурации выбранной игровой зоны.
    public string ZoneConfigFile => (LocationId, ZoneId) switch
    {
        ("customs", "hangar") => "Customs_Hangar.json",
        ("customs", "dormitories") => "Customs_Dormitories.json",
        _ => string.Empty
    };

    // Проверяем наличие поддерживаемой зоны.
    public bool IsSupportedZone =>
        !string.IsNullOrEmpty(ZoneConfigFile);

    // Координаты прямоугольника интерфейса, НЕ мировые координаты EFT.
    public float ZoneX { get; }
    public float ZoneY { get; }
    public float ZoneWidth { get; }
    public float ZoneHeight { get; }

    // Желаемые параметры. Пока не подключены к механикам игры.
    public bool EnableDefaultBots { get; } = false;
    public bool EnableRandomLoot { get; } = false;

    public GameSessionSettings(
        string locationId,
        string locationName,
        string zoneId,
        string zoneName,
        float zoneX,
        float zoneY,
        float zoneWidth,
        float zoneHeight,
        string difficultyId = "child"
    )
    {
        LocationId = locationId;
        LocationName = locationName;
        ZoneId = zoneId;
        ZoneName = zoneName;
        ZoneX = zoneX;
        ZoneY = zoneY;
        ZoneWidth = zoneWidth;
        ZoneHeight = zoneHeight;
        DifficultyId = difficultyId;
    }
}

public static class GameSession
{
    // null — параметры ещё не подтверждены или выбор отменён.
    public static GameSessionSettings? Current { get; private set; }

    public static bool IsReady => Current != null;

    public static void Confirm(GameSessionSettings settings)
    {
        Current = settings;

        TowerDefencePlugin.LogInfoStatic(
            "[TowerDefence] Локация: " + settings.LocationName
            + "; зона: " + settings.ZoneName
            + "; конфигурация: " + settings.ZoneConfigFile
            + "; сложность: " + settings.DifficultyId
            + "; стандартные боты: " + settings.EnableDefaultBots
            + "; случайный лут: " + settings.EnableRandomLoot
        );
    }

    public static void Clear()
    {
        if (Current == null)
            return;

        Current = null;
        TowerDefencePlugin.LogInfoStatic(
            "[TowerDefence] Параметры игровой сессии сброшены!"
        );
    }
}
