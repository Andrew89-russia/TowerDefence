namespace TowerDefence;

// Coordinates are fractions of the map image measured from the top left.
internal sealed record DefenceZone(string Name, string Plan, string Config, float X, float Y);
internal sealed record Location(string Name, string Map, params DefenceZone[] Zones)
{
    internal bool Available => Zones.Length > 0;
    internal static readonly Location[] All =
    [
        new("ТАМОЖНЯ", "Customs.jpg",
            new DefenceZone("Ангар", "HangarPlan.jpg", "Customs_Hangar.json", 875f/1024, 154f/538),
            new DefenceZone("Общежития", "DormitoriesPlan.jpg", "Customs_Dormitories.json", 472f/1024, 426f/538)),
        new("ЛЕС", "Woods.jpg"),
        new("ЗАВОД", "Factory.jpg"),
        new("РАЗВЯЗКА", "Interchange.jpg"),
        new("БЕРЕГ", "Shoreline.jpg"),
        new("УЛИЦЫ ТАРКОВА", "Streets.jpg")
    ];
}
