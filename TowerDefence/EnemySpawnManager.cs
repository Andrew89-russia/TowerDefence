using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using EFT;
using EFT.Game.Spawning;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.AI;

namespace TowerDefence;

// Reusable wave spawner. Vanilla BotSpawner creates and registers each AI.
[HarmonyPatch(typeof(LocalGame), nameof(LocalGame.CreateBotByProfile))]
public static class EnemySpawnManager
{
    private const int TimeoutSeconds = 90;
    private const float AnchorTolerance = 1.5f;
    private const int ProfileAttempts = 4;
    private const int RefillCount = 4;
    private const int ProfileRetryDelayMs = 500;
    private static SpawnBatch? activeBatch;

    private sealed class ZoneConfig
    {
        [JsonProperty("schemaVersion", Required = Required.Always)] public int SchemaVersion { get; set; }
        [JsonProperty("mapId", Required = Required.Always)] public string MapId { get; set; } = "";
        [JsonProperty("zoneId", Required = Required.Always)] public string ZoneId { get; set; } = "";
        [JsonProperty("enemySpawns", Required = Required.Always)] public List<EnemyPoint>? EnemySpawns { get; set; }
        [JsonProperty("playerSpawn")] public EnemyPoint? PlayerSpawn { get; set; }
        [JsonProperty("aiTarget")] public EnemyPoint? AiTarget { get; set; }
    }

    private sealed class EnemyPoint
    {
        [JsonProperty("id", Required = Required.Always)] public string Id { get; set; } = "";
        [JsonProperty("x", Required = Required.Always)] public float X { get; set; }
        [JsonProperty("y", Required = Required.Always)] public float Y { get; set; }
        [JsonProperty("z", Required = Required.Always)] public float Z { get; set; }
        public Vector3 Position => new Vector3(X, Y, Z);
    }

    private sealed class Anchor
    {
        public BotZone Zone = null!;
        public ISpawnPoint Point = null!;
    }

    private sealed class SpawnRequest
    {
        public EnemyPoint Target = null!;
        public Anchor Anchor = null!;
        public Vector3 AnchorPosition;
        public int Number;
        public WildSpawnType Role;
        public EPlayerSide Side;
        public BotCreationData Data = null!;
        public bool Sent;
        public string? ProfileId;
        public string ReservedProfileId = "";
        public bool Created;
        public bool Registered;
        public string Label => Target.Id + "/" + Number;
    }

    private sealed class SpawnBatch
    {
        public GameSessionSettings Session = null!;
        public GameWorld World = null!;
        public AbstractGame Game = null!;
        public List<SpawnRequest> Requests = new List<SpawnRequest>();
        public bool ProfileFailure;
        public bool ProfileCleanupFailed;
        public bool IsCurrent() => WaveManager.CanSpawn(Session) && RaidLauncher.IsRaidActive &&
            ReferenceEquals(GameSession.Current, Session) && World != null && Game != null &&
            global::Comfort.Common.Singleton<GameWorld>.Instantiated &&
            ReferenceEquals(global::Comfort.Common.Singleton<GameWorld>.Instance, World) &&
            global::Comfort.Common.Singleton<AbstractGame>.Instantiated &&
            ReferenceEquals(global::Comfort.Common.Singleton<AbstractGame>.Instance, Game) &&
            CoopLink.Matches(Game, World, Session, true);
    }

    private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    private static string Format(Vector3 v) => string.Format(CultureInfo.InvariantCulture,
        "({0:F3}, {1:F3}, {2:F3})", v.x, v.y, v.z);
    private static void Log(string message) => TowerDefencePlugin.LogInfoStatic("[TD Enemy] " + message);

    // This exact signature is present in the decompiled LocalGame for EFT 40743.
    // __0 = GameWorld, __1 = Profile, __2 = position.
    [HarmonyPrefix]
    private static void Prefix(LocalGame __instance, GameWorld __0, Profile __1,
        ref Vector3 __2, out SpawnRequest? __state)
    {
        Redirect(__instance, __0, __1, ref __2, out __state);
    }

    internal static object? RedirectHost(IBotGame source, GameWorld world, Profile profile, ref Vector3 position)
    {
        if (!ReferenceEquals(CoopLink.Host, source) || CoopLink.Game == null) return null;
        Redirect(CoopLink.Game, world, profile, ref position, out var request);
        return request;
    }

