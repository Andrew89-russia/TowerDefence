using System.Text.Json;
namespace TowerDefence;
internal sealed record WavePlan(int SchemaVersion, WavePlan.Mode[] Difficulties)
{
    internal const int RaidMinutes=120;

    // Legacy KabanBrainPatch plus Kaban's close guards and sniper.
    internal static bool UseRaiderStrategy(bool attacker,string role,bool secret)=>attacker && role switch
    {
        "bossGluhar" or "bossKojaniy" => true,
        "bossKolontay" or "followerKolontayAssault" or "followerKolontaySecurity" => true,
        "bossBoar" or "followerBoar" or "followerBoarClose1" or "followerBoarClose2" or "bossBoarSniper" => true,
        "sectantPriest" or "sectantWarrior" => secret,
        _ => false
    };
    internal sealed record Mode(string Id, string Name, string BotDifficulty, Wave[] Waves);
    internal sealed record Wave(Group[] Groups, bool SpreadSpawns);
    internal sealed record Group(string Role, string Side, int Count, int? MaxCount, string? Squad);
    public static WavePlan Load()
    {
        var path = Path.Combine(Path.GetDirectoryName(typeof(WavePlan).Assembly.Location)!, "Assets","Config","Difficulties.json");
        var plan = JsonSerializer.Deserialize<WavePlan>(File.ReadAllText(path), JsonSerializerOptions.Web);
        if (plan is not { SchemaVersion: 1, Difficulties.Length: > 0 }) throw new InvalidDataException(path);
        var ids = new HashSet<string>();
        foreach (var mode in plan.Difficulties)
        {
            if (string.IsNullOrWhiteSpace(mode.Id) || !ids.Add(mode.Id) || mode.Waves is not { Length: > 0 })
                throw new InvalidDataException(path);
            foreach (var wave in mode.Waves)
                if (wave.Groups is not { Length: > 0 } || wave.Groups.Any(g =>
                    string.IsNullOrWhiteSpace(g.Role) || g.Count < 1 || g.Count > 64 || g.MaxCount > 64 || g.MaxCount < g.Count))
                    throw new InvalidDataException(mode.Id);
        }
        return plan;
    }
}


