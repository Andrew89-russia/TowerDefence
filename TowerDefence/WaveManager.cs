using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using EFT;
using EFT.Game.Spawning;
using HarmonyLib;
using UnityEngine;

namespace TowerDefence;

public sealed class WaveManager : MonoBehaviour
{
    internal enum Phase { Preparing, Spawning, Fighting, Victory, Defeat, Error, Exiting }
    private static WaveManager? current;
    private GameSessionSettings session = null!;
    private GameWorld world = null!;
    private AbstractGame game = null!;
    private DifficultyManager.Difficulty difficulty = null!;
    private readonly EnemyRecoveryManager recovery = new();
    private readonly HashSet<string> deaths = new HashSet<string>(StringComparer.Ordinal);
    private HashSet<string> expected = new HashSet<string>(StringComparer.Ordinal);
    private readonly Dictionary<string, LocalPlayer> spawned = new Dictionary<string, LocalPlayer>(StringComparer.Ordinal);
#if DEBUG
    private float nextReport;
#endif
    internal static void ObserveSpawnedPlayer(GameSessionSettings s, LocalPlayer player)
    {
        var m = current;
        if (m != null && CanSpawn(s) && player != null && !string.IsNullOrEmpty(player.ProfileId))
            m.spawned[player.ProfileId] = player;
    }

    private int index;
    private int clearedWaves;
    private bool hasStartedWave;
    private bool manualRetry;
    private float deadline;
    private float nextPoll;
    private float missingSince = -1f;
    private Phase phase;
    private string error = "";

    internal string DifficultyName => difficulty.Name;
    internal string DifficultyDisplayName => difficulty.DisplayName;
    internal string DifficultyId => difficulty.Id;
    internal bool IsSecretDifficulty => difficulty.Id == SecretDifficultyProgress.Id;
    internal int WaveNumber => index + 1;
    internal int WaveTotal => difficulty.Waves!.Count;
    internal int EnemyCount => difficulty.Waves![index].Count;
    internal string EnemyComposition => difficulty.Waves![index].Composition;
    internal int Remaining => expected.Count(id => !deaths.Contains(id));
    internal Phase State => phase;
    internal string ErrorText => error;
    internal static WaveManager? HostWaves => current != null && current.IsCurrent() &&
        ReferenceEquals(current.game, CoopLink.Game) ? current : null;
    internal bool WaitingForGuests => CoopLink.MustWait(game);
    internal bool CanExit => !WaitingForGuests && phase == Phase.Victory && IsCurrent() && PlayerAlive() &&
        game.Status == GameStatus.Started && WaveNumber == WaveTotal && clearedWaves == WaveTotal &&
        expected.Count == EnemyCount && expected.Count > 0 && Remaining == 0;
    private bool AutoStartThisWave =>
        !manualRetry &&
        hasStartedWave &&
        difficulty.AutoStartSeconds.HasValue;
    internal int? SecondsLeft => AutoStartThisWave && phase == Phase.Preparing
        ? Mathf.Max(0, Mathf.CeilToInt(deadline - Time.time)) : (int?)null;
    private static void Log(string message) => TowerDefencePlugin.LogInfoStatic("[TD Wave] " + message);

    private bool IsCurrent() => ReferenceEquals(current, this) && ReferenceEquals(GameSession.Current, session) &&
        RaidLauncher.IsRaidActive && world != null && game != null &&
        global::Comfort.Common.Singleton<GameWorld>.Instantiated &&
        ReferenceEquals(global::Comfort.Common.Singleton<GameWorld>.Instance, world) &&
        global::Comfort.Common.Singleton<AbstractGame>.Instantiated &&
        ReferenceEquals(global::Comfort.Common.Singleton<AbstractGame>.Instance, game) &&
        CoopLink.Matches(game, world, session, true);
    internal bool IsVisible => IsCurrent();
    private bool PlayerAlive() => world.MainPlayer != null && world.MainPlayer.HealthController != null &&
        world.MainPlayer.HealthController.IsAlive;
    internal static bool CanSpawn(GameSessionSettings s) => current != null && current.IsCurrent() &&
        ReferenceEquals(current.session, s) && current.phase == Phase.Spawning && current.PlayerAlive();
    internal static bool DeathRecorded(string id) => current != null && current.IsCurrent() && current.deaths.Contains(id);

