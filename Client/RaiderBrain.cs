using EFT;
using HarmonyLib;

namespace TowerDefence;

// IL2CPP selects the native strategy during Activate. Limit the role change to that call.
[HarmonyPatch(typeof(StandartBotBrain),nameof(StandartBotBrain.Activate),new Type[]{})]
internal static class RaiderBrain
{
    sealed class Selection(Profile profile,BotSettings? settings,WildSpawnType role,WildSpawnType settingsRole)
    {
        bool restored;
        internal void Restore()
        {
            if(restored) return;
            try { profile.Info.Settings.Role=role; }
            finally { if(settings!=null) settings._role=settingsRole; }
            restored=true;
        }

        internal void Report(StandartBotBrain brain)
        {
            var strategy=brain.BaseBrain?.GetIl2CppType()?.Name??"none";
            string message=$"[TD AI] {role} strategy={strategy}, restored={profile.Info.Settings.Role}";
            if(strategy==nameof(PmcLayersStrategy)) TowerDefencePlugin.Logger.LogInfo(message);
            else TowerDefencePlugin.Logger.LogWarning(message);
        }
    }

    [HarmonyPrefix]
    static void Choose(StandartBotBrain __instance,out Selection? __state)
    {
        __state=null;
        if(RaidSquad.Active is not {} team) return;
        var owner=__instance._owner;
        if(owner==null || owner.Profile is not {} profile || profile.Info?.Settings is not {} info ||
            !team.UseRaider(profile.Id,info.Role)) return;
        var settings=owner.Settings;
        __state=new Selection(profile,settings,info.Role,settings?._role??info.Role);
        try
        {
            info.Role=WildSpawnType.pmcBot;
            if(settings!=null) settings._role=WildSpawnType.pmcBot;
        }
        catch
        {
            __state.Restore();
            throw;
        }
    }

    [HarmonyPostfix]
    static void Restore(StandartBotBrain __instance,Selection? __state)
    {
        if(__state==null) return;
        __state.Restore();
        __state.Report(__instance);
    }

    [HarmonyFinalizer]
    static void OnFailure(Selection? __state)=>__state?.Restore();
}
