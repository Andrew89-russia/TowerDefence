using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using EFT;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace TowerDefence;

// A virtual wall in XZ space: no scene colliders, raycasts or navmesh changes.
// Clips requested motion and checks the actual position after movement and LateUpdate.
public static class ZoneBoundaryManager
{
    private const float Retreat = 0.15f;
    private const float SafeMargin = 0.35f;
    private const float Epsilon = 0.00001f;
    private static bool hookReady;
    private static Func<MovementContext, Vector3>? platformMotion;
    private static ActiveBoundary? active;

    private sealed class ActiveBoundary
    {
        public AbstractGame Game = null!;
        public GameWorld World = null!;
        public Player Player = null!;
        public GameSessionSettings Session = null!;
        public Vector2[] Points = Array.Empty<Vector2>();
        public bool FirstMotion;
        public Vector3 LastSafe;
        public MethodInfo? TeleportMethod;
        public object[]? TeleportArgs;
        public bool Recovering;
        public float NextRecovery;
        public float NextRecoveryLog;
        public bool RecoveryUnavailableLogged;
        public float NextBlockLog;
    }

    public static void TryActivate(GameSessionSettings session)
    {
        active = null;
        if (!hookReady || platformMotion == null)
        {
            Log("BOUNDARY_DISABLED: movement hook unavailable.");
            return;
        }
        try
        {
            if ((!RaidLauncher.IsLaunching && !ReferenceEquals(CoopLink.Session, session)) || !ReferenceEquals(GameSession.Current, session) ||
                !session.IsSupportedZone ||
                !global::Comfort.Common.Singleton<AbstractGame>.Instantiated ||
                global::Comfort.Common.Singleton<AbstractGame>.Instance is not AbstractGame game ||
                !global::Comfort.Common.Singleton<GameWorld>.Instantiated ||
                global::Comfort.Common.Singleton<GameWorld>.Instance is not GameWorld world ||
                !CoopLink.Matches(game, world, session, false) ||
                world.MainPlayer == null || world.MainPlayer.MovementContext == null)
            {
                Log("BOUNDARY_DISABLED: no matching local TowerDefence raid/player.");
                return;
            }

            var path = Path.Combine(
                Path.GetDirectoryName(
                    typeof(TowerDefencePlugin).Assembly.Location)!,
                "Assets", "Zones", session.ZoneConfigFile
);
            var config = JsonConvert.DeserializeObject<ZoneConfig>(File.ReadAllText(path));
            if (config == null || config.SchemaVersion != 1 || config.MapId != "bigmap" ||
                config.ZoneId != session.ZoneId || config.Boundary == null ||
                !config.Boundary.Closed || config.Boundary.Points == null)
                throw new InvalidDataException("Invalid boundary configuration.");

            var points = config.Boundary.Points;
            if (points.Length < 3 || points.Length > 256 ||
                points.Any(p => p == null || !Finite(p.X) || !Finite(p.Y) || !Finite(p.Z)))
                throw new InvalidDataException("Invalid boundary vertices.");

            Vector2[] polygon = points.Select(p => new Vector2(p.X, p.Z)).ToArray();
            ValidatePolygon(polygon);
            Vector3 position = world.MainPlayer.Position;
            if (!Inside(polygon, new Vector2(position.x, position.z)))
                throw new InvalidDataException("Player starts outside the configured boundary.");

            active = new ActiveBoundary
            {
                Game = game,
                World = world,
                Player = world.MainPlayer,
                Session = session,
                Points = polygon,
                NextBlockLog = 0f,
                LastSafe = position
            };
            PrepareRecovery(active);
            var visualState = active!;

            ZoneBoundaryVisuals.TryCreate(
                visualState.Player,
                points.Select(p => new Vector3(p.X, p.Y, p.Z)).ToArray(),
                () => ReferenceEquals(active, visualState),
                () => IsCurrent(visualState));
            Log("BOUNDARY_READY: segments=" + polygon.Length +
                "; map=" + config.MapId +
                "; zone=" + session.ZoneId +
                "; player only");
            for (int i = 0; i < polygon.Length; i++)
                Log("EDGE_" + (i + 1).ToString("D2") + ": " + Format(polygon[i]) +
                    " -> " + Format(polygon[(i + 1) % polygon.Length]));
        }
        catch (Exception ex)
        {
            active = null;
            Log("BOUNDARY_ERROR: " + ex);
        }
    }

