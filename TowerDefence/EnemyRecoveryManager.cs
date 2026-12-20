
using EFT.HealthSystem;
using EFT.Ballistics;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using EFT;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.AI;

namespace TowerDefence;

internal sealed class EnemyRecoveryManager
{
    private const float RecentEnemyTimeout = 20f;
    private const float RecentDamageTimeout = 15f;
    private const float BusyGracePeriod = 5f;
    private const float CheckInterval = 1f;
    private const float StuckTimeout = 30f;
    private const float InsideStuckTimeout = 60f;
    private const float RecoveryTimeout = 20f;
    private const float MinMovement = 2f;
    private const float MinPlayerDistance = 15f;
    private const float TerritoryMargin = 25f;

    private sealed class BotState
    {
        public Vector3 LastPosition;
        public float LastMovement;
        public float LastBusy;
        public float NextReport;
        public float OutsideSince = -1f;

        public bool RecoveryAttempted;
        public bool WaitingForRecovery;
        public bool RemovalReported;
        public float NextRemovalAttempt;

        public float RecoveryStarted;
        public Vector3 RecoveryPoint;
        public Vector3 RecoveryPosition;
        public bool RecoveryArrivalConfirmed;

        public float NextAttempt;
        public float NextBusyError;
        public float ActiveSince = -1f;
    }

    private sealed class ZonePoint
    {
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }

        public Vector3 Position => new Vector3(X, Y, Z);
    }

    private sealed class BoundaryConfig
    {
        public ZonePoint[] Points { get; set; } =
            Array.Empty<ZonePoint>();
    }

    private sealed class ZoneConfig
    {
        public string MapId { get; set; } = "";
        public string ZoneId { get; set; } = "";

        public ZonePoint? PlayerSpawn { get; set; }
        public ZonePoint? AiTarget { get; set; }

        public BoundaryConfig Boundary { get; set; } = new();

        public ZonePoint[] EnemySpawns { get; set; } =
            Array.Empty<ZonePoint>();
    }

    private readonly Dictionary<string, BotState> tracked = new();

    private Vector2[] polygon = Array.Empty<Vector2>();
    private Vector3 destination;

    private float minX, maxX, minZ, maxZ;
    private float nextCheck;

    private bool initialized;
    private bool tickReported;
    private bool disabled;

    private static void Log(string message)
    {
        TowerDefencePlugin.LogInfoStatic(
            "[TD Recovery] " + message);
    }

    internal void Reset()
    {
        tracked.Clear();
        nextCheck = 0f;
        tickReported = false;

        initialized = false;
        disabled = false;

        polygon = Array.Empty<Vector2>();
        destination = Vector3.zero;

        Log("WAVE_RESET");
    }

    private bool Initialize()
    {
        if (disabled)
            return false;

        if (initialized)
            return true;

        try
        {
            var session = GameSession.Current;

            if (session == null || !session.IsSupportedZone)
                return false;

            string path = Path.Combine(
                Path.GetDirectoryName(
                    typeof(TowerDefencePlugin).Assembly.Location)!,
                "Assets", "Zones", session.ZoneConfigFile);

            Log("RECOVERY_CONFIG: " + session.ZoneConfigFile);

            var config = JsonConvert.DeserializeObject<ZoneConfig>(
                File.ReadAllText(path));

            if (config == null ||
                config.MapId != "bigmap" ||
                config.ZoneId != session.ZoneId ||
                config.Boundary == null ||
                config.Boundary.Points == null ||
                config.Boundary.Points.Length < 3 ||
                config.EnemySpawns == null ||
                config.EnemySpawns.Length < 1)
            {
                throw new InvalidDataException(
                    "Invalid recovery zone: "
                    + session.ZoneConfigFile);
            }

            // Используем отдельную цель движения,
            // если она указана в конфигурации.
            var recoveryTarget = config.AiTarget ?? config.PlayerSpawn;

            if (recoveryTarget == null)
            {
                throw new InvalidDataException(
                    "Missing recovery target: "
                    + session.ZoneConfigFile);
            }

            destination = recoveryTarget.Position;

            Log("RECOVERY_TARGET: zone=" + session.ZoneId +
                "; position=" + destination.ToString("F3"));

            polygon = config.Boundary.Points
                .Select(p => new Vector2(p.X, p.Z))
                .ToArray();

            var points = config.Boundary.Points
                .Concat(config.EnemySpawns)
                .ToArray();

            minX = points.Min(p => p.X) - TerritoryMargin;
            maxX = points.Max(p => p.X) + TerritoryMargin;
            minZ = points.Min(p => p.Z) - TerritoryMargin;
            maxZ = points.Max(p => p.Z) + TerritoryMargin;

            initialized = true;

            Log("SYSTEM_READY");

            return true;
        }
        catch (Exception ex)
        {
            disabled = true;
            Log("INITIALIZATION_ERROR: " + ex);
            return false;
        }
    }

    private static float Distance(Vector3 a, Vector3 b)
    {
        float x = a.x - b.x;
        float z = a.z - b.z;

        return Mathf.Sqrt(x * x + z * z);
    }

    private bool Inside(Vector3 position)
    {
        bool inside = false;

        for (int i = 0, j = polygon.Length - 1;
             i < polygon.Length; j = i++)
        {
            Vector2 a = polygon[i];
            Vector2 b = polygon[j];

            if ((a.y > position.z) !=
                (b.y > position.z) &&
                position.x <
                (b.x - a.x) *
                (position.z - a.y) /
                (b.y - a.y) + a.x)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    private bool OutsideTerritory(Vector3 position)
    {
        return position.x < minX || position.x > maxX ||
               position.z < minZ || position.z > maxZ;
    }


    private static bool IsBusy(
        BotOwner bot,
        BotState state,
        out string reason)
    {
        string component = "BotState";
        reason = "None";

        try
        {
            if (bot.BotState != EBotState.Active)
            {
                state.ActiveSince = -1f;
                reason = "NotActive";
                return true;
            }

            if (state.ActiveSince < 0f)
                state.ActiveSince = Time.time;

            // Даём оружейному контроллеру время на инициализацию.
            if (Time.time - state.ActiveSince < BusyGracePeriod)
            {
                reason = "Initializing";
                return true;
            }

            component = "Memory";
            var memory = bot.Memory;

            if (memory == null)
            {
                reason = "MemoryUnavailable";
                return true;
            }

            float now = Time.time;

            // Бот находится под обстрелом.
            if (memory.IsUnderFire)
            {
                reason = "UnderFire";
                return true;
            }

            // Недавно получил урон.
            if (now - memory.LastTimeHit < RecentDamageTimeout)
            {
                reason = "RecentDamage";
                return true;
            }

            if (now - memory.UnderFireTime < RecentDamageTimeout)
            {
                reason = "RecentFire";
                return true;
            }

            // Проверяем реальное состояние противника,
            // а не просто наличие цели в памяти.
            component = "Enemy";

            var enemy = memory.GoalEnemy;

            if (enemy != null)
            {
                if (enemy.IsVisible)
                {
                    reason = "EnemyVisible";
                    return true;
                }

                if (enemy.CanShoot)
                {
                    reason = "CanShoot";
                    return true;
                }

                if (now - enemy.PersonalLastSeenTime <
                    RecentEnemyTimeout)
                {
                    reason = "EnemyRecentlySeen";
                    return true;
                }

                if (now - memory.EnemySetTime <
                    RecentEnemyTimeout)
                {
                    reason = "EnemyRecentlyAssigned";
                    return true;
                }
            }

            component = "Medicine";

            if (bot.Medecine?.Using == true)
            {
                reason = "Medicine";
                return true;
            }

            component = "WeaponManager";
            var weapons = bot.WeaponManager;

            component = "Reload";
            var reload = weapons?.Reload;

            component = "Reloading";
            if (reload?.Reloading == true)
            {
                reason = "Reloading";
                return true;
            }

            // Старая информация о противнике сама по себе
            // больше не блокирует восстановление.
            reason = enemy != null ? "StaleEnemyMemory" : "None";

            return false;
        }
        catch (NullReferenceException ex)
        {
            reason = component + "_Unavailable";

            if (Time.time >= state.NextBusyError)
            {
                state.NextBusyError = Time.time + 15f;

                Log("BUSY_CHECK_ERROR: profile=" +
                    bot.GetPlayer?.ProfileId +
                    "; component=" + component +
                    "; " + ex);
            }

            return true;
        }
    }


    private bool FindRecoveryPoint(
        GameWorld world,
        BotOwner[] owners,
        out Vector3 result)
    {
        result = default;

        if (world.MainPlayer == null)
            return false;

        if (!NavMesh.SamplePosition(
            destination, out var end, 3f, -1))
            return false;

        var path = new NavMeshPath();

        foreach (float radius in new[] { 16f, 24f, 32f })
        {
            for (int i = 0; i < 16; i++)
            {
                float angle = i * Mathf.PI * 2f / 16f;

                Vector3 probe = destination + new Vector3(
                    Mathf.Cos(angle) * radius,
                    0f,
                    Mathf.Sin(angle) * radius);

                if (!NavMesh.SamplePosition(
                    probe, out var hit, 2f, -1))
                    continue;

                Vector3 point = hit.position;

                if (!Inside(point))
                    continue;

                if (Mathf.Abs(point.y - end.position.y) > 2.5f)
                    continue;

                if (Distance(point, world.MainPlayer.Position)
                    < MinPlayerDistance)
                    continue;

                if (owners.Any(b =>
                    b != null && !b.IsDead &&
                    b.GetPlayer != null &&
                    Distance(point, b.GetPlayer.Position) < 3f))
                    continue;

                if (!NavMesh.CalculatePath(
                        point, end.position, -1, path) ||
                    path.status != NavMeshPathStatus.PathComplete)
                    continue;

                result = point;
                return true;
            }
        }

        return false;
    }

    private static bool TryTeleport(
        BotOwner bot, Vector3 position)
    {
        try
        {
            var player = bot.GetPlayer;

            if (player == null || bot.IsDead)
                return false;

            var method = player.GetType().GetMethod(
                "Teleport",
                BindingFlags.Instance |
                BindingFlags.Public |
                BindingFlags.NonPublic,
                null,
                new[] { typeof(Vector3), typeof(bool) },
                null);

            if (method == null)
            {
                Log("TELEPORT_METHOD_NOT_FOUND");
                return false;
            }

            var flag = method.GetParameters()[1];

            if (!flag.IsOptional &&
                flag.Name != "isInitialization" &&
                flag.Name != "onServerToo")
            {
                Log("TELEPORT_SIGNATURE_UNVERIFIED");
                return false;
            }

            method.Invoke(player, new object[] {
                position, false
            });

            return true;
        }
        catch (Exception ex)
        {
            Log("TELEPORT_ERROR: " + ex);
            return false;
        }
    }

    internal void Tick(
        AbstractGame game,
        GameWorld world,
        IEnumerable<BotOwner> bots,
        HashSet<string> expected,
        HashSet<string> deaths)
    {
        if (!tickReported)
        {
            tickReported = true;

            Log("MONITOR_STARTED: status=" + game.Status +
                "; expected=" + expected.Count);
        }
        if (Time.time < nextCheck ||
            game.Status != GameStatus.Started)
            return;

        nextCheck = Time.time + CheckInterval;

        if (!Initialize())
            return;

        var owners = bots.ToArray();

        foreach (var bot in owners)
        {
            try
            {
                if (bot == null || bot.IsDead ||
                    bot.GetPlayer == null ||
                    !EnemyBehaviourManager.Owns(bot) ||
                    bot.GetPlayer.HealthController?.IsAlive != true)
                    continue;

                string id = bot.GetPlayer.ProfileId;

                if (!expected.Contains(id) ||
                    deaths.Contains(id))
                    continue;

                ProcessBot(game, world, owners, bot, id);
            }
            catch (Exception ex)
            {
                Log("BOT_CHECK_ERROR: " + ex);
            }
        }
    }


    private void TryRemoveStuckBot(
        AbstractGame game,
        GameWorld world,
        BotOwner bot,
        BotState state,
        string id)
    {
        float now = Time.time;

        if (state.RemovalReported ||
            now < state.NextRemovalAttempt)
            return;

        state.NextRemovalAttempt = now + 15f;

        try
        {
            // Пока разрешаем только одиночный режим.
            if (!(game is LocalGame) ||
                game.Status != GameStatus.Started)
                return;

            if (bot == null ||
                bot.IsDead ||
                bot.BotState != EBotState.Active ||
                !EnemyBehaviourManager.Owns(bot))
                return;

            var player = bot.GetPlayer;
            var mainPlayer = world.MainPlayer;

            if (player == null ||
                mainPlayer == null ||
                player == mainPlayer ||
                player.ProfileId != id ||
                mainPlayer.HealthController?.IsAlive != true)
                return;

            // Повторно проверяем расстояние до игрока.
            if (Distance(player.Position, mainPlayer.Position)
                < MinPlayerDistance)
                return;

            // Повторно проверяем боевое состояние.
            if (IsBusy(bot, state, out _))
                return;

            // Используем только подтверждённый
            // штатный контроллер здоровья EFT.
            if (player.HealthController
                is not ActiveHealthController health)
            {
                Log("REMOVE_CONTROLLER_UNAVAILABLE: " + id);
                return;
            }

            if (!health.IsAlive)
                return;

            Log("REMOVE_REQUESTED: " + id +
                "; position=" + player.Position.ToString("F2"));

            health.Kill(EDamageType.Undefined);

            if (!health.IsAlive)
            {
                state.RemovalReported = true;
                state.WaitingForRecovery = false;

                Log("REMOVE_CONFIRMED: " + id);
            }
            else
            {
                Log("REMOVE_NOT_CONFIRMED: " + id);
            }
        }
        catch (Exception ex)
        {
            Log("REMOVE_ERROR: " + id + "; " + ex);
        }
    }


    private void ProcessBot(
        AbstractGame game,
        GameWorld world,
        BotOwner[] owners,
        BotOwner bot,
        string id)
    {
        float now = Time.time;
        Vector3 position = bot.GetPlayer.Position;

        if (!tracked.TryGetValue(id, out var state))
        {
            state = new BotState
            {
                LastPosition = position,
                LastMovement = now,
                LastBusy = now
            };

            tracked.Add(id, state);
            return;
        }

        bool inside = Inside(position);
        bool busy = IsBusy(bot, state, out string busyReason);

        if (!busy &&
    world.MainPlayer != null &&
    Distance(position, world.MainPlayer.Position)
        < MinPlayerDistance)
        {
            busy = true;
            busyReason = "PlayerNearby";
        }

        // Отслеживаем реальное перемещение.
        if (Distance(position, state.LastPosition) >= MinMovement)
        {
            state.LastPosition = position;
            state.LastMovement = now;
        }

        // Отслеживаем выход за допустимую территорию.
        if (OutsideTerritory(position))
        {
            if (state.OutsideSince < 0f)
                state.OutsideSince = now;
        }
        else
        {
            state.OutsideSince = -1f;
        }

        // Проверка результата восстановления.
        if (state.WaitingForRecovery)
        {
            if (!state.RecoveryArrivalConfirmed)
            {
                bool arrived =
                    inside &&
                    Distance(position, state.RecoveryPoint) <= 5f &&
                    Mathf.Abs(
                        position.y - state.RecoveryPoint.y) <= 3f;

                if (arrived)
                {
                    state.RecoveryArrivalConfirmed = true;
                    state.RecoveryPosition = position;
                    state.RecoveryStarted = now;
                    state.LastPosition = position;
                    state.LastMovement = now;

                    Log("RETURN_CONFIRMED: " + id +
                        "; position=" + position);

                    return;
                }

                if (now - state.RecoveryStarted >= RecoveryTimeout)
                {
                    state.WaitingForRecovery = false;

                    Log("RETURN_NOT_CONFIRMED: " + id +
                        "; position=" + position);
                }

                return;
            }

            // Телепортация сама по себе не считается
            // восстановлением движения.
            bool recovered =
                inside &&
                Distance(position, state.RecoveryPosition)
                    >= MinMovement;

            if (recovered)
            {
                state.WaitingForRecovery = false;
                state.RecoveryAttempted = false;
                state.RecoveryArrivalConfirmed = false;
                state.RemovalReported = false;

                state.LastPosition = position;
                state.LastMovement = now;
                state.LastBusy = now;
                state.OutsideSince = -1f;
                state.NextAttempt = now + 30f;

                Log("RECOVERY_SUCCESS: " + id +
                    "; position=" + position.ToString("F2"));

                return;
            }

            // Не считаем бота зависшим во время боя.
            if (busy || bot.BotState != EBotState.Active)
            {
                state.RecoveryStarted = now;
                return;
            }

            if (now - state.RecoveryStarted >= RecoveryTimeout &&
                !state.RemovalReported)
            {
                TryRemoveStuckBot(
                    game, world, bot, state, id);
            }

            return;
        }

        float idleTime = now - state.LastMovement;

        float timeout = inside
            ? InsideStuckTimeout
            : StuckTimeout;

        if (idleTime >= timeout && now >= state.NextReport)
        {
            state.NextReport = now + 15f;

            Log("BOT_IDLE: " + id +
                "; position=" + position.ToString("F2") +
                "; inside=" + inside +
                "; idle=" + idleTime.ToString("F1") +
                "; busy=" + busy +
                "; reason=" + busyReason +
                "; state=" + bot.BotState);
        }

        if (busy || bot.BotState != EBotState.Active)
        {
            state.LastBusy = now;
            return;
        }

        bool stuck =
            idleTime >= timeout &&
            now - state.LastBusy >= BusyGracePeriod;

        bool escaped =
            state.OutsideSince >= 0f &&
            now - state.OutsideSince >= StuckTimeout;

        if (!stuck && !escaped)
            return;

        if (state.RecoveryAttempted)
        {
            if (!state.RemovalReported)
            {
                TryRemoveStuckBot(
                    game, world, bot, state, id);
            }

            return;
        }

        if (now < state.NextAttempt)
            return;

        state.NextAttempt = now + 15f;

        // Пока сетевое возвращение не реализовано,
        // не расходуем попытку восстановления в Fika.
        if (!(game is LocalGame))
        {
            Log("FIKA_RETURN_PENDING: " + id);
            return;
        }

        Log((escaped ? "BOT_ESCAPED: " : "BOT_STUCK: ") +
            id + "; position=" + position);

        if (!FindRecoveryPoint(world, owners, out var point))
        {
            Log("NO_SAFE_RECOVERY_POINT: " + id);
            return;
        }

        if (!TryTeleport(bot, point))
        {
            Log("RETURN_FAILED: " + id);
            return;
        }

        state.RecoveryAttempted = true;

        state.WaitingForRecovery = true;
        state.RecoveryArrivalConfirmed = false;
        state.RecoveryStarted = now;
        state.RecoveryPoint = point;

        Log("RETURN_REQUESTED: " + id +
            "; destination=" + point);
    }

}