    internal static void Begin(GameSessionSettings s, DifficultyManager.Difficulty plan)
    {
        if (s.EnableDefaultBots || !s.IsSupportedZone ||
            !ReferenceEquals(GameSession.Current, s) || !RaidLauncher.IsRaidActive ||
            !global::Comfort.Common.Singleton<AbstractGame>.Instantiated ||
            global::Comfort.Common.Singleton<AbstractGame>.Instance is not AbstractGame local ||
            !global::Comfort.Common.Singleton<GameWorld>.Instantiated ||
            !CoopLink.Matches(local, global::Comfort.Common.Singleton<GameWorld>.Instance, s, true) ||
            global::Comfort.Common.Singleton<GameWorld>.Instance.MainPlayer == null)
        {
            Log("START_REJECTED");
            return;
        }
        if (current != null && current.IsCurrent()) return;
        if (current != null) current.Stop();
        var go = new GameObject("TD_Waves");
        var manager = go.AddComponent<WaveManager>();
        manager.session = s;
        manager.world = global::Comfort.Common.Singleton<GameWorld>.Instance;
        manager.game = local;
        manager.difficulty = plan;
        current = manager;
        var hud = go.AddComponent<WaveHUD>();
        hud.Bind(manager);
        Log("SESSION_READY: location=" + s.LocationId +
            "; zone=" + s.ZoneId +
            "; difficulty=" + plan.Id +
            "; waves=" + plan.Waves!.Count);
        manager.Prepare();
    }

    private void Prepare()
    {
        spawned.Clear();
        recovery.Reset();
#if DEBUG
        nextReport = 0f;
#endif
        expected.Clear();
        deaths.Clear();
        missingSince = -1f;
        phase = Phase.Preparing;
        deadline = AutoStartThisWave ? Time.time + difficulty.AutoStartSeconds.GetValueOrDefault() : float.PositiveInfinity;
        Log("PREPARING: wave=" + WaveNumber + "; count=" + EnemyCount + "; auto=" +
            (AutoStartThisWave ? difficulty.AutoStartSeconds.GetValueOrDefault().ToString() : "off"));
    }

#if DEBUG
    public static bool TrySelectInitialWave(
        GameWorld source,
        Func<int, int, int> selector)
    {
        var m = current;

        if (m == null ||
            selector == null ||
            !m.IsCurrent() ||
            !ReferenceEquals(m.world, source) ||
            !(m.game is LocalGame) ||
            m.phase != Phase.Preparing ||
            m.hasStartedWave ||
            !m.PlayerAlive())
            return false;

        int selected = selector(
            m.WaveNumber,
            m.WaveTotal);

        if (selected < 1 || selected > m.WaveTotal)
            return false;

        m.index = selected - 1;
        m.clearedWaves = selected - 1;

        m.Prepare();

        Log("DEV_WAVE_SELECTED: " + selected);

        return true;
    }
#endif
    internal void RequestStart()
    {
        if (!IsCurrent() || phase != Phase.Preparing || !PlayerAlive()) return;
        // Synchronous transition prevents double clicks or timer/key races.
        manualRetry = false;
        hasStartedWave = true;
        phase = Phase.Spawning;
        Log("WAVE_START: " + WaveNumber + "/" + WaveTotal + "; count=" + EnemyCount + "; composition=" + EnemyComposition);
        _ = SpawnAsync();
    }

    // Finish via EFT's native extraction/save path. Never replace the actual profile.
    internal void RequestVictoryExit()
    {
        if (!CanExit) return;
        string profileId = game.ProfileId;
        if (string.IsNullOrEmpty(profileId) || world.MainPlayer.ProfileId != profileId)
        {
            Log("EXIT_REJECTED: player/profile mismatch");
            return;
        }

        // Lock synchronously before invoking the native end-of-raid flow.
        phase = Phase.Exiting;
        const string exitName = "TD_Hangar_Victory";
        try
        {
            Log("EXIT_REQUEST: status=Survived; exit=" + exitName + "; difficulty=" + difficulty.Id);
            if (game is LocalGame local)
                local.Stop(profileId, ExitStatus.Survived, exitName, 0f);
            else
                CoopLink.Leave(game, profileId, exitName);
            if (game.Status != GameStatus.Stopping && game.Status != GameStatus.Stopped)
            {
                Fail(LocalizationManager.Get("wave.error.exit_rejected"));
                return;
            }
            // Stop only accepts the request here; LocalRaidEnded later saves the profile.
            Log("EXIT_ACCEPTED: native raid shutdown started; save not yet confirmed");
        }
        catch (Exception ex)
        {
            // Do not automatically retry after a potentially partial shutdown.
            Log("EXIT_EXCEPTION: " + ex);
            if (IsCurrent() && game.Status == GameStatus.Started)
                Fail(LocalizationManager.Get("wave.error.exit_failed"));
        }
    }