    internal static void ObserveHost(Task<LocalPlayer> result, object? state) =>
        Postfix(result, state as SpawnRequest);

    private static void Redirect(AbstractGame __instance, GameWorld __0, Profile __1,
        ref Vector3 __2, out SpawnRequest? __state)
    {
        __state = null;
        var batch = activeBatch;
        if (batch == null || !batch.IsCurrent() || !ReferenceEquals(__instance, batch.Game) ||
            !ReferenceEquals(__0, batch.World) || __1 == null || __1.Info == null ||
            string.IsNullOrEmpty(__1.Id))
            return;

        // Only a dispatched request with a matching vanilla source point may be redirected.
        // Do not redirect arbitrary bots or retry an already assigned profile.
        if (batch.Requests.Any(r => r.ProfileId == __1.Id))
            return;
        if (!batch.Requests.Any(r => r.Sent && r.ReservedProfileId == __1.Id))
            return;
        SpawnRequest? best = null;
        float bestDistance = AnchorTolerance;
        foreach (var request in batch.Requests)
        {
            if (!request.Sent || request.ProfileId != null || request.ReservedProfileId != __1.Id)
                continue;
            float distance = Vector3.Distance(__2, request.AnchorPosition);
            if (distance > bestDistance)
                continue;
            best = request;
            bestDistance = distance;
        }
        if (best == null)
        {
            Log("UNMATCHED_FACTORY: profile=" + __1.Id + "; position=" + Format(__2));
            return;
        }
        best.ProfileId = __1.Id;
        EnemyBehaviourManager.TrackProfile(__1.Id);
        __state = best;
        var original = __2;
        __2 = best.Target.Position; // Use the assigned position for this profile.
        TowerDefencePlugin.Trace("[TD Enemy] POSITION_OVERRIDE: " + best.Label + "; profile=" + best.ProfileId +
            "; role=" + __1.Info.Settings.Role + "; side=" + __1.Info.Side +
            "; source=" + Format(original) + "; target=" + Format(__2) +
            "; time=" + Time.realtimeSinceStartup.ToString("F3", CultureInfo.InvariantCulture));
    }

    [HarmonyPostfix]
    private static void Postfix(Task<LocalPlayer> __result, SpawnRequest? __state)
    {
        var batch = activeBatch;
        if (batch != null && __state != null && __result != null)
            _ = ObserveCreationAsync(batch, __state, __result);
    }

    private static async Task ObserveCreationAsync(SpawnBatch batch, SpawnRequest request,
        Task<LocalPlayer> task)
    {
        try
        {
            var player = await task;
            if (!batch.IsCurrent()) return;
            if (player == null)
            {
                Log("FACTORY_NULL: " + request.Label);
                return;
            }
            request.Created = true;
            if (player.ProfileId == request.ProfileId)
                WaveManager.ObserveSpawnedPlayer(batch.Session, player);
            TowerDefencePlugin.Trace("[TD Enemy] CREATED: " + request.Label + "; profile=" + request.ProfileId +
                "; actual=" + Format(player.Position) + "; delta=" +
                Vector3.Distance(player.Position, request.Target.Position).ToString("F3", CultureInfo.InvariantCulture) +
                "; time=" + Time.realtimeSinceStartup.ToString("F3", CultureInfo.InvariantCulture));
        }
        catch (Exception ex)
        {
            Log("FACTORY_ERROR: " + request.Label + "; " + ex);
        }
    }

