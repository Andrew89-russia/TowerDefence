using System;
using System.Collections.Generic;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace TowerDefence;

// State is bound to the exact TD session, world and game instance.
// This must outlive EnemySpawnManager's temporary spawn batch.
public static class EnemyBehaviourManager
{
    private const int LayerId = 71015;
    private const int LayerPriority = 15;
    private static GameSessionSettings? session;
    private static GameWorld? world;
    private static AbstractGame? game;
    private static Vector3 destination;
    private static BotLogicDecision moveDecision;
    private static readonly HashSet<string> profiles = new HashSet<string>(StringComparer.Ordinal);

    internal static void Log(string message) =>
        TowerDefencePlugin.LogInfoStatic("[TD AI] " + message);

    private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

    internal static void Prepare(GameSessionSettings currentSession, GameWorld currentWorld,
        AbstractGame currentGame, Vector3 target)
    {
        Reset();
        if (currentSession.LocationId != "customs" || currentSession.ZoneId != "hangar" ||
            currentSession.EnableDefaultBots || !Finite(target.x) || !Finite(target.y) || !Finite(target.z))
            return;

        // The decompiled EndGoToPoint and BotGoToPointData are confirmed;
        // the enum-to-node mapping was not supplied. Resolve the name safely at runtime.
        if (!Enum.TryParse<BotLogicDecision>("goToPoint", true, out moveDecision) &&
            !Enum.TryParse<BotLogicDecision>("goToSomePoint", true, out moveDecision))
        {
            Log("ACTION_NOT_FOUND: " + string.Join(", ", Enum.GetNames(typeof(BotLogicDecision))));
            return; // Normal spawn and vanilla AI are unaffected.
        }
        if (!Enum.IsDefined(typeof(BotLogicDecision), moveDecision))
        {
            Log("ACTION_NOT_DEFINED");
            return;
        }
        session = currentSession;
        world = currentWorld;
        game = currentGame;
        destination = target;
        Log("READY: priority=" + LayerPriority + "; target=" + target.ToString("F3") +
            "; decision=" + moveDecision);
    }

    internal static bool IsCurrent()
    {
        return session != null && world != null && game != null &&
            ReferenceEquals(GameSession.Current, session) && RaidLauncher.IsRaidActive &&
            global::Comfort.Common.Singleton<GameWorld>.Instantiated &&
            ReferenceEquals(global::Comfort.Common.Singleton<GameWorld>.Instance, world) &&
            global::Comfort.Common.Singleton<AbstractGame>.Instantiated &&
            ReferenceEquals(global::Comfort.Common.Singleton<AbstractGame>.Instance, game) &&
            CoopLink.Matches(game, world, session, true);
    }

    // Called before the original bot factory starts, not after the bot registers.
    internal static void TrackProfile(string profileId)
    {
        if (IsCurrent() && !string.IsNullOrEmpty(profileId) && profiles.Add(profileId))
            TowerDefencePlugin.Trace("[TD AI] PROFILE_TRACKED: " + profileId);
    }

    internal static bool Owns(BotOwner owner)
    {
        return IsCurrent() && owner != null && owner.GetPlayer != null &&
            profiles.Contains(owner.GetPlayer.ProfileId);
    }

    internal static void Reset()
    {
        profiles.Clear();
        session = null;
        world = null;
        game = null;
    }

    // Keep the already tested standard scav constructor hook. The activation hook
    // below also handles strategies selected by SPT (including player-scav PMC brains).
    private static void EnsureLayer(BaseBrain brain, BotOwner owner)
    {
        if (!Owns(owner) || brain.HaveLayer<TDAssaultLayer>()) return;
        var layer = new TDAssaultLayer(owner, LayerPriority, destination, moveDecision);
        if (!brain.TryAddLayer(LayerId, layer, true))
        {
            Log("LAYER_ADD_FAILED: " + owner.GetPlayer.ProfileId +
                "; brain=" + brain.GetType().Name);
            return;
        }
        brain.OnLayerChangedTo += layer.ObserveLayer;
        TowerDefencePlugin.Trace("[TD AI] LAYER_ADDED: " + owner.GetPlayer.ProfileId + "; priority=" + LayerPriority +
            "; brain=" + brain.GetType().Name);
    }

    [HarmonyPatch(typeof(StandardAssaultLayersStrategy), MethodType.Constructor,
        new Type[] { typeof(BotOwner) })]
    private static class StrategyConstructorPatch
    {
        [HarmonyPostfix]
        private static void Postfix(StandardAssaultLayersStrategy __instance, BotOwner __0)
        {
            try { EnsureLayer(__instance, __0); }
            catch (Exception ex) { Log("LAYER_ERROR: " + ex); }
        }
    }

    // AICoreStrategy.Activate enumerates the registered layers and registers them
    // with the agent. Insert before that enumeration, not in a late Update hook.
    [HarmonyPatch(typeof(AICoreStrategy<BotLogicDecision>),
        nameof(AICoreStrategy<BotLogicDecision>.Activate),
        new Type[] { typeof(AICoreAgentBase) })]
    private static class StrategyActivationPatch
    {
        [HarmonyPrefix]
        private static void Prefix(AICoreStrategy<BotLogicDecision> __instance)
        {
            try
            {
                if (!(__instance is BaseBrain brain) || !Owns(brain._owner)) return;
                EnsureLayer(brain, brain._owner);
                TowerDefencePlugin.Trace("[TD AI] STRATEGY_READY: " + brain._owner.GetPlayer.ProfileId +
                    "; brain=" + brain.GetType().Name +
                    "; tdLayer=" + brain.HaveLayer<TDAssaultLayer>());
            }
            catch (Exception ex) { Log("STRATEGY_ERROR: " + ex); }
        }
    }

    [HarmonyPatch(typeof(LocalGame), nameof(LocalGame.CleanUp))]
    private static class RaidCleanupPatch
    {
        [HarmonyPrefix]
        private static void Prefix(LocalGame __instance)
        {
            if (!ReferenceEquals(game, __instance)) return;
            Log("RESET: tracked=" + profiles.Count);
            Reset();
        }
    }
}
