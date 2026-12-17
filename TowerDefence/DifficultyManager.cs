using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EFT;
using Newtonsoft.Json;

namespace TowerDefence;

// Explicit roles supported by the currently enabled difficulty presets.
internal static class DifficultyManager
{
    internal sealed class Config
    {
        [JsonProperty("schemaVersion", Required = Required.Always)] public int SchemaVersion { get; set; }
        [JsonProperty("difficulties", Required = Required.Always)] public List<Difficulty>? Difficulties { get; set; }
    }
    internal sealed class Difficulty
    {
        [JsonProperty("id", Required = Required.Always)] public string Id { get; set; } = "";
        [JsonProperty("name", Required = Required.Always)] public string Name { get; set; } = "";
        [JsonIgnore]
        public string DisplayName =>
            LocalizationManager.Get("difficulty." + Id);
        [JsonProperty("autoStartSeconds", Required = Required.AllowNull)] public int? AutoStartSeconds { get; set; }
        [JsonProperty("botDifficulty", Required = Required.Always)] public string BotDifficultyName { get; set; } = "";
        [JsonProperty("waves", Required = Required.Always)] public List<Wave>? Waves { get; set; }
        [JsonIgnore] public string TotalText => RangeText(Waves!.Sum(w => w.Count), Waves!.Sum(w => w.Maximum));
        [JsonIgnore] public BotDifficulty BotLevel { get; set; }
    }
    internal sealed class Wave
    {
        [JsonProperty("groups", Required = Required.Always)] public List<Group>? Groups { get; set; }
        [JsonIgnore] public int Count => Groups!.Sum(g => g.Count);
        [JsonIgnore] public int Maximum => Groups!.Sum(g => g.MaxCount ?? g.Count);
        [JsonIgnore] public bool BySquad => Groups![0].Squad.Length > 0;
        [JsonProperty("spreadSpawns")] public bool SpreadSpawns { get; set; }
        [JsonIgnore]
        public string Composition => BySquad
     ? RangeText(Count, Maximum) + " • " +
         string.Join(", ", Groups!.GroupBy(g => g.Squad).Select(s =>
             LocalizationManager.Get("squad." + s.Key) +
             (s.Sum(g => g.Count) > 1
                 ? " (" + RangeText(
                     s.Sum(g => g.Count),
                     s.Sum(g => g.MaxCount ?? g.Count)
                 ) + ")"
                 : "")))
     : string.Join(" + ", Groups!.Select(g =>
         g.Count + " " + g.DisplayRole));
    }
    internal sealed class Group
    {
        [JsonProperty("role", Required = Required.Always)] public string Role { get; set; } = "";
        [JsonProperty("side", Required = Required.Always)] public string Side { get; set; } = "";
        [JsonProperty("count", Required = Required.Always)] public int Count { get; set; }
        [JsonProperty("squad", Required = Required.DisallowNull)] public string Squad { get; set; } = "";
        [JsonProperty("maxCount")] public int? MaxCount { get; set; }
        [JsonIgnore] public WildSpawnType SpawnRole => (WildSpawnType)Enum.Parse(typeof(WildSpawnType), Role, true);
        [JsonIgnore] public EPlayerSide SpawnSide => (EPlayerSide)Enum.Parse(typeof(EPlayerSide), Side, true);
        [JsonIgnore]
        public string DisplayRole => Role switch
        {
            "pmcBEAR" => "BEAR",
            "pmcUSEC" => "USEC",

            "assault" or
            "pmcBot" or
            "bossTagilla" or
            "bossKilla" or
            "bossPartisan" or
            "bossBoar" or
            "bossZryachiy" or
            "sectantPriest" or
            "sectantWarrior" =>
                LocalizationManager.Get("bot." + Role),

            _ => Role
        };
    }
    private static readonly HashSet<string> SupportedRoles = new HashSet<string>(StringComparer.Ordinal)
    {
        "assault", "pmcBEAR", "pmcUSEC", "pmcBot",
        "bossTagilla", "bossKilla", "bossPartisan", "bossBoar",
        "bossBoarSniper",
        "bossBully",
        "bossGluhar",
        "bossKnight",
        "bossKojaniy",
        "bossKolontay",
        "bossSanitar",
        "followerBigPipe",
        "followerBirdEye",
        "followerBoar",
        "followerBoarClose1",
        "followerBoarClose2",
        "followerBully",
        "followerGluharAssault",
        "followerGluharScout",
        "followerGluharSecurity",
        "followerKojaniy",
        "followerKolontayAssault",
        "followerKolontaySecurity",
        "followerSanitar",
        "bossZryachiy", "sectantPriest", "sectantWarrior"
    };

    private static string RangeText(int min, int max) => min == max ? min.ToString() : min + "–" + max;

    internal static Difficulty Preview(string id) => Read(id, false);
    internal static Difficulty Load(string id) => Read(id, true);

    private static Difficulty Read(string id, bool resolve)
    {
        if (id == SecretDifficultyProgress.Id && !SecretDifficultyProgress.IsUnlockedForCurrentProfile())
            throw new InvalidOperationException("Secret difficulty is locked for the current profile.");
        string path = Path.Combine(Path.GetDirectoryName(typeof(TowerDefencePlugin).Assembly.Location)!,
            "Assets", "Config", "Difficulties.json");
        var config = JsonConvert.DeserializeObject<Config>(File.ReadAllText(path));
        if (config == null || config.SchemaVersion != 1 || config.Difficulties == null)
            throw new InvalidOperationException("Invalid difficulty config.");
        var d = config.Difficulties.SingleOrDefault(x => x != null && x.Id == id);
        if (d == null || string.IsNullOrWhiteSpace(d.Name) || d.Waves == null || d.Waves.Count == 0 ||
            (d.AutoStartSeconds.HasValue && d.AutoStartSeconds.Value <= 0) ||
            !Enum.TryParse<BotDifficulty>(d.BotDifficultyName, true, out var level) ||
            !Enum.IsDefined(typeof(BotDifficulty), level))
            throw new InvalidOperationException("Invalid difficulty: " + id);
        foreach (var wave in d.Waves)
        {
            if (wave == null || wave.Groups == null || wave.Groups.Count == 0 ||
                wave.Groups.Any(g => g == null || g.Side != "Savage" || g.Count < 1 || g.Count > 64 ||
                    (g.MaxCount.HasValue && (g.MaxCount.Value < g.Count || g.MaxCount.Value > 64)) ||
                    (id == "very_hard" ? string.IsNullOrWhiteSpace(g.Squad) : g.Squad.Length > 0) ||
                    !SupportedRoles.Contains(g.Role) ||
                    !Enum.TryParse<WildSpawnType>(g.Role, true, out var role) || !Enum.IsDefined(typeof(WildSpawnType), role)) ||
                wave.Maximum > 64)
                throw new InvalidOperationException("Invalid or unsupported wave composition: " + id +
                    "; roles=" + (wave?.Groups == null ? "none" : string.Join(", ", wave.Groups.Select(g => g?.Role ?? "null"))) +
                    "; allowed=" + string.Join(", ", SupportedRoles) +
                    "; available enum names=" + string.Join(", ", Enum.GetNames(typeof(WildSpawnType))));
        }
        if (resolve && id == "very_hard")
        {
            var random = new System.Random(Guid.NewGuid().GetHashCode());
            foreach (var wave in d.Waves)
                foreach (var g in wave.Groups!)
                    if (g.MaxCount.HasValue)
                    {
                        g.Count = random.Next(g.Count, g.MaxCount.Value + 1);
                        g.MaxCount = null;
                    }
        }
        d.BotLevel = level;
        return d;
    }
}