    // EFT 40743: BotCreatorClient.GenerateProfile delegates to _creatorProfile.
    // BotProfileClient.LoadProfiles loads fresh profiles from IEftSession and adds
    // them to its native pool. Let BotCreationData.Create retain its ID checks and
    // bundle-loading pipeline; do not clone profiles or clear _generatedHash.
    private static async Task RefillProfilesAsync(SpawnBatch batch, IBotCreator creator,
        BotDifficulty difficulty, WildSpawnType role, string label, int attempt)
    {
        if (!batch.IsCurrent()) return;
        if (creator is not BotCreatorClient client || client._creatorProfile is not BotProfileClient profileClient)
        {
            Log("PROFILE_REFILL_UNAVAILABLE: " + label + "; creator=" + creator.GetType().FullName);
            return;
        }
        if (profileClient._backEndSession == null)
        {
            Log("PROFILE_REFILL_UNAVAILABLE: " + label + "; backend session missing");
            return;
        }
        try
        {
            Log("PROFILE_REFILL_REQUEST: " + label + "; attempt=" + attempt + "; count=" + RefillCount +
                "; role=" + role + "; difficulty=" + difficulty);
            var waves = new List<CountTypeBotWave>
            {
                new CountTypeBotWave(RefillCount, role, difficulty)
            };
            var fresh = await profileClient.LoadProfiles(waves, EProfilesAskingStat.external);
            if (!batch.IsCurrent()) return;
            int returned = fresh?.Length ?? 0;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var profileTypes = new Dictionary<string, int>(StringComparer.Ordinal);
            int alreadyGenerated = 0;
            int matching = 0;
            int invalid = 0;
            int duplicates = 0;
            if (fresh != null)
            {
                foreach (var profile in fresh)
                {
                    if (profile == null ||
                        string.IsNullOrEmpty(profile.Id) ||
                        profile.Info == null ||
                        profile.Info.Settings == null)
                    {
                        invalid++;
                        continue;
                    }
                    if (!ids.Add(profile.Id))
                    {
                        duplicates++;
                        continue;
                    }
                    var settings = profile.Info.Settings;
                    string typeKey = settings.Role.ToString() + "/" +
                        settings.BotDifficulty.ToString() + "/" +
                        profile.Info.Side.ToString();
                    if (profileTypes.TryGetValue(typeKey, out int amount))
                        profileTypes[typeKey] = amount + 1;
                    else
                        profileTypes[typeKey] = 1;
                    if (BotCreationData._generatedHash.Contains(profile.Id))
                        alreadyGenerated++;
                    if (settings.Role == role && settings.BotDifficulty == difficulty)
                        matching++;
                }
            }
            Log("PROFILE_REFILL_RESULT: " + label +
                "; returned=" + returned +
                "; unique=" + ids.Count +
                "; alreadyGenerated=" + alreadyGenerated +
                "; matching=" + matching +
                "; invalid=" + invalid +
                "; duplicates=" + duplicates);
            Log("PROFILE_REFILL_TYPES: " +
                string.Join(", ", profileTypes.Select(p => p.Key + "=" + p.Value)));
        }
        catch (Exception ex)
        {
            Log("PROFILE_REFILL_ERROR: " + label + "; " + ex);
        }
    }

    private static async Task<BotCreationData?> LoadOneProfileAsync(SpawnBatch batch,
        SpawnRequest request, IBotCreator creator, ITokenGetter token,
        BotDifficulty difficulty, HashSet<string> reservedIds)
    {
        for (int attempt = 1; attempt <= ProfileAttempts; attempt++)
        {
            if (!batch.IsCurrent()) return null;
            BotCreationData? data = null;
            try
            {
                data = await BotCreationData.Create(
                    new GetProfileDataParams(request.Side, request.Role,
                        difficulty, 0f, new BotSpawnParams()), creator, 1, token);
            }
            catch (Exception ex)
            {
                Log("PROFILE_CREATE_ERROR: " + request.Label + "; attempt=" + attempt + "; " + ex);
            }
            if (!batch.IsCurrent()) return null;
            var profile = data != null && data.Profiles != null && data.Count == 1 ? data.Profiles[0] : null;
            if (data != null && !data.SpawnStopped && profile != null &&
                !string.IsNullOrEmpty(profile.Id) && profile.Info != null && profile.Info.Settings != null &&
                (request.Role == WildSpawnType.assault || profile.Info.Settings.Role == request.Role) &&
                (batch.Session.DifficultyId != SecretDifficultyProgress.Id || profile.Info.Settings.BotDifficulty == difficulty) &&
                reservedIds.Add(profile.Id))
            {
                TowerDefencePlugin.Trace("[TD Enemy] PROFILE_READY: " + request.Label + "; attempt=" + attempt + "; profile=" + profile.Id +
                    "; requestedRole=" + request.Role + "; actualRole=" + profile.Info.Settings.Role + "; side=" + profile.Info.Side +
                    "; difficulty=" + profile.Info.Settings.BotDifficulty);
                return data;
            }
            Log("PROFILE_REJECTED: " + request.Label + "; attempt=" + attempt + "/" + ProfileAttempts +
                "; count=" + (data == null ? "null" : data.Count.ToString(CultureInfo.InvariantCulture)) +
                "; requestedRole=" + request.Role + "; id=" + (profile?.Id ?? "none") +
                "; actualRole=" + (profile?.Info?.Settings == null ? "none" : profile.Info.Settings.Role.ToString()) + "; stopped=" + (data?.SpawnStopped ?? false) +
                "; generated=" + BotCreationData._generatedHash.Count);
            // Cancel rejected creation data and release its unused reservations.
            // Never put previously generated profiles back into the native pool.
            if (!DiscardUnsentData(data, request.Label, reservedIds))
            {
                batch.ProfileCleanupFailed = true;
                return null;
            }
            if (attempt == ProfileAttempts) break;
            await RefillProfilesAsync(batch, creator, difficulty, request.Role, request.Label, attempt);
            if (!batch.IsCurrent()) return null;
            await Task.Delay(ProfileRetryDelayMs);
        }
        Log("PROFILE_RETRIES_EXHAUSTED: " + request.Label);
        return null;
    }

