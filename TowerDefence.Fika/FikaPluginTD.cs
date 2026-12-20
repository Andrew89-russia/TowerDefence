using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BepInEx;
using EFT;
using EFT.Bots;
using Fika.Core.Main.GameMode;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Modding;
using Fika.Core.Modding.Events;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using HarmonyLib;
using JsonType;
using UnityEngine;

namespace TowerDefence.Coop;

[BepInPlugin("andrew.towerdefence.fika", "023037-TowerDefenceFika", "1.2.0")]
[BepInDependency("andrew.towerdefence", "1.2.0")]
[BepInDependency("com.fika.core", "2.4.6")]
public sealed partial class FikaPluginTD : BaseUnityPlugin
{
    private sealed class Ticket
    {
        internal GameSessionSettings Settings = null!;
        internal DifficultyManager.Difficulty Plan = null!;
        internal string Profile = "";
        internal Vector3 Point;
        internal Quaternion Rotation;
        internal float Expires;
    }

    private sealed class Run
    {
        internal Ticket Ticket = null!;
        internal CoopGame Game = null!;
        internal GameWorld World = null!;
        internal IFikaNetworkManager Network = null!;
        internal int Key, Token, Sequence, Seat;
        internal bool Host, Suppressed, Moved, Ready, Leaving, Failed, Accepted, Attached;
        internal float NextPoll, LastReply, WaitStart, NextDiagnostic;
        internal TDView View;
        internal readonly Dictionary<NetPeer, int> Seats = new();
        internal int PlanId;
        internal string Problem = "";
        internal Vector3 Point => Ticket.Point + Offset(Seat);
        internal bool Current => ReferenceEquals(active, this) && ReferenceEquals(manager, Network) &&
            Game != null && World != null && global::Comfort.Common.Singleton<AbstractGame>.Instantiated &&
            ReferenceEquals(global::Comfort.Common.Singleton<AbstractGame>.Instance, Game) && global::Comfort.Common.Singleton<GameWorld>.Instantiated &&
            ReferenceEquals(global::Comfort.Common.Singleton<GameWorld>.Instance, World) && Game.GameController.Location?.Id == "bigmap";
    }

    private static Ticket? pending;
    private static Run? active;
    private static IFikaNetworkManager? manager;
    private static bool installed;
    private static void Log(string text) => TowerDefencePlugin.LogInfoStatic("[TD Fika] " + text);
    private static string L(string key)
    {
        return LocalizationManager.Get(key);
    }

    private static string F(string key, params object[] args)
    {
        return LocalizationManager.Format(key, args);
    }

    private void Awake()
    {
        try
        {
            if (!CoopLink.CoreReady) throw new InvalidOperationException("TD core not ready");
            var version = typeof(CoopGame).Assembly.GetName().Version;
            if (version == null || version.Major != 2 || version.Minor != 4 || version.Build != 6)
                throw new NotSupportedException("Expected Fika.Core 2.4.6, detected " + version);

            // Validate every method before applying any hook. An inactive adapter is inert.
            var create = Exact(typeof(CoopGame), "Create", 19, typeof(CoopGame),
                (1, typeof(Profile)), (2, typeof(GameWorld)), (3, typeof(GameDateTime)),
                (6, typeof(LocationSettings.Location)), (7, typeof(TimeAndWeatherSettings)),
                (9, typeof(EDateTime)), (17, typeof(LocalRaidSettings)));
            var player = Exact(typeof(CoopGame), "vmethod_3", 18, typeof(Task<LocalPlayer>),
                (0, typeof(GameWorld)), (2, typeof(Vector3)), (3, typeof(Quaternion)),
                (7, typeof(Profile)), (8, typeof(bool)));
            var defaults = Exact(typeof(HostGameController), "StartBotsSystem", 1,
                typeof(Task), (0, typeof(LocationSettings.Location)));
            var factory = Exact(typeof(HostGameController), "CreateBot", 3, typeof(Task<LocalPlayer>),
                (0, typeof(GameWorld)), (1, typeof(Profile)), (2, typeof(Vector3)));
            var cleanup = Exact(typeof(CoopGame), "CleanUp", 0, typeof(void));
            var stop = Exact(typeof(CoopGame), "Stop", 4, typeof(void),
                (0, typeof(string)), (1, typeof(ExitStatus)), (2, typeof(string)), (3, typeof(float)));

            var harmony = new Harmony("andrew.towerdefence.fika");
            HarmonyMethod Hook(string name) => new HarmonyMethod(AccessTools.Method(typeof(FikaPluginTD), name));
            harmony.Patch(create, prefix: Hook(nameof(BeforeCreate)), postfix: Hook(nameof(AfterCreate)));
            harmony.Patch(player, prefix: Hook(nameof(BeforePlayer)));
            harmony.Patch(defaults, prefix: Hook(nameof(BeforeDefaults)));
            harmony.Patch(factory, prefix: Hook(nameof(BeforeBot)), postfix: Hook(nameof(AfterBot)));
            harmony.Patch(cleanup, prefix: Hook(nameof(Cleanup)));
            harmony.Patch(stop, prefix: Hook(nameof(BeforeStop)));
            FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerCreatedEvent>(Connected);
            FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerDestroyedEvent>(Disconnected);
            CoopLink.Open = Open;
            CoopLink.ReturnedToMenu = Returned;
            installed = true;
            Log("BRIDGE_READY: Fika=" + version + " / host + guest / protocol 1");
        }
        catch (Exception ex) { Logger.LogError("[TD Fika] BRIDGE_DISABLED: " + ex); }
    }

