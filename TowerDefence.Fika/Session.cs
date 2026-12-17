using System;
using System.Collections.Concurrent;
using System.Linq;
using EFT;
using Fika.Core.Main.GameMode;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Modding.Events;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using UnityEngine;

namespace TowerDefence.Coop;

public sealed partial class FikaPluginTD
{
    private static readonly ConcurrentQueue<(IFikaNetworkManager net, TDViewRequest query, NetPeer peer)> requests = new();
    private static readonly ConcurrentQueue<(IFikaNetworkManager net, TDView reply)> replies = new();

    private static void Connected(FikaNetworkManagerCreatedEvent e)
    {
        if (pending == null && active == null) return;
        try { Attach(e.Manager); }
        catch (Exception ex) { Log("NETWORK_ERROR: " + ex); }
    }

    private static void Attach(IFikaNetworkManager net)
    {
        if (ReferenceEquals(manager, net)) return;
        if (net is FikaServer)
            net.RegisterPacket<TDViewRequest, NetPeer>((query, peer) =>
            {
                if (active != null && requests.Count < 128) requests.Enqueue((net, query, peer));
            });
        else if (net is FikaClient)
            net.RegisterPacket<TDView>(reply =>
            {
                if (active != null && replies.Count < 32) replies.Enqueue((net, reply));
            });
        else return;
        manager = net;
        if (pending != null) Log("NETWORK_READY: " + net.GetType().Name);
    }

    private static void Disconnected(FikaNetworkManagerDestroyedEvent e)
    {
        if (!ReferenceEquals(manager, e.Manager)) return;
        manager = null;
        pending = null;
        Reset("network destroyed");
        while (requests.TryDequeue(out _)) { }
        while (replies.TryDequeue(out _)) { }
    }

    private static void NetworkTick(Run r, float now)
    {
        // Net callbacks never touch Unity objects. Reply on the game thread using Fika's writer.
        if (r.Host)
        {
            for (int i = 0; i < 32 && requests.TryDequeue(out var q); i++)
            {
                if (!ReferenceEquals(q.net, r.Network) || q.query.Key != r.Key || q.query.Token == 0 ||
                    q.peer == null || q.peer.ConnectionState != ConnectionState.Connected) continue;
                if (!r.Seats.TryGetValue(q.peer, out int seat))
                {
                    if (r.Seats.Count >= 32) continue;
                    seat = r.Seats.Count + 1;
                    r.Seats.Add(q.peer, seat);
                    Log("GUEST_BOUND: seat=" + seat);
                }
                var m = WaveManager.HostWaves;
                var state = new TDView { Key = r.Key, Token = q.query.Token, Seq = ++r.Sequence,
                    Seat = seat, Difficulty = r.PlanId, Phase = Wire.Waiting, Seconds = -1 };
                if (r.Failed)
                {
                    state.Phase = (int)WaveManager.Phase.Error;
                    state.Seconds = -1;
                }
                else if (m != null)
                {
                    state.Phase = (int)m.State;
                    if (!m.IsSecretDifficulty)
                    {
                        state.Wave = m.WaveNumber;
                        state.Waves = m.WaveTotal;
                        state.Count = m.EnemyCount;
                        state.Left = m.State == WaveManager.Phase.Fighting ? m.Remaining :
                            m.State == WaveManager.Phase.Victory ? 0 : m.EnemyCount;
                        state.Seconds = m.SecondsLeft ?? -1;
                    }
                }
                r.Network.SendDataToPeer(ref state, DeliveryMethod.ReliableOrdered, q.peer);
            }
            return;
        }
        if (now >= r.NextPoll)
        {
            r.NextPoll = now + (r.Accepted ? .75f : .45f);
            var request = new TDViewRequest { Key = r.Key, Token = r.Token };
            r.Network.SendData(ref request, DeliveryMethod.ReliableOrdered, false);
        }
        while (replies.TryDequeue(out var p))
        {
            var v = p.reply;
            if (!ReferenceEquals(p.net, r.Network) || !Wire.Accept(v, r.Key, r.Token, r.View.Seq) ||
                (r.Accepted && (r.Seat != v.Seat || r.PlanId != v.Difficulty))) continue;
            if (!r.Accepted)
            {
                r.Seat = v.Seat;
                r.PlanId = v.Difficulty;
                r.Accepted = true;
                Log("CLIENT_ACCEPTED: " + Wire.Ids[r.PlanId] + " seat=" + r.Seat);
            }
            r.View = v;
            r.LastReply = now;
        }
    }

    private static bool WaitForPeers(Run r) =>
        r.Host && (r.Network is not FikaServer server || server.NetServer == null ||
                   server.NetServer.ConnectedPeersCount > 0);

    private static void Problem(Run r, string text)
    {
        r.Problem = text;
        r.Failed = true;
        CoopLink.Release(r.Game);
        Log("SESSION_ERROR: " + text);
    }