    private static bool DiscardUnsentData(BotCreationData? data, string label, HashSet<string>? protectedIds = null)
    {
        if (data == null) return true;
        try
        {
            foreach (var profile in data.Profiles.ToArray())
                if (profile != null && (protectedIds == null || !protectedIds.Contains(profile.Id)))
                    data.RemoveProfile(profile);
            if (!data.SpawnStopped) data.StopSpawn();
            return true;
        }
        catch (Exception ex)
        {
            Log("PROFILE_DISCARD_ERROR: " + label + "; " + ex);
            return false;
        }
    }

    // One team origin, distinct walkable positions. Never fall back to stacking.
    private static List<EnemyPoint> Spread(EnemyPoint origin, int size, Vector3 goal)
    {
        var result = new List<EnemyPoint>();
        if (size == 0) return result;
        if (!NavMesh.SamplePosition(goal, out var end, 3f, -1))
            throw new InvalidOperationException("No TD destination on NavMesh");
        var path = new NavMeshPath();
        for (int ring = 0; ring <= 4 && result.Count < size; ring++)
        {
            int steps = System.Math.Max(1, ring * 8);
            for (int i = 0; i < steps && result.Count < size; i++)
            {
                float angle = (i + ring * 0.25f) * 2f * Mathf.PI / steps;
                var probe = origin.Position + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (2f * ring);
                if (!NavMesh.SamplePosition(probe, out var hit, 1.35f, -1)) continue;
                var v = hit.position;
                if (Mathf.Abs(v.y - origin.Y) > 1.3f ||
                    result.Any(q => (q.X - v.x) * (q.X - v.x) + (q.Z - v.z) * (q.Z - v.z) < 1.6f * 1.6f)) continue;
                if (result.Count > 0 && NavMesh.Raycast(result[0].Position, v, out _, -1)) continue;
                if (!NavMesh.CalculatePath(v, end.position, -1, path) ||
                    path.status != NavMeshPathStatus.PathComplete) continue;
                result.Add(new EnemyPoint { Id = origin.Id, X = v.x, Y = v.y, Z = v.z });
                TowerDefencePlugin.Trace("[TD Enemy] SPAWN_SLOT: " + origin.Id + "/" + result.Count + "; position=" + Format(v));
            }
        }
        if (result.Count != size)
            throw new InvalidOperationException("SPREAD_FAILED: " + origin.Id + " " + result.Count + "/" + size);
        return result;
    }

