using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using EFT;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace TowerDefence;

// Only changes the initial human player creation for our local TD launch.
[HarmonyPatch]
public static class PlayerSpawnPatch
{
    private static MethodInfo? FindTarget()
    {
        var matches = typeof(LocalPlayer)
            .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(m => m.Name == "Create" && !m.ContainsGenericParameters &&
                        m.ReturnType == typeof(Task<LocalPlayer>))
            .Where(m =>
            {
                var p = m.GetParameters();
                // Signature used by BaseLocalGame.vmethod_3 in EFT 40743.
                return p.Length == 21 &&
                       p[0].ParameterType == typeof(GameWorld) &&
                       p[1].ParameterType == typeof(int) &&
                       p[2].ParameterType == typeof(Vector3) &&
                       p[3].ParameterType == typeof(Quaternion) &&
                       p[4].ParameterType == typeof(string) &&
                       p[5].ParameterType == typeof(string) &&
                       p[6].ParameterType.Name == "EPointOfView" &&
                       p[7].ParameterType == typeof(Profile) &&
                       p[8].ParameterType == typeof(bool);
            }).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static bool Prepare()
    {
        bool found = FindTarget() != null;
        Log(found ? "HOOK_READY: LocalPlayer.Create" : "HOOK_UNAVAILABLE: LocalPlayer.Create");
        return found;
    }

    private static MethodBase TargetMethod() => FindTarget()!;

    [HarmonyPrefix]
    private static void Prefix(GameWorld __0, ref Vector3 __2, ref Quaternion __3,
        Profile __7, bool __8)
    {
        var session = GameSession.Current;
        if (!RaidLauncher.IsLaunching || session == null || __8 ||
            !session.IsSupportedZone)
            return;

        try
        {
            // Do not affect bot factories, hideout, or an unrelated game world.
            if (!global::Comfort.Common.Singleton<AbstractGame>.Instantiated ||
                !(global::Comfort.Common.Singleton<AbstractGame>.Instance is LocalGame game) ||
                !ReferenceEquals(game.GameWorld, __0) ||
                game.Location == null || game.Location.Id != "bigmap" ||
                game.Profile == null || __7 == null || game.Profile.Id != __7.Id)
                return;

            ReadSpawn(session, out var position, out var rotation);
            Log("ORIGINAL_POSITION: " + Format(__2));
            __2 = position;
            __3 = rotation;
            Log("PLAYER_SPAWN_OVERRIDE: " + Format(position));
        }
        catch (Exception ex)
        {
            Log("ERROR: " + ex);
        }
    }

    internal static void ReadSpawn(GameSessionSettings session, out Vector3 position, out Quaternion rotation)
    {
        if (!session.IsSupportedZone)
            throw new InvalidDataException(
                "Неизвестная игровая зона: " + session.ZoneId);

        var path = Path.Combine(
            Path.GetDirectoryName(
                typeof(TowerDefencePlugin).Assembly.Location)!,
            "Assets", "Zones", session.ZoneConfigFile
        );

        Log("SPAWN_CONFIG: " + session.ZoneConfigFile);
        if (!File.Exists(path))
        {
            Log("CONFIG_MISSING: " + path);
            throw new InvalidDataException(
                "Проверьте Assets/Zones/" + session.ZoneConfigFile);
        }

        var zone = JsonConvert.DeserializeObject<ZoneConfig>(File.ReadAllText(path));
        if (zone == null || zone.SchemaVersion != 1 || zone.MapId != "bigmap" ||
            zone.ZoneId != session.ZoneId || zone.PlayerSpawn == null ||
            zone.PlayerSpawn.Id != "PLAYER_SPAWN")
        {
            Log("CONFIG_INVALID: map, zone, schema or spawn ID mismatch.");
            throw new InvalidDataException(
                "Проверьте Assets/Zones/" + session.ZoneConfigFile);
        }

        var spawn = zone.PlayerSpawn;
        if (!Finite(spawn.X) || !Finite(spawn.Y) || !Finite(spawn.Z) ||
            !Finite(spawn.Yaw) || spawn.Yaw < 0f || spawn.Yaw >= 360f)
        {
            Log("CONFIG_INVALID: coordinates or yaw.");
            throw new InvalidDataException(
                "Проверьте Assets/Zones/" + session.ZoneConfigFile);
        }

        position = new Vector3(spawn.X, spawn.Y, spawn.Z);
        rotation = Quaternion.Euler(0f, spawn.Yaw, 0f);
    }

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private static string Format(Vector3 v) => string.Format(CultureInfo.InvariantCulture,
        "({0:F3}, {1:F3}, {2:F3})", v.x, v.y, v.z);

    private static void Log(string message) => TowerDefencePlugin.LogInfoStatic("[TD Spawn] " + message);

    private sealed class ZoneConfig
    {
        [JsonProperty("schemaVersion", Required = Required.Always)] public int SchemaVersion { get; set; }
        [JsonProperty("mapId", Required = Required.Always)] public string MapId { get; set; } = "";
        [JsonProperty("zoneId", Required = Required.Always)] public string ZoneId { get; set; } = "";
        [JsonProperty("playerSpawn", Required = Required.Always)] public SpawnConfig? PlayerSpawn { get; set; }
    }

    private sealed class SpawnConfig
    {
        [JsonProperty("id", Required = Required.Always)] public string Id { get; set; } = "";
        [JsonProperty("x", Required = Required.Always)] public float X { get; set; }
        [JsonProperty("y", Required = Required.Always)] public float Y { get; set; }
        [JsonProperty("z", Required = Required.Always)] public float Z { get; set; }
        [JsonProperty("yaw", Required = Required.Always)] public float Yaw { get; set; }
    }
}