    private static void Activate(Run r)
    {
        var player = r.World.MainPlayer;
        if (player == null || player.ProfileId != r.Ticket.Profile || player.MovementContext == null ||
            player.HealthController == null || !player.HealthController.IsAlive) return;
        var controller = r.Game.GameController as HostGameController;
        if (r.Host && (!r.Suppressed || controller?.BotsController?.BotSpawner == null ||
                       controller.BotsController.BotSpawner._botCreator == null)) return;
        if (Vector3.Distance(player.Position, r.Point) > 4f || !r.Moved)
        {
            // A client can receive its seat after Fika has already constructed the local player.
            if (r.Moved) { Problem(r, L("fika.error.spawn")); return; }
            r.Moved = true;
            ((FikaPlayer)player).Teleport(r.Point, false);
            Log("LATE_SPAWN: " + r.Point.ToString("F2"));
            return;
        }
        var s = r.Ticket.Settings;
        if (!r.Host)
            s = new GameSessionSettings(s.LocationId, s.LocationName, s.ZoneId, s.ZoneName,
                s.ZoneX, s.ZoneY, s.ZoneWidth, s.ZoneHeight, Wire.Ids[r.PlanId]);
        CoopLink.Bind(r.Game, r.World, s, controller, () => WaitForPeers(r), (id, name) => Exit(r, id, name));
        r.Attached = true;
        ZoneBoundaryManager.TryActivate(s);
        if (!ZoneBoundaryManager.IsBound(r.Game))
        {
            Problem(r, L("fika.error.boundary"));
            return;
        }
        if (r.Host)
        {
            WaveManager.Begin(s, r.Ticket.Plan);
            if (WaveManager.HostWaves == null) { Problem(r, L("fika.error.waves")); return; }
        }
        r.Ready = true;
        Log((r.Host ? "HOST_READY" : "CLIENT_READY") + ": pos=" + player.Position.ToString("F2") +
            " difficulty=" + Wire.Ids[r.PlanId]);
    }

    private void Update()
    {
        float now = Time.realtimeSinceStartup;
        if (pending != null && now > pending.Expires) { pending = null; Log("DISARMED: lobby timeout"); }
        var r = active;
        if (r == null || r.Leaving) return;
        try
        {
            if (r.Game == null || r.Game.Status == GameStatus.Stopped || r.Game.Status == GameStatus.Stopping ||
                !ReferenceEquals(manager, r.Network)) { Reset("game ended"); return; }
            if (!r.Ready && !r.Failed && now >= r.NextDiagnostic)
            {
                r.NextDiagnostic = now + 30f;
                Log("WAIT: status=" + r.Game.Status + " world=" + r.Current +
                    " accepted=" + r.Accepted + " moved=" + r.Moved +
                    " suppressed=" + r.Suppressed + " player=" + (r.World != null && r.World.MainPlayer != null) +
                    " spawner=" + ((r.Game.GameController as HostGameController)?.BotsController?.BotSpawner != null));
            }
            if (!r.Current)
            {
                if (r.Attached) Reset("world changed");
                return;
            }
            if (r.Failed && !r.Host) return;
            NetworkTick(r, now);
            if (r.Failed || r.Game.Status != GameStatus.Started) return;
            if (!r.Ready)
            {
                if (r.WaitStart == 0f) r.WaitStart = now;
                if (now - r.WaitStart > 20f)
                {
                    if (!r.Host && !r.Accepted) { Reset("no TD host, ordinary client"); return; }
                    Problem(r, L("fika.error.not_ready"));
                    return;
                }
                if (r.Accepted) Activate(r);
                return;
            }
            if (r.Host)
            {
                if (WaveManager.HostWaves?.State == WaveManager.Phase.Error)
                    Problem(r, L("fika.error.wave"));
                return;
            }
            if (r.View.Phase == (int)WaveManager.Phase.Error || r.View.Phase == (int)WaveManager.Phase.Defeat)
            {
                Problem(r, L("fika.error.finished"));
                return;
            }
            if (now - r.LastReply > 20f)
            {
                Problem(r, L("fika.error.connection"));
                return;
            }
            if (GuestCanExit(r) && Input.GetKeyDown(KeyCode.F11)) GuestExit(r);
        }
        catch (Exception ex)
        {
            if (r.Failed) { Reset("lost network"); return; }
            Log("UPDATE_EXCEPTION: " + ex);
            Problem(r, L("fika.error.general"));
        }
    }

    private void LateUpdate()
    {
        var r = active;
        if (r != null && r.Ready && !r.Leaving && !r.Failed && r.Current)
            ZoneBoundaryManager.CoopFrame(r.Game);
    }

