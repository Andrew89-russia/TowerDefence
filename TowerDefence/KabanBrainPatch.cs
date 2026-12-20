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

    private static bool IsKolontayRole(WildSpawnType role)
    {
        return role == WildSpawnType.bossKolontay ||
               role == WildSpawnType.followerKolontayAssault ||
               role == WildSpawnType.followerKolontaySecurity;
    }

    private static bool UseKolontayRaiderBrain(BotOwner owner)
    {
        if (!EnemyBehaviourManager.Owns(owner) ||
            owner.Profile?.Info == null)
            return false;

        var role = owner.Profile.Info.Settings.Role;

        return IsKolontayRole(role) &&
               UseRaiderBrain(owner, role);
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

    private static void ReplaceKolontay(
    List<CodeInstruction> codes)
    {
        int replaced = 0;

        for (int i = 0; i < codes.Count - 1; i++)
        {
            var site = codes[i];

            if (site.opcode != OpCodes.Newobj ||
                !(site.operand is ConstructorInfo ctor) ||
                ctor.DeclaringType == null)
                continue;

            var type = ctor.DeclaringType;

            if (!typeof(BaseBrain).IsAssignableFrom(type))
                continue;

            if (type.Name.IndexOf(
                "Kolontay",
                StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            if (!(codes[i + 1].operand is MethodInfo setter) ||
                setter.Name != "set_BaseBrain" ||
                setter.GetParameters().Length != 1 ||
                setter.GetParameters()[0].ParameterType !=
                    typeof(BaseBrain))
            {
                Log("KOLONTAY_SKIPPED: unexpected setter; " +
                    type.Name);

                continue;
            }

            var parameters = ctor.GetParameters();

            if (parameters.Length == 0 ||
                parameters[0].ParameterType != typeof(BotOwner))
            {
                Log("KOLONTAY_SKIPPED: unsupported constructor; " +
                    type.Name);

                continue;
            }

            try
            {
                var signature = parameters
                    .Select(p => p.ParameterType)
                    .ToArray();

                var factory = new DynamicMethod(
                    "TD_Raider_" + type.Name + "_" + i,
                    typeof(BaseBrain),
                    signature,
                    typeof(KabanBrainPatch),
                    true);

                var il = factory.GetILGenerator();

                var original = il.DefineLabel();

                var check = AccessTools.Method(
                    typeof(KabanBrainPatch),
                    nameof(UseKolontayRaiderBrain));

                var createRaider = AccessTools.Method(
                    typeof(KabanBrainPatch),
                    nameof(Raider));

                // Проверяем принадлежность бота к TD.
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Call, check);
                il.Emit(OpCodes.Brfalse, original);

                // Создаём стратегию рейдера.
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Call, createRaider);
                il.Emit(OpCodes.Ret);

                // В обычном рейде сохраняем оригинальный ИИ.
                il.MarkLabel(original);

                for (int p = 0; p < signature.Length; p++)
                    il.Emit(OpCodes.Ldarg, (short)p);

                il.Emit(OpCodes.Newobj, ctor);
                il.Emit(OpCodes.Ret);

                site.opcode = OpCodes.Call;
                site.operand = factory;

                replaced++;

                Log("KOLONTAY_PATCH_READY: " + type.Name);
            }
            catch (Exception ex)
            {
                Log("KOLONTAY_PATCH_ERROR: " +
                    type.Name + "; " + ex);
            }
        }

        Log("KOLONTAY_PATCH_TOTAL: " + replaced);
    }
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
        ReplaceKolontay(codes);
        return codes;
    }

    [HarmonyPostfix]
    private static void Postfix(StandartBotBrain __instance)
    {
        var brain = __instance.BaseBrain;

        if (brain == null || !EnemyBehaviourManager.Owns(brain._owner))
            return;

        var owner = brain._owner;
        var role = owner.Profile.Info.Settings.Role;

        if (role != WildSpawnType.bossBoar &&
            role != WildSpawnType.bossGluhar &&
            role != WildSpawnType.followerBoar &&
            role != WildSpawnType.bossKojaniy &&
            role != WildSpawnType.sectantWarrior &&
            role != WildSpawnType.sectantPriest &&
            !IsKolontayRole(role))
            return;

        TowerDefencePlugin.Trace(
            "[TD Kaban] ACTIVATED: profile=" + owner.GetPlayer.ProfileId +
            "; brain=" + brain.GetType().Name +
            "; agent=" + (__instance.Agent != null) +
            "; tdLayer=" + brain.HaveLayer<TDAssaultLayer>());
    }
}
