using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using EFT;
using HarmonyLib;

namespace TowerDefence;

[HarmonyPatch(typeof(StandartBotBrain), nameof(StandartBotBrain.Activate), new Type[] { })]
internal static class KabanBrainPatch
{
    private static void Log(string message) =>
        TowerDefencePlugin.LogInfoStatic("[TD Kaban] " + message);

    private static bool UseRaiderBrain(BotOwner owner, WildSpawnType role)
    {
        if (!EnemyBehaviourManager.Owns(owner) || owner.Profile == null ||
            owner.Profile.Info == null || owner.Profile.Info.Settings.Role != role) return false;
        TowerDefencePlugin.Trace("[TD Kaban] SELECT_RAIDER: profile=" + owner.GetPlayer.ProfileId + "; role=" + role);
        return true;
    }

    private static bool IsConstructor(CodeInstruction code, string name, params Type[] signature)
    {
        return code.opcode == OpCodes.Newobj && code.operand is ConstructorInfo ctor &&
            ctor.DeclaringType != null && ctor.DeclaringType.Name == name &&
            typeof(BaseBrain).IsAssignableFrom(ctor.DeclaringType) &&
            ctor.GetParameters().Select(p => p.ParameterType).SequenceEqual(signature);
    }

    private static ConstructorInfo? boar, gluhar, shturman, guard, warrior, priest, raider;

    private static BaseBrain Raider(BotOwner owner) =>
        (BaseBrain)raider!.Invoke(new object[] { owner, false });

    private static BaseBrain Boar(BotOwner owner) =>
        UseRaiderBrain(owner, WildSpawnType.bossBoar) ? Raider(owner) :
            (BaseBrain)boar!.Invoke(new object[] { owner });

    private static BaseBrain Gluhar(BotOwner owner) =>
        UseRaiderBrain(owner, WildSpawnType.bossGluhar) ? Raider(owner) :
            (BaseBrain)gluhar!.Invoke(new object[] { owner });

    // Shturman's usual target layer can lead him away from the TD arena.
    // Preserve his role and gear, and use the tested raider strategy only in TD.
    private static BaseBrain Shturman(BotOwner owner) =>
        UseRaiderBrain(owner, WildSpawnType.bossKojaniy) ? Raider(owner) :
            (BaseBrain)shturman!.Invoke(new object[] { owner });

    private static BaseBrain Guard(BotOwner owner, bool close) =>
        !close && UseRaiderBrain(owner, WildSpawnType.followerBoar) ? Raider(owner) :
            (BaseBrain)guard!.Invoke(new object[] { owner, close });

    // Cultist native layers can send TD enemies far away from the arena.
    private static BaseBrain Warrior(BotOwner owner) =>
        GameSession.Current?.DifficultyId == SecretDifficultyProgress.Id &&
        UseRaiderBrain(owner, WildSpawnType.sectantWarrior) ? Raider(owner) :
            (BaseBrain)warrior!.Invoke(new object[] { owner });

    private static BaseBrain Priest(BotOwner owner) =>
        GameSession.Current?.DifficultyId == SecretDifficultyProgress.Id &&
        UseRaiderBrain(owner, WildSpawnType.sectantPriest) ? Raider(owner) :
            (BaseBrain)priest!.Invoke(new object[] { owner });

    private static void Replace(List<CodeInstruction> codes, string strategy, string factoryName,
        ref ConstructorInfo? original, params Type[] signature)
    {
        var sites = codes.Where(c => IsConstructor(c, strategy, signature)).ToList();
        var factory = AccessTools.Method(typeof(KabanBrainPatch), factoryName);
        if (sites.Count == 0 || factory == null)
        {
            Log("PATCH_SKIPPED: " + strategy);
            return;
        }
        foreach (var site in sites)
        {
            int i = codes.IndexOf(site);
            if (i + 1 >= codes.Count || !(codes[i + 1].operand is MethodInfo setter) ||
                setter.Name != "set_BaseBrain" || setter.GetParameters().Length != 1 ||
                setter.GetParameters()[0].ParameterType != typeof(BaseBrain))
            {
                Log("PATCH_SKIPPED: unexpected setter for " + strategy);
                continue;
            }
            original = (ConstructorInfo)site.operand;
            site.opcode = OpCodes.Call;
            site.operand = factory;
            Log("PATCH_READY: v4 " + strategy);
        }
    }

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var codes = instructions.ToList();
        var npc = codes.FirstOrDefault(c =>
            IsConstructor(c, "PmcLayersStrategy", typeof(BotOwner), typeof(bool)));
        if (npc == null) { Log("PATCH_SKIPPED: missing raider constructor"); return codes; }
        raider = (ConstructorInfo)npc.operand;
        Replace(codes, "BossBoarLayersStrategy", nameof(Boar), ref boar, typeof(BotOwner));
        Replace(codes, "BossGluharLayersStrategy", nameof(Gluhar), ref gluhar, typeof(BotOwner));
        Replace(codes, "BossKojaniyLayersStrategy", nameof(Shturman), ref shturman, typeof(BotOwner));
        Replace(codes, "FollowerBoarLayersStrategy", nameof(Guard), ref guard, typeof(BotOwner), typeof(bool));
        Replace(codes, "SectantWarriorLayersStrategy", nameof(Warrior), ref warrior, typeof(BotOwner));
        Replace(codes, "SectantPriestLayersStrategy", nameof(Priest), ref priest, typeof(BotOwner));
        return codes;
    }

    [HarmonyPostfix]
    private static void Postfix(StandartBotBrain __instance)
    {
        var brain = __instance.BaseBrain;
        if (brain == null || !EnemyBehaviourManager.Owns(brain._owner)) return;
        var owner = brain._owner;
        var role = owner.Profile.Info.Settings.Role;
        if (role != WildSpawnType.bossBoar && role != WildSpawnType.bossGluhar &&
            role != WildSpawnType.followerBoar && role != WildSpawnType.bossKojaniy &&
            role != WildSpawnType.sectantWarrior && role != WildSpawnType.sectantPriest) return;
        TowerDefencePlugin.Trace("[TD Kaban] ACTIVATED: profile=" + owner.GetPlayer.ProfileId + "; brain=" + brain.GetType().Name +
            "; agent=" + (__instance.Agent != null) + "; tdLayer=" + brain.HaveLayer<TDAssaultLayer>());
    }
}
