using EFT;
using System;
using System.Threading.Tasks;

namespace TowerDefence;

public static class RaidLauncher
{
    public static bool IsLaunching { get; internal set; }

    internal static GameSessionSettings? PendingSoloSession
    {
        get;
        private set;
    }

    public static bool IsRaidActive
    {
        get
        {
            if (!global::Comfort.Common.Singleton<GameWorld>.Instantiated)
                return false;

            var world =
                global::Comfort.Common.Singleton<GameWorld>.Instance;

            if (world == null)
                return false;

            // Сохраняем защиту кооперативного рейда.
            if (CoopLink.InWorld(world))
                return true;

            // Убежище может оставаться загруженным
            // после возвращения в главное меню.
            if (world.GetType().FullName == "HideoutGameWorld")
                return false;

            // Обычный игровой рейд.
            return world is ClientGameWorld;
        }
    }

    public static bool CanOpenMenu =>
        !IsLaunching && !IsRaidActive;

    internal static void ClearPendingSolo()
    {
        if (PendingSoloSession == null)
            return;

        PendingSoloSession = null;

        TowerDefencePlugin.LogInfoStatic(
            "[TD Preparation] PENDING_CLEARED");
    }

    internal static GameSessionSettings? TakePendingSolo()
    {
        var session = PendingSoloSession;
        PendingSoloSession = null;
        return session;
    }

    public static Task LaunchAsync()
    {
        if (!CanOpenMenu)
            return Task.CompletedTask;

        var session = GameSession.Current;

        if (session == null || session.LocationId != "customs")
        {
            TowerDefencePlugin.LogInfoStatic(
                "[TowerDefence] Нет подходящей игровой сессии!");

            return Task.CompletedTask;
        }

        // Существующий запуск через Fika.
        if (CoopLink.FikaInstalled)
        {
            try
            {
                if (CoopLink.Open == null)
                    throw new InvalidOperationException(
                        "Не загружен TowerDefence.Fika.dll.");

                CoopLink.Open(
                    session,
                    DifficultyManager.Load(session.DifficultyId));
            }
            catch (Exception ex)
            {
                TowerDefencePlugin.LogInfoStatic(
                    "[TD Fika] LOBBY_ERROR: " + ex);

                DifficultySelectMenu.Message(ex.Message);
                GameSession.Clear();
            }

            return Task.CompletedTask;
        }

        // Подготовка одиночного рейда.
        try
        {
            DifficultyManager.Load(session.DifficultyId);

            if (!MenuScreenPatch.OpenInsurance(true))
            {
                throw new InvalidOperationException(
                    "Не удалось открыть меню страхования.");
            }

            // Сохраняем выбор отдельно от GameSession.
            PendingSoloSession = session;

            TowerDefencePlugin.LogInfoStatic(
                "[TD Preparation] SOLO_ARMED: "
                + session.DifficultyId);
        }
        catch (Exception ex)
        {
            ClearPendingSolo();
            GameSession.Clear();

            TowerDefencePlugin.LogInfoStatic(
                "[TD Preparation] SOLO_ERROR: " + ex);
        }

        return Task.CompletedTask;
    }
}