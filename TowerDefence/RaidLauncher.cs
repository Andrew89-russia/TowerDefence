using EFT;
using JsonType;
using System;
using System.Threading.Tasks;

namespace TowerDefence;

public static class RaidLauncher
{
    public static bool IsLaunching { get; private set; }

    // Общая проверка: запрещаем меню и запуск во время любого рейда.
    public static bool IsRaidActive =>
        global::Comfort.Common.Singleton<GameWorld>.Instantiated &&
        (global::Comfort.Common.Singleton<GameWorld>.Instance is ClientGameWorld ||
         CoopLink.InWorld(global::Comfort.Common.Singleton<GameWorld>.Instance));

    public static bool CanOpenMenu => !IsLaunching && !IsRaidActive;

    public static async Task LaunchAsync()
    {
        if (!CanOpenMenu)
        {
            TowerDefencePlugin.LogInfoStatic(
                "[TowerDefence] Запуск запрещён: рейд уже активен или загружается!");
            return;
        }

        var session = GameSession.Current;
        if (session == null || session.LocationId != "customs")
        {
            TowerDefencePlugin.LogInfoStatic(
                "[TowerDefence] Нет подходящей игровой сессии!");
            return;
        }

        // Fika intercepts InternalStartGame. Never start it without a real lobby.
        if (CoopLink.FikaInstalled)
        {
            try
            {
                if (CoopLink.Open == null)
                    throw new InvalidOperationException("Не загружен TowerDefence.Fika.dll.");
                CoopLink.Open(session, DifficultyManager.Load(session.DifficultyId));
            }
            catch (Exception ex)
            {
                TowerDefencePlugin.LogInfoStatic("[TD Fika] LOBBY_ERROR: " + ex);
                DifficultySelectMenu.Message(ex.Message);
                GameSession.Clear();
            }
            return;
        }

        IsLaunching = true;
        try
        {
            if (!TarkovApplication.Exist(out var application))
            {
                TowerDefencePlugin.LogInfoStatic(
                    "[TowerDefence] TarkovApplication не найден!");
                return;
            }

            const string mapId = "bigmap";
            if (!application.TryGetLocationById(mapId, out _))
            {
                TowerDefencePlugin.LogInfoStatic(
                    "[TowerDefence] Локация не найдена: " + mapId);
                return;
            }

            // Проверяем JSON до запуска рейда, чтобы не остаться без волн.
            var difficulty = DifficultyManager.Load(session.DifficultyId);
            TowerDefencePlugin.LogInfoStatic("[TD Difficulty] LOADED: " + difficulty.Id);

            // Закрываем панели до появления штатного экрана загрузки.
            // Hide сбрасывает GameSession, поэтому сохраняем выбор повторно.
            LocationSelectMenu.Hide();
            TowerDefenceMenu.Hide();
            GameSession.Confirm(session);

            // Для первого теста запрашиваем локальный тренировочный рейд.
            application.CurrentRaidSettings.IsPveOffline = false;

            TowerDefencePlugin.LogInfoStatic(
                "[TowerDefence] Запуск локального рейда: " + mapId
                + "; стандартные боты: " + session.EnableDefaultBots);

            // Меняем часы только для этого запуска, не трогаем глобальный конфиг SPT.
            var originalClock = application._localGameDateTime;
            var settings = application.CurrentRaidSettings;
            var originalTimeVariant = settings.SelectedDateTime;

            try
            {
                string date = string.Empty;
                string time = difficulty.Id == SecretDifficultyProgress.Id ? "02:00:00" : "12:00:00";
                float timeFactor = 1f;

                string requestedTime = time;
                application._localGameDateTime = GameDateTime.Create(
                    DateTime.UtcNow, ref date, ref time, ref timeFactor, true);

                if (application._localGameDateTime == null)
                    throw new InvalidOperationException("Не удалось создать игровые часы.");

                // Не используем второй вариант времени (сдвиг на 12 часов).
                settings.SelectedDateTime = EDateTime.CURR;

                TowerDefencePlugin.LogInfoStatic(
                    "[TD Time] TIME_REQUEST: " + requestedTime + "; timeFactor=" + timeFactor);

                await application.InternalStartGame(
                    mapId, true, session.EnableDefaultBots);
            }
            finally
            {
                // LocalGame получает отдельный экземпляр часов при создании.
                // Возвращаем старые настройки приложения даже при ошибке.
                application._localGameDateTime = originalClock;
                settings.SelectedDateTime = originalTimeVariant;
                TowerDefencePlugin.LogInfoStatic("[TD Time] CLOCK_RESTORED");
            }

            // EFT может обработать ошибку внутри InternalStartGame.
            // Возврат из метода сам по себе не подтверждает вход в рейд.
            TowerDefencePlugin.LogInfoStatic(
                "[TowerDefence] InternalStartGame завершил выполнение.");

            // Включаем ограничение передвижения только для текущего рейда TD.
            ZoneBoundaryManager.TryActivate(session);

            // Волны управляются отдельным объектом текущего рейда.
            WaveManager.Begin(session, difficulty);
        }
        catch (Exception ex)
        {
            GameSession.Clear();
            TowerDefencePlugin.LogInfoStatic(
                "[TowerDefence] Ошибка запуска рейда: " + ex);
        }
        finally
        {
            IsLaunching = false;
        }
    }
}