    private static MethodInfo Exact(Type type, string name, int count, Type result, params (int index, Type type)[] args)
    {
        var methods = type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
                BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Where(m => m.Name == name && m.ReturnType == result && m.GetParameters().Length == count &&
                args.All(a => m.GetParameters()[a.index].ParameterType == a.type)).ToArray();
        if (methods.Length != 1) throw new MissingMethodException(type.FullName, name);
        return methods[0];
    }

    private static void Open(GameSessionSettings session, DifficultyManager.Difficulty plan)
    {
        if (!installed || active != null || !RaidLauncher.CanOpenMenu ||
            !session.IsSupportedZone ||
            plan.Id != session.DifficultyId || Array.IndexOf(Wire.Ids, plan.Id) < 0 ||
            !TarkovApplication.Exist(out var app) || string.IsNullOrWhiteSpace(app.Session?.Profile?.Id))
            throw new InvalidOperationException(L("fika.error.open"));
        if (global::Fika.Core.FikaPlugin.Instance.Settings.NoAI.Value)
            throw new InvalidOperationException(L("fika.error.no_ai"));
        PlayerSpawnPatch.ReadSpawn(session, out var point, out var rotation);
        pending = new Ticket { Settings = session, Plan = plan, Profile = app.Session.Profile.Id,
            Point = point, Rotation = rotation, Expires = Time.realtimeSinceStartup + 1200f };
        try
        {
            Log("ARMED: " + plan.Id + " / choose PMC, Customs, Fika host or join");
            if (!MenuScreenPatch.OpenFikaLobby()) throw new InvalidOperationException(L("fika.error.menu"));
        }
        catch { pending = null; throw; }
    }

    private static void Returned()
    {
        if (pending != null) { pending = null; Log("DISARMED: main menu"); }
        if (active != null && (!active.Current || active.Game.Status == GameStatus.Stopped))
            Reset("menu");
    }

    private static T Copy<T>(T value) where T : class =>
        (T)typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(value, null)!;

    // Only the next real Fika game can consume this selection. Never change cached EFT location data.
    private static void BeforeCreate(Profile __1, GameWorld __2, ref GameDateTime __3,
        ref LocationSettings.Location __6, ref TimeAndWeatherSettings __7, ref EDateTime __9,
        ref LocalRaidSettings __17, out Run? __state)
    {
        __state = null;
        var ticket = pending;
        pending = null;
        if (!installed || ticket == null) return;
        try
        {
            if (global::Comfort.Common.Singleton<IFikaNetworkManager>.Instantiated)
                Attach(global::Comfort.Common.Singleton<IFikaNetworkManager>.Instance);
            var net = manager;
            bool host = FikaBackendUtils.IsServer;
            int key = Wire.LobbyKey(
                FikaBackendUtils.GroupId,
                FikaBackendUtils.RaidCode,
                ticket.Settings.ZoneId
            );
            Log("LOBBY_ZONE: " +
                ticket.Settings.ZoneId +
                "; host=" + host);
            string? mismatch =
                active != null ? "previous session" :
                net == null ? "no network manager" :
                key == 0 ? "no GroupId or RaidCode" :
                Time.realtimeSinceStartup > ticket.Expires ? "lobby timeout" :
                __1 == null || __1.Id != ticket.Profile || FikaBackendUtils.IsScav ? "expected selected PMC" :
                __2 == null ? "no GameWorld" :
                __6?.Id != "bigmap" || __17 == null || __17.location != "bigmap" ? "expected Customs" :
                FikaBackendUtils.IsTransit || FikaBackendUtils.IsSpectator || FikaBackendUtils.IsReconnect ?
                    "transit, spectator or reconnect" :
                FikaBackendUtils.IsHeadless || FikaBackendUtils.IsHeadlessGame || FikaBackendUtils.IsHeadlessRequester ?
                    "headless session" :
                host && (net is not FikaServer || FikaBackendUtils.GroupId != ticket.Profile) ? "host mismatch" :
                !host && (net is not FikaClient || !FikaBackendUtils.IsClient) ? "client mismatch" : null;
            if (mismatch != null || net == null || __2 == null || __6 == null || __17 == null)
            {
                Log("SKIP: " + mismatch + ". Native raid left unchanged.");
                return;
            }
            var run = new Run { Ticket = ticket, World = __2, Network = net, Key = key,
                Token = Guid.NewGuid().GetHashCode() | 1, Host = host, Accepted = host,
                NextDiagnostic = Time.realtimeSinceStartup + 20f,
                PlanId = Array.IndexOf(Wire.Ids, ticket.Plan.Id), View = new TDView { Phase = Wire.Waiting } };
            if (host)
            {
                if (global::Fika.Core.FikaPlugin.Instance.Settings.NoAI.Value)
                {
                    Log("SKIP: No AI was enabled in lobby");
                    return;
                }
                var location = Copy(__6);
                location.Loot = new LootData();
                var settings = Copy(__17);
                // EFT stores the server-generated payload separately from RaidSettings.SelectedLocation.
                var payload = __17.selectedLocation;
                if (payload?.Id != "bigmap") throw new InvalidOperationException("Missing Customs host payload");
                settings.selectedLocation = Copy(payload);
                settings.selectedLocation.Loot = new LootData();
                string day = "", time = ticket.Plan.Id == SecretDifficultyProgress.Id ? "02:00:00" : "12:00:00";
                float factor = 1f;
                var clock = GameDateTime.Create(DateTime.UtcNow, ref day, ref time, ref factor, true);
                if (clock == null) throw new InvalidOperationException("No clock");
                // TimeAndWeatherSettings is a value type in EFT 40743.
                __7.HourOfDay = -1;
                __9 = EDateTime.CURR;
                __3 = clock;
                __6 = location;
                __17 = settings;
            }
            __state = run;
        }
        catch (Exception ex) { Log("PREPARE_ERROR: " + ex); }
    }

