using EFT;
using EFT.Bots;
using HarmonyLib;
using JsonType;
using System;
using System.Threading.Tasks;

namespace TowerDefence;

[HarmonyPatch(
    typeof(TarkovApplication),
    nameof(TarkovApplication.LocalGameMatching))]
internal static class RaidPreparationPatch
{
    private sealed class LaunchState
    {
        public GameSessionSettings Session = null!;

        public DifficultyManager.Difficulty Difficulty = null!;

        public Action Restore = null!;
    }

    [HarmonyPrefix]
    private static void Prefix(
        TarkovApplication __instance,
        ref LaunchState? __state)
    {
        __state = null;

        if (CoopLink.FikaInstalled ||
            RaidLauncher.IsLaunching)
            return;

        var pending = RaidLauncher.PendingSoloSession;

        if (pending == null)
            return;

        var settings = __instance.CurrentRaidSettings;

        if (settings.SelectedLocation == null ||
            settings.SelectedLocation.Id != "bigmap")
        {
            RaidLauncher.ClearPendingSolo();
            return;
        }

        var session = RaidLauncher.TakePendingSolo();

        if (session == null)
            return;

        var originalClock = __instance._localGameDateTime;
        var originalTime = settings.SelectedDateTime;
        var originalBots = settings.BotSettings;
        var originalPve = settings.IsPveOffline;

        Action restore = () =>
        {
            __instance._localGameDateTime = originalClock;
            settings.SelectedDateTime = originalTime;
            settings.BotSettings = originalBots;
            settings.IsPveOffline = originalPve;
        };

        try
        {
            var difficulty =
                DifficultyManager.Load(session.DifficultyId);

            string date = string.Empty;

            string time =
                difficulty.Id == SecretDifficultyProgress.Id
                ? "02:00:00"
                : "12:00:00";

            float timeFactor = 1f;

            __instance._localGameDateTime =
                GameDateTime.Create(
                    DateTime.UtcNow,
                    ref date,
                    ref time,
                    ref timeFactor,
                    true);

            if (__instance._localGameDateTime == null)
            {
                throw new InvalidOperationException(
                    "Не удалось создать игровые часы.");
            }

            settings.SelectedDateTime = EDateTime.CURR;
            settings.IsPveOffline = false;

            settings.BotSettings = new BotControllerSettings(
                false,
                session.EnableDefaultBots
                    ? EBotAmount.AsOnline
                    : EBotAmount.NoBots,
                EBossType.AsOnline,
                null);

            GameSession.Confirm(session);

            RaidLauncher.IsLaunching = true;

            __state = new LaunchState
            {
                Session = session,
                Difficulty = difficulty,
                Restore = restore
            };

            TowerDefencePlugin.LogInfoStatic(
                "[TD Preparation] SOLO_LAUNCH: "
                + session.DifficultyId);

            TowerDefencePlugin.LogInfoStatic(
                "[TD Time] TIME_REQUEST: " + time);
        }
        catch (Exception ex)
        {
            restore();

            RaidLauncher.IsLaunching = false;
            GameSession.Clear();

            TowerDefencePlugin.LogInfoStatic(
                "[TD Preparation] PREPARE_ERROR: " + ex);

            throw;
        }
    }

    [HarmonyPostfix]
    private static void Postfix(
        ref Task __result,
        LaunchState? __state)
    {
        if (__state == null)
            return;

        __result = CompleteAsync(__result, __state);
    }

    private static async Task CompleteAsync(
        Task originalTask,
        LaunchState state)
    {
        try
        {
            // Дожидаемся штатного создания рейда.
            await originalTask;

            if (!RaidLauncher.IsRaidActive)
            {
                throw new InvalidOperationException(
                    "Игровой мир не был создан.");
            }

            ZoneBoundaryManager.TryActivate(state.Session);

            WaveManager.Begin(
                state.Session,
                state.Difficulty);

            TowerDefencePlugin.LogInfoStatic(
                "[TD Preparation] SOLO_READY");
        }
        catch (Exception ex)
        {
            GameSession.Clear();

            TowerDefencePlugin.LogInfoStatic(
                "[TD Preparation] LAUNCH_ERROR: " + ex);

            throw;
        }
        finally
        {
            state.Restore();

            RaidLauncher.IsLaunching = false;

            TowerDefencePlugin.LogInfoStatic(
                "[TD Time] CLOCK_RESTORED");
        }
    }

    [HarmonyFinalizer]
    private static Exception? Finalizer(
        Exception? __exception,
        LaunchState? __state)
    {
        if (__exception != null && __state != null)
        {
            __state.Restore();

            RaidLauncher.IsLaunching = false;
            GameSession.Clear();
        }

        return __exception;
    }
}