    private async Task SpawnAsync()
    {
        try
        {
            bool retrySafe = false;

            var ids = await EnemySpawnManager.SpawnAsync(
                session,
                difficulty.Waves![index],
                difficulty.BotLevel,
                () => retrySafe = true);
            if (!IsCurrent() || phase != Phase.Spawning) return;
            if (!PlayerAlive()) { Defeat(); return; }
            if (ids == null || ids.Length != EnemyCount)
            {
                if (retrySafe && game is LocalGame)
                {
                    manualRetry = true;

                    Log("WAVE_RETRY_AVAILABLE: wave=" +
                        WaveNumber + "; press F10");

                    Prepare();
                    return;
                }

                Fail(LocalizationManager.Get("wave.error.spawn_incomplete"));
                return;
            }
            expected = new HashSet<string>(ids, StringComparer.Ordinal);
            if (expected.Count != EnemyCount) { Fail(LocalizationManager.Get("wave.error.duplicate_ids")); return; }
            // Prefix OnDied can have recorded deaths during profile registration.
            phase = Phase.Fighting;
            nextPoll = 0f;
            Log("WAVE_ACTIVE: " + WaveNumber + "; registered=" + expected.Count + "; alive=" + Remaining);
        }
        catch (Exception ex)
        {
            if (IsCurrent() && phase == Phase.Spawning) Fail(LocalizationManager.Format("wave.error.spawn", ex.Message));
            Log("SPAWN_EXCEPTION: " + ex);
        }
    }

