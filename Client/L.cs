using UnityEngine;
namespace TowerDefence;

internal static class L
{
    static int frame=-1;
    static bool ru=true;
    static string? last;
    internal static bool Ru
    {
        get
        {
            if(frame==Time.frameCount) return ru;
            frame=Time.frameCount;
            try
            {
                var culture=EFT.LocalizationManager.Instance?.Culture;
                if(!string.IsNullOrEmpty(culture) && last!=culture)
                {
                    last=culture;
                    ru=Language.Russian(culture);
                    TowerDefencePlugin.Logger.LogInfo($"[TD Localization] Game={culture}, mod={(ru?"ru":"en")}");
                }
            }
            catch(Exception e)
            {
                if(last==null) { last="unknown"; TowerDefencePlugin.Logger.LogWarning("[TD Localization] "+e.Message); }
            }
            return ru;
        }
    }
    internal static bool UseGameText=>Ru || last?.StartsWith("en",StringComparison.OrdinalIgnoreCase)==true;
    internal static string T(string value)=>Language.Translate(value,Ru);
}