    private static bool GuestCanExit(Run r) => !r.Host && r.Ready && !r.Leaving && !r.Failed && r.Current &&
        r.Game.Status == GameStatus.Started && r.View.Phase == (int)WaveManager.Phase.Victory &&
        Time.realtimeSinceStartup - r.LastReply < 5f && r.World.MainPlayer?.HealthController?.IsAlive == true;

    private static void GuestExit(Run r)
    {
        if (!GuestCanExit(r)) return;
        try { Exit(r, r.Ticket.Profile, "TD_Hangar_Victory"); }
        catch (Exception ex) { Log("CLIENT_EXIT_ERROR: " + ex); Problem(r, L("fika.error.exit")); }
    }

    private static void Exit(Run r, string id, string name)
    {
        if (r.Leaving || !r.Current || !r.Ready || r.Failed || id != r.Ticket.Profile || WaitForPeers(r) ||
            r.Game.Status != GameStatus.Started || r.World.MainPlayer is not FikaPlayer p ||
            p.ProfileId != id || p.HealthController?.IsAlive != true ||
            (r.Host ? WaveManager.HostWaves?.State != WaveManager.Phase.Exiting : !GuestCanExit(r)))
            throw new InvalidOperationException("Stale TD exit request");
        r.Leaving = true;
        ZoneBoundaryManager.EndCoop(r.Game);
        Log("EXIT_REQUEST: " + (r.Host ? "host" : "guest"));
        r.Game.ExitStatus = ExitStatus.Survived;
        r.Game.ExitLocation = name;
        // Native extraction sends ClientExtractPacket and captures trigger zones.
        // On clients AutoExtract can invoke Stop synchronously.
        r.Game.Extract(p, null!, null!);
        if (r.Game.Status == GameStatus.Started && r.Game.ExtractedPlayers.Contains(p.NetId) &&
            (r.Game.ExitStatus == ExitStatus.Survived || r.Game.ExitStatus == ExitStatus.Runner) &&
            p.HealthController?.IsAlive == true)
            r.Game.Stop(id, ExitStatus.Survived, name, 0f);
        if (r.Game.Status == GameStatus.Started)
            throw new InvalidOperationException("Native extraction did not stop the raid");
    }

    private static void BeforeStop(CoopGame __instance, string __0, ref ExitStatus __1, string __2)
    {
        var r = active;
        if (r == null || !r.Leaving || !ReferenceEquals(r.Game, __instance) || r.Ticket.Profile != __0 ||
            __2 != "TD_Hangar_Victory" || r.World.MainPlayer?.HealthController?.IsAlive != true) return;
        // A short, manually finished TD victory can fall below the normal raid XP threshold.
        if (__1 == ExitStatus.Runner) __1 = ExitStatus.Survived;
        if (__1 == ExitStatus.Survived) __instance.ExitStatus = ExitStatus.Survived;
        Log("NATIVE_STOP: " + __1);
    }

    private void OnGUI()
    {
        var r = active;

        if (r == null ||
            !r.Current ||
            r.Game.Status != GameStatus.Started ||
            r.Leaving ||
            (!r.Failed && r.Host) ||
            (!r.Host && !r.Accepted))
            return;

        float x = (Screen.width - 440f) / 2f;

        if (r.Failed)
        {
            GUI.Box(
                new Rect(x, 20, 440, 62),
                r.Problem
            );

            return;
        }

        var s = r.View;

        bool secret = s.Difficulty == Wire.Secret;

        // Получаем перевод по неизменяемому ID сложности.
        string difficultyName =
            L("difficulty." + Wire.Ids[s.Difficulty]);

        string waveTitle = secret || s.Phase < 0
            ? F("hud.wave", "?", "?")
            : F("hud.wave", s.Wave, s.Waves);

        string title =
            "TD  •  " +
            difficultyName +
            "  •  " +
            waveTitle;

        string message = (WaveManager.Phase)s.Phase switch
        {
            WaveManager.Phase.Preparing =>
                L("fika.host_starts") +
                (s.Seconds < 0
                    ? ""
                    : "  •  " +
                      F("fika.seconds", s.Seconds)),

            WaveManager.Phase.Spawning =>
                L("hud.spawning"),

            WaveManager.Phase.Fighting =>
                F(
                    "hud.remaining",
                    secret
                        ? "? / ?"
                        : s.Left + " / " + s.Count
                ),

            WaveManager.Phase.Victory =>
                L("fika.guest_victory"),

            WaveManager.Phase.Defeat =>
                L("hud.defeat"),

            WaveManager.Phase.Error =>
                L("fika.host_error"),

            _ => L("fika.waiting")
        };

        if (Time.realtimeSinceStartup - r.LastReply > 5f)
            message = L("fika.no_reply");

        GUI.Box(
            new Rect(x, 20, 440, 65),
            title + "\n" + message
        );

        if (GuestCanExit(r) &&
            GUI.Button(
                new Rect(x + 65, 87, 310, 32),
                L("hud.extract")
            ))
        {
            GuestExit(r);
        }
    }
}