    private static void AfterCreate(CoopGame __result, Run? __state)
    {
        if (__state == null || __result == null) return;
        try
        {
            if (__result.GameController.IsServer != __state.Host ||
                (__state.Host && __result.GameController is not HostGameController))
                throw new InvalidOperationException("Unexpected controller");
            __state.Game = __result;
            active = __state;
            Log(__state.Host ? "HOST_BOUND: bigmap, private empty loot" : "CLIENT_WAITING: bigmap");
        }
        catch (Exception ex) { Log("BIND_ERROR: " + ex); }
    }

    private static Vector3 Offset(int seat)
    {
        if (seat == 0) return Vector3.zero;
        int n = seat - 1;
        float angle = (n % 8) * (Mathf.PI / 4f);
        return new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (1.45f + 1.35f * (n / 8));
    }

    private static void BeforePlayer(CoopGame __instance, GameWorld __0, ref Vector3 __2,
        ref Quaternion __3, Profile __7, bool __8)
    {
        var r = active;
        if (r == null || !r.Accepted || r.Moved || __8 || __7 == null ||
            !ReferenceEquals(__instance, r.Game) || !ReferenceEquals(__0, r.World) ||
            __7.Id != r.Ticket.Profile) return;
        __2 = r.Point;
        __3 = r.Ticket.Rotation;
        r.Moved = true;
        Log("PLAYER_SPAWN_OVERRIDE: " + __2.ToString("F2") + " seat=" + r.Seat);
    }

    // Leave InitializeBotsSystem and the countdown running. Only skip native waves and boss schedules.
    private static bool BeforeDefaults(HostGameController __instance, LocationSettings.Location __0, ref Task __result)
    {
        var r = active;
        if (r == null || !r.Host || __0?.Id != "bigmap" || !ReferenceEquals(r.Game.GameController, __instance))
            return true;
        r.Suppressed = true;
        __result = Task.CompletedTask;
        Log("DEFAULT_SPAWNS_OFF: native bot factory retained");
        return false;
    }

    private static void BeforeBot(HostGameController __instance, GameWorld __0, Profile __1,
        ref Vector3 __2, out object? __state)
    {
        __state = null;
        var r = active;
        if (r == null || !r.Host || !r.Ready || !ReferenceEquals(r.Game.GameController, __instance)) return;
        __state = EnemySpawnManager.RedirectHost(__instance, __0 == null ? r.World : __0, __1, ref __2);
    }

    private static void AfterBot(Task<LocalPlayer> __result, object? __state)
    {
        if (__state != null) EnemySpawnManager.ObserveHost(__result, __state);
    }

    private static void Cleanup(CoopGame __instance)
    {
        if (ReferenceEquals(active?.Game, __instance)) Reset("CoopGame.CleanUp");
    }

    private static void Reset(string reason)
    {
        var r = active;
        active = null;
        if (r != null)
        {
            CoopLink.Release(r.Game);
            Log("RESET: " + reason);
        }
    }

    private void OnDestroy()
    {
        if (!installed) return;
        installed = false;
        CoopLink.Open = null;
        CoopLink.ReturnedToMenu = null;
        pending = null;
        Reset("plugin");
        FikaEventDispatcher.UnsubscribeEvent<FikaNetworkManagerCreatedEvent>(Connected);
        FikaEventDispatcher.UnsubscribeEvent<FikaNetworkManagerDestroyedEvent>(Disconnected);
    }
}