    private void Update()
    {
        if (!IsCurrent()) { Stop(); return; }
        if (phase == Phase.Exiting || phase == Phase.Defeat || phase == Phase.Error) return;
        if (phase == Phase.Victory)
        {
            if (!PlayerAlive()) { Defeat(); return; }
            if (UnityEngine.Input.GetKeyDown(KeyCode.F11)) RequestVictoryExit();
            return;
        }
        if (!PlayerAlive()) { Defeat(); return; }
        if (phase == Phase.Preparing)
        {
            if (UnityEngine.Input.GetKeyDown(KeyCode.F10) || Time.time >= deadline) RequestStart();
            return;
        }
        if (phase != Phase.Fighting || Time.time < nextPoll) return;
        nextPoll = Time.time + 0.25f;
        try
        {
            // Backup observation only: missing owners never count as killed.
            var owners = CoopLink.Bots(game)?.BotsController?.Bots?.BotOwners;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (owners != null)
                foreach (var bot in owners)
                {
                    if (bot == null || bot.GetPlayer == null) continue;
                    string id = bot.GetPlayer.ProfileId;
                    if (!expected.Contains(id)) continue;
                    seen.Add(id);
                    var health = bot.GetPlayer.HealthController;
                    if (bot.IsDead || (health != null && !health.IsAlive)) RecordDeath(id);
                }
            if (owners != null)
                recovery.Tick(game, world, owners, expected, deaths);
            // The spawned player can still report death after its owner leaves the bot list.
            foreach (var pair in spawned)
            {
                if (!expected.Contains(pair.Key) || deaths.Contains(pair.Key)) continue;
                var player = pair.Value;
                if (player == null || player.ProfileId != pair.Key) continue;
                var health = player.HealthController;
                if (health != null && !health.IsAlive)
                {
                    TowerDefencePlugin.Trace("[TD Wave] PLAYER_DEATH_CONFIRMED: " + pair.Key);
                    RecordDeath(pair.Key);
                }
            }
#if DEBUG
            if (Remaining == 1 && Time.time >= nextReport)
            {
                nextReport = Time.time + 10f;
                string last = expected.First(key => !deaths.Contains(key));
                string state = "player missing";
                if (spawned.TryGetValue(last, out var survivor) && survivor != null)
                {
                    var hp = survivor.HealthController;
                    state = "pos=" + survivor.Position.ToString("F2") +
                        "; healthAlive=" + (hp == null ? "unknown" : hp.IsAlive.ToString());
                }
                Log("LAST_ENEMY: wave=" + WaveNumber + "; profile=" + last +
                    "; ownerSeen=" + seen.Contains(last) + "; " + state);
            }
#endif
            if (Remaining == 0)
            {
                if (clearedWaves != index || WaveNumber > WaveTotal)
                {
                    Fail(LocalizationManager.Get("wave.error.sequence"));
                    return;
                }
                clearedWaves++;
                Log("WAVE_CLEARED: " + WaveNumber + "; kills=" + expected.Count);
                if (clearedWaves == WaveTotal)
                {
                    phase = Phase.Victory;
                    Log("VICTORY: difficulty=" + difficulty.Id + "; waves=" + WaveTotal +
                        "; cleared=" + clearedWaves);
                    if (difficulty.Id == "very_hard")
                    {
                        if (clearedWaves == 5 && WaveTotal == 5 && PlayerAlive() &&
                            game.ProfileId == world.MainPlayer.ProfileId && !string.IsNullOrEmpty(game.ProfileId))
                            SecretDifficultyProgress.Unlock(game.ProfileId);
                        else Log("SECRET_UNLOCK_SKIPPED: cleared=" + clearedWaves + "/5");
                    }
                }
                else { index++; Prepare(); }
                return;
            }
            if (expected.Any(id => !deaths.Contains(id) && !seen.Contains(id)))
            {
                if (missingSince < 0f) missingSince = Time.time;
                else if (Time.time - missingSince > 5f) Fail(LocalizationManager.Get("wave.error.enemy_missing"));
            }
            else missingSince = -1f;
        }
        catch (Exception ex) { Fail(LocalizationManager.Format("wave.error.tracking", ex.Message)); Log(ex.ToString()); }
    }

    private void RecordDeath(string id)
    {
        if ((phase != Phase.Spawning && phase != Phase.Fighting) || string.IsNullOrEmpty(id) ||
            (phase == Phase.Fighting && !expected.Contains(id))) return;
        if (deaths.Add(id)) TowerDefencePlugin.Trace("[TD Wave] ENEMY_DIED: wave=" + WaveNumber + "; profile=" + id);
    }
    private void Defeat() { phase = Phase.Defeat; Log("DEFEAT: wave=" + WaveNumber); }
    private void Fail(string message) { phase = Phase.Error; error = message; Log("ERROR: " + message); }
    internal static void EndCoop(AbstractGame source)
    {
        if (current != null && ReferenceEquals(current.game, source)) current.Stop();
    }

    private void Stop()
    {
        if (ReferenceEquals(current, this)) { current = null; Log("SESSION_END"); }
        Destroy(gameObject);
    }
    private void OnDestroy() { if (ReferenceEquals(current, this)) current = null; }

    // Confirmed EFT 40743 method; prefix runs before BotOwner.Dispose or removal from list.
    [HarmonyPatch(typeof(BotOwner), nameof(BotOwner.OnDied))]
    private static class DeathPatch
    {
        [HarmonyPrefix]
        private static void Prefix(BotOwner __instance)
        {
            try
            {
                var m = current;
                if (m == null || !m.IsCurrent() || __instance == null || __instance.GetPlayer == null ||
                    !EnemyBehaviourManager.Owns(__instance)) return;
                m.RecordDeath(__instance.GetPlayer.ProfileId);
            }
            catch (Exception ex) { Log("DEATH_PATCH_ERROR: " + ex); }
        }
    }
    [HarmonyPatch(typeof(LocalGame), nameof(LocalGame.CleanUp))]
    private static class CleanupPatch
    {
        [HarmonyPrefix]
        private static void Prefix(LocalGame __instance)
        {
            if (current != null && ReferenceEquals(current.game, __instance)) current.Stop();
        }
    }
}
