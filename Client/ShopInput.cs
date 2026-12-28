using EFT;
using EFT.InputSystem;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace TowerDefence;

[HarmonyPatch(typeof(InputNode),nameof(InputNode.TranslateInput))]
internal static class ShopInput
{
    internal static FieldShop? Current;
    [HarmonyPrefix]
    static void Capture(InputNode __instance,Il2CppSystem.Collections.Generic.List<ECommand> __0,
        ref Il2CppStructArray<float> __1,ref ECursorResult __2)
    {
        if(Current is not {} shop || __0==null) return;
        try
        {
            var owner=__instance.TryCast<GamePlayerOwner>();
            if(owner==null || !shop.Owns(owner)) return;
            if(RaidTools.Visible && __0.Contains(ECommand.Escape))
            {
                while(__0.Remove(ECommand.Escape)) { }
                RaidTools.Dismiss();
                return;
            }
            if(shop.Open)
            {
                bool close=__0.Contains(ECommand.Escape);
                for(int i=__0.Count-1;i>=0;i--)
                {
                    var c=__0[i];
                    if(c!=ECommand.EndShooting && c!=ECommand.EndAlternativeShooting &&
                        (c==ECommand.Escape || InputNode.GetDefaultBlockResult(c)!=InputNode.ETranslateResult.Ignore)) __0.RemoveAt(i);
                }
                __1=null!;
                __2=ECursorResult.ShowCursor;
                if(close) shop.Hide();
                return;
            }
            if(__0.Contains(ECommand.BeginInteracting) && shop.TryOpenBox(owner))
            {
                __0.Remove(ECommand.BeginInteracting);
                __0.Remove(ECommand.EndInteracting);
            }
        }
        catch(Exception ex)
        {
            shop.Hide();
            Current=null;
            TowerDefencePlugin.Logger.LogWarning("[TD Input] "+ex);
        }
    }
}