    // Called only for a managed movement method, selected by its runtime signature.
    [HarmonyPatch]
    public static class MotionPatch
    {
        private static MethodInfo? FindTarget()
        {
            var matches = typeof(MovementContext)
                .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(m => m.Name == "DirectApplyMotion" && !m.IsAbstract && !m.ContainsGenericParameters)
                .Where(m =>
                {
                    var p = m.GetParameters();
                    return p.Length >= 2 && p[0].ParameterType == typeof(Vector3) &&
                           string.Equals(p[0].Name, "motion", StringComparison.OrdinalIgnoreCase) &&
                           p.Any(a => a.ParameterType == typeof(float) &&
                               string.Equals(a.Name, "deltaTime", StringComparison.OrdinalIgnoreCase));
                }).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        private static bool Prepare()
        {
            hookReady = false;
            try
            {
                var target = FindTarget();
                var getter = typeof(MovementContext).GetProperty("PlatformMotion",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetGetMethod(true);
                if (target == null || getter == null || getter.ReturnType != typeof(Vector3))
                {
                    Log("HOOK_UNAVAILABLE: expected DirectApplyMotion(motion, deltaTime, ...) and PlatformMotion.");
                    foreach (var method in typeof(MovementContext).GetMethods(
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                        .Where(m => m.Name == "DirectApplyMotion"))
                        Log("MOTION_SIGNATURE: " + method);
                    return false;
                }
                platformMotion = (Func<MovementContext, Vector3>)Delegate.CreateDelegate(
                    typeof(Func<MovementContext, Vector3>), getter);
                hookReady = true;
                Log("HOOK_READY: " + target);
                return true;
            }
            catch (Exception ex)
            {
                Log("HOOK_UNAVAILABLE: " + ex.Message);
                return false;
            }
        }

        private static MethodBase TargetMethod() => FindTarget()!;

        [HarmonyPrefix]
        private static void Prefix(MovementContext __instance, ref Vector3 __0)
        {
            var state = active;
            if (state == null) return;
            try
            {
                if (!IsCurrent(state)) return;
                if (state.Recovering || !ReferenceEquals(__instance, state.Player.MovementContext)) return;
                if (!state.FirstMotion)
                {
                    state.FirstMotion = true;
                    Log("PLAYER_MOTION_ACTIVE");
                }

                Vector3 pos = state.Player.Position;
                Vector2 start = new Vector2(pos.x, pos.z);
                var platform = platformMotion!(__instance);
                if (!Inside(state.Points, start))
                {
                    // Do not allow unrestricted motion while recovery is pending.
                    // Cancel horizontal requested motion, including platform motion.
                    __0.x = -platform.x;
                    __0.z = -platform.z;
                    return;
                }
                RememberSafe(state, pos);
                Vector2 motion = new Vector2(__0.x + platform.x, __0.z + platform.z);
                float length = motion.magnitude;
                if (length <= Epsilon || !Finite(length)) return;
                bool crosses = FirstCrossing(state.Points, start, motion, out float fraction, out int edge);
                if (!crosses)
                {
                    if (Inside(state.Points, start + motion)) return;
                    // Numerical edge cases: never approve an outside endpoint.
                    fraction = 0f;
                }

                // Stay just inside the first crossed edge. Preserve vertical movement.
                // A first test intentionally stops the outward step rather than sliding.
                float allowed = Mathf.Max(0f, fraction - Retreat / length);
                if (!Inside(state.Points, start + motion * allowed)) allowed = 0f;
                Vector2 clipped = motion * allowed;
                __0.x = clipped.x - platform.x;
                __0.z = clipped.y - platform.z;
                if (Time.unscaledTime >= state.NextBlockLog)
                {
                    state.NextBlockLog = Time.unscaledTime + 1f;
                    TowerDefencePlugin.Trace("[TD Boundary] BLOCKED: edge=" + (edge + 1) + "; position=" + Format(start));
                }
            }
            catch (Exception ex)
            {
                if (Time.unscaledTime >= state.NextBlockLog)
                {
                    state.NextBlockLog = Time.unscaledTime + 1f;
                    Log("MOTION_ERROR: " + ex);
                }
            }
        }
        [HarmonyPostfix]
        private static void Postfix(MovementContext __instance)
        {
            var state = active;
            if (state == null || state.Recovering || !IsCurrent(state)) return;
            if (!ReferenceEquals(__instance, state.Player.MovementContext)) return;
            // Some position values are finalized later in the frame; LateUpdate
            // checks again after this movement path has finished.
            CheckActualPosition(state, "motion");
        }
    }

    // The supplied LocalGame class declares this override (not a generic base method).
    [HarmonyPatch(typeof(LocalGame), nameof(LocalGame.LateUpdate))]
    public static class FramePatch
    {
        [HarmonyPostfix]
        private static void Postfix(LocalGame __instance)
        {
            var state = active;
            if (state == null || !ReferenceEquals(state.Game, __instance) ||
                state.Recovering || !IsCurrent(state)) return;
            CheckActualPosition(state, "frame");
        }
    }

    internal static bool IsBound(AbstractGame source) => active != null && ReferenceEquals(active.Game, source);
    internal static void CoopFrame(AbstractGame source)
    {
        var state = active;
        if (state != null && ReferenceEquals(state.Game, source) && !state.Recovering && IsCurrent(state))
            CheckActualPosition(state, "coop frame");
    }
    internal static void EndCoop(AbstractGame source)
    {
        if (IsBound(source)) active = null;
    }

    private static bool IsCurrent(ActiveBoundary state)
    {
        if (state.Game == null || state.World == null || state.Player == null ||
            !ReferenceEquals(GameSession.Current, state.Session) ||
            !global::Comfort.Common.Singleton<AbstractGame>.Instantiated ||
            !ReferenceEquals(global::Comfort.Common.Singleton<AbstractGame>.Instance, state.Game) ||
            !global::Comfort.Common.Singleton<GameWorld>.Instantiated ||
            !ReferenceEquals(global::Comfort.Common.Singleton<GameWorld>.Instance, state.World) ||
            !ReferenceEquals(state.World.MainPlayer, state.Player))
        {
            if (ReferenceEquals(active, state)) active = null;
            Log("BOUNDARY_RESET: raid changed.");
            return false;
        }
        // Never reposition a dead player or a raid that is being closed.
        return state.Game.Status == GameStatus.Started;
    }

    private static void PrepareRecovery(ActiveBoundary state)
    {
        // The actual EFT assembly is not available at build time here. Resolve
        // only a position-only Teleport or one with an optional boolean flag.
        // Do not set transform.position directly: it can desync the controller.
        var methods = state.Player.GetType().GetMethods(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(m => m.Name == "Teleport" && !m.IsStatic && !m.IsAbstract &&
                        !m.ContainsGenericParameters && m.ReturnType == typeof(void))
            .ToArray();
        var candidates = methods.Where(m =>
        {
            var args = m.GetParameters();
            return args.Length == 1 && args[0].ParameterType == typeof(Vector3);
        }).ToArray();
        if (candidates.Length == 0)
        {
            candidates = methods.Where(m =>
            {
                var args = m.GetParameters();
                return args.Length == 2 && args[0].ParameterType == typeof(Vector3) &&
                       args[1].ParameterType == typeof(bool) &&
                       (args[1].IsOptional || string.Equals(args[1].Name, "isInitialization", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(args[1].Name, "onServerToo", StringComparison.OrdinalIgnoreCase));
            }).ToArray();
        }
        if (candidates.Length != 1)
        {
            Log("RECOVERY_UNAVAILABLE: no unique compatible Player.Teleport.");
            foreach (var m in methods) Log("TELEPORT_SIGNATURE: " + m);
            return;
        }
        state.TeleportMethod = candidates[0];
        var parameters = candidates[0].GetParameters();
        state.TeleportArgs = new object[parameters.Length];
        if (parameters.Length == 2)
            state.TeleportArgs[1] = false; // Local raid; never request a server teleport.
        Log("RECOVERY_READY: " + state.TeleportMethod);
    }

    private static void RememberSafe(ActiveBoundary state, Vector3 pos)
    {
        if (!Finite(pos.x) || !Finite(pos.y) || !Finite(pos.z)) return;
        var point = new Vector2(pos.x, pos.z);
        if (!Inside(state.Points, point)) return;
        for (int i = 0; i < state.Points.Length; i++)
        {
            var a = state.Points[i];
            var d = state.Points[(i + 1) % state.Points.Length] - a;
            float t = Mathf.Clamp01(Vector2.Dot(point - a, d) / d.sqrMagnitude);
            if ((point - (a + d * t)).sqrMagnitude < SafeMargin * SafeMargin) return;
        }
        state.LastSafe = pos;
    }

    private static void CheckActualPosition(ActiveBoundary state, string source)
    {
        try
        {
            if (state.Recovering || !IsCurrent(state) ||
                state.Player.HealthController == null || !state.Player.HealthController.IsAlive) return;
            Vector3 actual = state.Player.Position;
            if (!Finite(actual.x) || !Finite(actual.y) || !Finite(actual.z)) return;
            if (Inside(state.Points, new Vector2(actual.x, actual.z)))
            {
                RememberSafe(state, actual);
                return;
            }
            if (state.TeleportMethod == null || state.TeleportArgs == null)
            {
                if (!state.RecoveryUnavailableLogged)
                {
                    state.RecoveryUnavailableLogged = true;
                    Log("OUTSIDE_ZONE: " + Format(new Vector2(actual.x, actual.z)) + "; recovery unavailable");
                }
                return;
            }
            if (Time.unscaledTime < state.NextRecovery) return;
            state.NextRecovery = Time.unscaledTime + 0.1f;
            state.Recovering = true;
            try
            {
                Vector3 safe = state.LastSafe;
                state.TeleportArgs[0] = safe;
                state.TeleportMethod.Invoke(state.Player, state.TeleportArgs);
                var corrected = state.Player.Position;
                bool inside = Inside(state.Points, new Vector2(corrected.x, corrected.z));
                if (Time.unscaledTime >= state.NextRecoveryLog)
                {
                    state.NextRecoveryLog = Time.unscaledTime + 1f;
                    Log((inside ? "RECOVERY_OK" : "RECOVERY_PENDING") + ": source=" + source +
                        "; outside=" + actual + "; target=" + safe + "; actual=" + corrected);
                }
            }
            finally { state.Recovering = false; }
        }
        catch (Exception ex)
        {
            if (Time.unscaledTime >= state.NextRecoveryLog)
            {
                state.NextRecoveryLog = Time.unscaledTime + 1f;
                Log("RECOVERY_ERROR: " + ex);
            }
        }
    }

    // LocalGame.CleanUp is confirmed in the decompiled class for this game build.
    [HarmonyPatch(typeof(LocalGame), nameof(LocalGame.CleanUp))]
    public static class CleanupPatch
    {
        [HarmonyPrefix]
        private static void Prefix(LocalGame __instance)
        {
            if (active == null || !ReferenceEquals(active.Game, __instance)) return;
            active = null;
            Log("BOUNDARY_RESET: raid cleanup.");
        }
    }

    private static bool FirstCrossing(Vector2[] p, Vector2 start, Vector2 motion,
        out float fraction, out int edge)
    {
        fraction = 1f;
        edge = -1;
        for (int i = 0; i < p.Length; i++)
        {
            Vector2 a = p[i];
            Vector2 side = p[(i + 1) % p.Length] - a;
            float denominator = Cross(motion, side);
            if (Mathf.Abs(denominator) < Epsilon) continue;
            Vector2 diff = a - start;
            float t = Cross(diff, side) / denominator;
            float u = Cross(diff, motion) / denominator;
            if (t < -Epsilon || t > fraction || u < -Epsilon || u > 1f + Epsilon) continue;
            // Allow inward movement from a point exactly on the edge.
            if (t <= Epsilon && Inside(p, start + motion * Mathf.Min(1f, 0.01f / motion.magnitude))) continue;
            fraction = Mathf.Clamp01(t);
            edge = i;
        }
        return edge >= 0;
    }

    private static bool Inside(Vector2[] p, Vector2 v)
    {
        bool inside = false;
        for (int i = 0, j = p.Length - 1; i < p.Length; j = i++)
        {
            Vector2 a = p[j], b = p[i];
            Vector2 d = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(v - a, d) / d.sqrMagnitude);
            if ((v - (a + d * t)).sqrMagnitude <= 0.00000001f) return true;
            if ((a.y > v.y) != (b.y > v.y) &&
                v.x < (b.x - a.x) * (v.y - a.y) / (b.y - a.y) + a.x)
                inside = !inside;
        }
        return inside;
    }

    private static void ValidatePolygon(Vector2[] p)
    {
        double twiceArea = 0;
        for (int i = 0; i < p.Length; i++)
        {
            Vector2 a = p[i], b = p[(i + 1) % p.Length];
            if ((b - a).sqrMagnitude < 0.0001f) throw new InvalidDataException("Duplicate boundary vertices.");
            twiceArea += (double)a.x * b.y - (double)b.x * a.y;
        }
        if (Math.Abs(twiceArea) < 0.01) throw new InvalidDataException("Zero-area boundary.");
        // Nonadjacent edges must not intersect or touch.
        for (int i = 0; i < p.Length; i++)
            for (int j = i + 1; j < p.Length; j++)
            {
                if (j == i + 1 || (i == 0 && j == p.Length - 1)) continue;
                if (SegmentsIntersect(p[i], p[(i + 1) % p.Length], p[j], p[(j + 1) % p.Length]))
                    throw new InvalidDataException("Self-intersecting boundary.");
            }
    }

    private static bool SegmentsIntersect(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        float abC = Cross(b - a, c - a), abD = Cross(b - a, d - a);
        float cdA = Cross(d - c, a - c), cdB = Cross(d - c, b - c);
        if (((abC > Epsilon && abD < -Epsilon) || (abC < -Epsilon && abD > Epsilon)) &&
            ((cdA > Epsilon && cdB < -Epsilon) || (cdA < -Epsilon && cdB > Epsilon))) return true;
        return (Mathf.Abs(abC) <= Epsilon && InBounds(a, b, c)) ||
               (Mathf.Abs(abD) <= Epsilon && InBounds(a, b, d)) ||
               (Mathf.Abs(cdA) <= Epsilon && InBounds(c, d, a)) ||
               (Mathf.Abs(cdB) <= Epsilon && InBounds(c, d, b));
    }

    private static bool InBounds(Vector2 a, Vector2 b, Vector2 v) =>
        v.x >= Mathf.Min(a.x, b.x) - Epsilon && v.x <= Mathf.Max(a.x, b.x) + Epsilon &&
        v.y >= Mathf.Min(a.y, b.y) - Epsilon && v.y <= Mathf.Max(a.y, b.y) + Epsilon;
    private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
    private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    private static string Format(Vector2 v) => string.Format(CultureInfo.InvariantCulture, "({0:F3}, {1:F3})", v.x, v.y);
    private static void Log(string message) => TowerDefencePlugin.LogInfoStatic("[TD Boundary] " + message);

    private sealed class ZoneConfig
    {
        [JsonProperty("schemaVersion", Required = Required.Always)] public int SchemaVersion { get; set; }
        [JsonProperty("mapId", Required = Required.Always)] public string MapId { get; set; } = "";
        [JsonProperty("zoneId", Required = Required.Always)] public string ZoneId { get; set; } = "";
        [JsonProperty("boundary", Required = Required.Always)] public BoundaryConfig? Boundary { get; set; }
    }
    private sealed class BoundaryConfig
    {
        [JsonProperty("closed", Required = Required.Always)] public bool Closed { get; set; }
        [JsonProperty("points", Required = Required.Always)] public PointConfig[]? Points { get; set; }
    }
    private sealed class PointConfig
    {
        [JsonProperty("x", Required = Required.Always)] public float X { get; set; }
        [JsonProperty("y", Required = Required.Always)] public float Y { get; set; }
        [JsonProperty("z", Required = Required.Always)] public float Z { get; set; }
    }
}
