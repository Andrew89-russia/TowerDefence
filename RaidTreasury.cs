using System;
using System.Collections.Generic;
using System.IO;
#if NET10_0_OR_GREATER
using System.Text.Json;
#else
using Newtonsoft.Json;
#endif

namespace TowerDefence;

internal sealed class EconomySettings
{
    public int Scav = 20, PMC = 40, Raider = 50, Follower = 100, Boss = 200, HirePercent = 50;

    public int ComboSeconds = 10, Bonus2 = 100, Bonus5 = 200, Bonus10 = 500, Bonus20 = 1000;

    internal static EconomySettings Load(Action<string>? warn = null)
    {
        try
        {
            var path = Path.Combine(Path.GetDirectoryName(typeof(EconomySettings).Assembly.Location)!,
                "Assets", "Config", "Economy.json");
            if (!File.Exists(path)) return new();
#if NET10_0_OR_GREATER
            var s = JsonSerializer.Deserialize<EconomySettings>(File.ReadAllText(path),
                new JsonSerializerOptions { IncludeFields = true, PropertyNameCaseInsensitive = true });
#else
            var s = JsonConvert.DeserializeObject<EconomySettings>(File.ReadAllText(path));
#endif
            if (s == null || s.HirePercent < 0 || s.HirePercent > 100 || s.ComboSeconds < 1 || s.ComboSeconds > 3600 ||
                Array.Exists(new[] { s.Scav, s.PMC, s.Raider, s.Follower, s.Boss, s.Bonus2, s.Bonus5, s.Bonus10, s.Bonus20 }, n => n < 0 || n > 500000))
                throw new InvalidDataException("Invalid reward or percentage");
            return s;
        }
        catch (Exception ex)
        {
#if !NET10_0_OR_GREATER
            warn ??= TowerDefencePlugin.LogInfoStatic;
#endif
            warn?.Invoke("[TD Economy] Using defaults: " + ex.Message);
            return new();
        }
    }

    internal int Reward(string role) => role switch
    {
        "assault" or "assaultGroup" or "marksman" => Scav,
        "pmcBEAR" or "pmcUSEC" => PMC,
        "pmcBot" => Raider,
        "bossBoarSniper" or "sectantWarrior" => Follower,
        "sectantPriest" or "followerBigPipe" or "followerBirdEye" => Boss,
        _ when role.StartsWith("boss", StringComparison.OrdinalIgnoreCase) => Boss,
        _ when role.StartsWith("follower", StringComparison.OrdinalIgnoreCase) => Follower,
        _ => 0
    };
}

internal sealed class RaidTreasury
{
    private readonly EconomySettings rates;
    private readonly HashSet<string> hires = new();
    private readonly Dictionary<string,(int amount, string player, float time)> pending = new();
    private readonly Dictionary<string,(int count, float last)> streaks = new();
    private readonly HashSet<string> paid = new();
    internal int Points { get; private set; } = 800;
    internal void RefundDrop(int price) => Points += price;
    internal bool PaySupply(int price)
    {
        if (price <= 0 || price > Points) return false;
        Points -= price;
        return true;
    }
    internal RaidTreasury(EconomySettings rates) => this.rates = rates;
    internal float Window => rates.ComboSeconds;
    internal float SecondsLeft(string player, float now) =>
        streaks.TryGetValue(player, out var state)
            ? Math.Max(0f, Window - (now - state.last)) : 0f;
    internal bool Purchase(string id, int price)
    {
        if (price < 1 || price > Points || string.IsNullOrEmpty(id) || !hires.Add(id)) return false;
        Points -= price;
        return true;
    }


    internal void BeginWave() => pending.Clear();

    internal void Observe(string victim, string role, string killer, bool ai, float time)
    {
        if (string.IsNullOrEmpty(killer) || killer == victim || paid.Contains(victim)) return;
        bool hired = hires.Contains(killer);
        if (ai && !hired) return;
        int reward = rates.Reward(role);
        pending[victim] = (hired ? reward * rates.HirePercent / 100 : reward, hired ? "" : killer, time);
    }

    internal (int amount, string player, int count, int bonus) Confirm(string id)
    {
        if (!pending.TryGetValue(id, out var kill) || !paid.Add(id)) return (0,"",0,0);
        pending.Remove(id);
        int count = 0;
        if (kill.player.Length != 0)
        {
            count = streaks.TryGetValue(kill.player, out var prior) &&
                kill.time - prior.last <= rates.ComboSeconds ? prior.count + 1 : 1;
            streaks[kill.player] = (count, kill.time);
        }
        int bonus = count switch
        {
            2 => rates.Bonus2, 5 => rates.Bonus5, 10 => rates.Bonus10, 20 => rates.Bonus20, _ => 0
        };
        int amount = Math.Min(kill.amount, int.MaxValue - Points);
        Points += amount;
        bonus = Math.Min(bonus, int.MaxValue - Points);
        Points += bonus;
        return (amount,kill.player,count,bonus);
    }
}
