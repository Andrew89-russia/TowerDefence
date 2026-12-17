using System;
using System.Runtime.CompilerServices;
using EFT;

[assembly: InternalsVisibleTo("TowerDefence.Fika")]

namespace TowerDefence;

// The core has no assembly reference to Fika. A cooperative game must be explicitly bound.
internal static class CoopLink
{
    internal static bool CoreReady;
    internal static bool FikaInstalled => BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("com.fika.core");
    internal static Action<GameSessionSettings, DifficultyManager.Difficulty>? Open;
    internal static Action? ReturnedToMenu;
    internal static AbstractGame? Game { get; private set; }
    internal static IBotGame? Host { get; private set; }
    internal static GameSessionSettings? Session { get; private set; }
    private static GameWorld? world;
    private static Func<bool>? waiting;
    private static Action<string, string>? leave;

    internal static void Bind(AbstractGame game, GameWorld source, GameSessionSettings session,
        IBotGame? host, Func<bool> waitForClients, Action<string, string> exit)
    {
        if (Game != null || game == null || source == null || game is LocalGame)
            throw new InvalidOperationException("Unexpected TD game binding");
        Game = game;
        world = source;
        Host = host;
        Session = session;
        waiting = waitForClients;
        leave = exit;
        GameSession.Confirm(session);
    }

    internal static bool InWorld(GameWorld source) =>
        Game != null && source != null && ReferenceEquals(source, world);

    internal static bool Matches(AbstractGame game, GameWorld source, GameSessionSettings s, bool requireHost)
    {
        if (game == null || source == null || !ReferenceEquals(GameSession.Current, s)) return false;
        if (game is LocalGame local)
            return source is ClientGameWorld && ReferenceEquals(local.GameWorld, source) &&
                   local.Location != null && local.Location.Id == "bigmap";
        return ReferenceEquals(Game, game) && ReferenceEquals(Session, s) &&
               InWorld(source) && (!requireHost || Host != null);
    }

    internal static IBotGame? Bots(AbstractGame game) => game is LocalGame
        ? (global::Comfort.Common.Singleton<IBotGame>.Instantiated ? global::Comfort.Common.Singleton<IBotGame>.Instance : null)
        : ReferenceEquals(game, Game) ? Host : null;

    internal static bool MustWait(AbstractGame game) =>
        ReferenceEquals(game, Game) && Host != null && (waiting == null || waiting());

    internal static void Leave(AbstractGame game, string id, string name)
    {
        if (!ReferenceEquals(game, Game) || Host == null || MustWait(game) || leave == null)
            throw new InvalidOperationException("TD host exit unavailable");
        leave(id, name);
    }

    internal static void Release(AbstractGame source)
    {
        if (!ReferenceEquals(Game, source)) return;
        WaveManager.EndCoop(source);
        ZoneBoundaryManager.EndCoop(source);
        EnemyBehaviourManager.Reset();
        if (ReferenceEquals(Session, GameSession.Current)) GameSession.Clear();
        Game = null;
        Session = null;
        Host = null;
        world = null;
        waiting = null;
        leave = null;
    }
}