    internal static async Task<string[]?> SpawnAsync(GameSessionSettings session, DifficultyManager.Wave wave,
        BotDifficulty difficulty, Action? onRetrySafe = null)
    {
        int count = wave.Count;
        SpawnBatch? batch = null;
        try
        {
            if (activeBatch != null && !activeBatch.IsCurrent()) activeBatch = null;
            if (count < 1 || activeBatch != null || session.EnableDefaultBots ||
                !session.IsSupportedZone || !RaidLauncher.IsRaidActive ||
                !global::Comfort.Common.Singleton<AbstractGame>.Instantiated ||
                global::Comfort.Common.Singleton<AbstractGame>.Instance is not AbstractGame game)
                return null;
            batch = new SpawnBatch
            {
                Session = session,
                World = global::Comfort.Common.Singleton<GameWorld>.Instance,
                Game = game
            };
            if (!batch.IsCurrent() || batch.World.MainPlayer == null) return null;
            activeBatch = batch;


            var path = Path.Combine(
                Path.GetDirectoryName(
                    typeof(TowerDefencePlugin).Assembly.Location)!,
                "Assets", "Zones", session.ZoneConfigFile
            );

            Log("SPAWN_CONFIG: " + session.ZoneConfigFile);
            var config = JsonConvert.DeserializeObject<ZoneConfig>(
    File.ReadAllText(path)
);

            if (config == null ||
                config.SchemaVersion != 1 ||
                config.MapId != "bigmap" ||
                config.ZoneId != session.ZoneId ||
                config.EnemySpawns == null ||
                config.EnemySpawns.Count < 1 ||
                config.EnemySpawns.Any(p =>
                    p == null ||
                    string.IsNullOrWhiteSpace(p.Id) ||
                    !Finite(p.X) ||
                    !Finite(p.Y) ||
                    !Finite(p.Z)) ||
                config.EnemySpawns.Select(p => p.Id)
                    .Distinct().Count() != config.EnemySpawns.Count)
            {
                throw new InvalidOperationException(
                    "Invalid enemySpawns configuration: "
                    + session.ZoneConfigFile
                );
            }

            // Определяем цель движения противников.
            // Если отдельная цель отсутствует,
            // используем точку появления игрока.
            var aiTarget = config.AiTarget ?? config.PlayerSpawn;

            if (aiTarget == null ||
                !Finite(aiTarget.X) ||
                !Finite(aiTarget.Y) ||
                !Finite(aiTarget.Z))
            {
                throw new InvalidOperationException(
                    "Invalid AI target: " + session.ZoneConfigFile
                );
            }

            Log("ZONE_CONFIG_READY: zone=" + session.ZoneId +
                "; spawnPoints=" + config.EnemySpawns.Count +
                "; aiTarget=" + Format(aiTarget.Position));

            var controller = CoopLink.Bots(game)?.BotsController;
            var spawner = controller?.BotSpawner;
            if (controller == null || spawner == null || spawner._botCreator == null || controller.Bots?.BotOwners == null)
            {
                Log("NO_SPAWNER");
                return null;
            }
            if (!EnemyBehaviourManager.IsCurrent())
            {
                EnemyBehaviourManager.Prepare(
                    session,
                    batch.World,
                    batch.Game,
                    aiTarget.Position
                );
            }
            if (!EnemyBehaviourManager.IsCurrent())
                throw new InvalidOperationException(
                    "AI initialization failed.");
            Log("WAVE_BATCH: total=" + count + "; difficulty=" + difficulty + "; composition=" + wave.Composition);
            var liveOwners = controller.Bots.BotOwners
                .Where(b => b != null && !b.IsDead)
                .ToArray();
            int tdAlive = liveOwners.Count(b => EnemyBehaviourManager.Owns(b));
            int externalAlive = liveOwners.Length - tdAlive;
            Log("BOT_CHECK: td=" + tdAlive + "; external=" + externalAlive);
            if (tdAlive > 0)
            {
                Log("ABORT: previous TD bots are still alive.");
                return null;
            }
            if (externalAlive > 0)
                Log("EXTERNAL_BOTS_IGNORED: count=" + externalAlive);

            // Use distinct, separated vanilla anchors for engine spawn bookkeeping.
            // Actual bot creation uses the configured coordinates instead. No NavMesh is modified.
            var anchors = new List<Anchor>();
            foreach (var zone in LocationScene.GetAllObjects<BotZone>(false))
            {
                if (zone == null || zone.SpawnPoints == null) continue;
                foreach (var point in zone.SpawnPoints)
                {
                    if (point == null || point.SpawnBlocked ||
                        Vector3.Distance(point.Position, batch.World.MainPlayer.Position) < 40f)
                        continue;
                    anchors.Add(new Anchor { Zone = zone, Point = point });
                }
            }
            var groups = wave.Groups!;
            var slots = new List<DifficultyManager.Group>();
            int pointCount = config.EnemySpawns.Count;
            var sizes = new int[pointCount];
            if (wave.BySquad)
            {
                // Place the largest squads first. Each squad stays on one TD point.
                // Keep native profile reservations and separate engine anchors per bot.
                var lanes = Enumerable.Range(0, pointCount)
                    .Select(_ => new List<DifficultyManager.Group>()).ToArray();
                foreach (var squad in groups.GroupBy(g => g.Squad)
                    .OrderByDescending(sq => sq.Sum(g => g.Count)))
                {
                    int lane = Array.IndexOf(sizes, sizes.Min());
                    foreach (var g in squad)
                        for (int j = 0; j < g.Count; j++) lanes[lane].Add(g);
                    sizes[lane] = lanes[lane].Count;
                    TowerDefencePlugin.Trace("[TD Enemy] SQUAD_PLAN: " + squad.Key + "; point=" + config.EnemySpawns[lane].Id +
                        "; roles=" + string.Join(", ", squad.Select(g => g.Role + " x" + g.Count)));
                }
                foreach (var lane in lanes) slots.AddRange(lane);
            }
            else
            {
                for (int round = 0; round < groups.Max(g => g.Count); round++)
                    foreach (var group in groups)
                        if (round < group.Count) slots.Add(group);
                for (int i = 0; i < pointCount; i++)
                    sizes[i] = count / pointCount + (i < count % pointCount ? 1 : 0);
                // Spread mixed waves across lanes so the first two special roles
                // (Zryachiy and the Priest) do not start on the same point.
                if (wave.SpreadSpawns)
                    slots = Enumerable.Range(0, pointCount)
                        .SelectMany(lane => slots.Where((_, slot) => slot % pointCount == lane))
                        .ToList();
            }
            if (slots.Count != count || sizes.Sum() != count)
                throw new InvalidOperationException("Inconsistent TD spawn plan.");
            int slotIndex = 0;
            for (int pointIndex = 0; pointIndex < pointCount; pointIndex++)
            {
                var target = config.EnemySpawns[pointIndex];
                int perPoint = sizes[pointIndex];
                var positions = (wave.BySquad || wave.SpreadSpawns) && perPoint > 1
                    ? Spread(target, perPoint, aiTarget.Position) : null;
                for (int i = 1; i <= perPoint; i++)
                {
                    var anchor = anchors.Where(a => !batch.Requests.Any(r =>
                            Vector3.Distance(r.AnchorPosition, a.Point.Position) <= AnchorTolerance * 2f))
                        .OrderBy(a => (a.Point.Position - target.Position).sqrMagnitude).FirstOrDefault();
                    if (anchor == null)
                    {
                        Log("NO_ANCHOR: " + target.Id + "/" + i + "; no requests sent.");
                        return null;
                    }
                    batch.Requests.Add(new SpawnRequest
                    {
                        Target = positions == null ? target : positions[i - 1],
                        Anchor = anchor,
                        AnchorPosition = anchor.Point.Position,
                        Number = i,
                        Role = slots[slotIndex].SpawnRole,
                        Side = slots[slotIndex++].SpawnSide
                    });
                }
            }

            // Keep successful reservations while retrying the failed slot only.
            // No spawn request is dispatched until every slot has a valid profile.
            var reservedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var request in batch.Requests)
            {
                var data = await LoadOneProfileAsync(batch, request, spawner._botCreator,
                    spawner, difficulty, reservedIds);
                if (!batch.IsCurrent()) return null;
                if (data == null)
                {
                    batch.ProfileFailure = true;
                    Log("NO_PROFILE: " + request.Label + "; prepared=" + reservedIds.Count +
                        "/" + count + "; no requests sent.");
                    return null;
                }
                request.Data = data;
                request.ReservedProfileId = data.Profiles[0].Id;
            }
            Log("PROFILES_READY: " + reservedIds.Count + "/" + count);
            // Set each flag immediately before dispatch; no deliberate delay between calls.
            foreach (var request in batch.Requests)
            {
                if (!batch.IsCurrent()) return null;
                request.Sent = true;
                try
                {
                    spawner.TryToSpawnInZoneAndDelay(request.Anchor.Zone, request.Data,
                        withCheckMinMax: false, newWave: true,
                        pointsToSpawn: new List<ISpawnPoint> { request.Anchor.Point }, forcedSpawn: true);
                    TowerDefencePlugin.Trace("[TD Enemy] REQUEST_SENT: " + request.Label + "; anchor=" + Format(request.AnchorPosition) +
                        "; target=" + Format(request.Target.Position));
                }
                catch (Exception ex)
                {
                    Log("REQUEST_ERROR: " + request.Label + "; " + ex);
                }
            }

            for (int i = 0; i < TimeoutSeconds * 4; i++)
            {
                await Task.Delay(250);
                if (!batch.IsCurrent()) return null;
                var owners = controller.Bots?.BotOwners;
                if (owners == null) break;
                foreach (var owner in owners)
                {
                    if (owner == null || owner.GetPlayer == null) continue;
                    var request = batch.Requests.FirstOrDefault(r => !r.Registered && r.ProfileId != null &&
                        r.ProfileId == owner.GetPlayer.ProfileId);
                    if (request == null) continue;
                    request.Registered = true;
                    TowerDefencePlugin.Trace("[TD Enemy] REGISTERED: " + request.Label + "; profile=" + request.ProfileId +
                        "; actual=" + Format(owner.GetPlayer.Position) + "; dead=" + owner.IsDead +
                        "; role=" + owner.Profile.Info.Settings.Role + "; side=" + owner.Profile.Info.Side);
                }
                // A bot can die before the next registration poll. OnDied confirms its owner existed.
                foreach (var request in batch.Requests)
                    if (request.ProfileId != null && WaveManager.DeathRecorded(request.ProfileId))
                        request.Registered = true;
                if (batch.Requests.All(r => r.Registered && r.Created)) break;
            }
            if (!batch.IsCurrent()) return null;
            foreach (var group in batch.Requests.GroupBy(r => r.Target.Id))
                Log("GROUP_RESULT: " + group.Key + "; overridden=" + group.Count(r => r.ProfileId != null) +
                    "/" + group.Count() + "; created=" + group.Count(r => r.Created) + "/" + group.Count() + "; registered=" + group.Count(r => r.Registered) + "/" + group.Count());
            int registered = batch.Requests.Count(r => r.Registered);
            int created = batch.Requests.Count(r => r.Created);
            var finalLiveOwners = controller.Bots?.BotOwners?
                .Where(b => b != null && !b.IsDead)
                .ToArray();
            int alive = finalLiveOwners?.Length ?? 0;
            int tdAliveCount = finalLiveOwners?
                .Count(b => EnemyBehaviourManager.Owns(b)) ?? 0;
            int externalAliveCount = alive - tdAliveCount;
            Log("BATCH_RESULT: created=" + created + "/" + count +
                "; registered=" + registered + "/" + count +
                "; tdAlive=" + tdAliveCount +
                "; externalAlive=" + externalAliveCount +
                "; totalAlive=" + alive);
            if (created != count || registered != count || batch.Requests.Any(r => string.IsNullOrEmpty(r.ProfileId)))
                return null;
            var ids = batch.Requests.Select(r => r.ProfileId!).Distinct(StringComparer.Ordinal).ToArray();
            return ids.Length == count ? ids : null;
        }
        catch (Exception ex)
        {
            Log("ERROR: " + ex);
            return null;
        }
        finally
        {
            try
            {
                if (batch != null && batch.IsCurrent())
                {
                    foreach (var request in batch.Requests)
                    {
                        if (!request.Sent && request.Data != null)
                        {
                            if (!DiscardUnsentData(request.Data, request.Label))
                                batch.ProfileCleanupFailed = true;
                        }
                    }
                    if (batch.ProfileFailure &&
                        !batch.ProfileCleanupFailed &&
                        ReferenceEquals(activeBatch, batch) &&
                        !batch.Requests.Any(r => r.Sent))
                    {
                        Log("WAVE_RETRY_SAFE: no spawn requests sent");
                        onRetrySafe?.Invoke();
                    }
                }
            }
            catch (Exception ex) { Log("PROFILE_CLEANUP_ERROR: " + ex); }
            finally { if (ReferenceEquals(activeBatch, batch)) activeBatch = null; }
        }
    }
}
