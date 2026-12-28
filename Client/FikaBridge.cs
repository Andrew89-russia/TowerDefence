using BepInEx.Unity.IL2CPP;
using System.Reflection;
using System.Runtime.Loader;

namespace TowerDefence;

internal static class FikaBridge
{
    internal static void Activate(TowerDefencePlugin plugin)
    {
        var log=TowerDefencePlugin.Logger;
        try
        {
            var plugins=IL2CPPChainloader.Instance.Plugins;
            if(!plugins.TryGetValue("com.fika.core",out var info) || info.Instance==null)
            {
                log.LogInfo("[TD Fika] Inactive. Solo mode.");
                return;
            }
            var version=info.Instance.GetType().Assembly.GetName().Version;
            if(version?.Major!=3)
            {
                log.LogWarning($"[TD Fika] Unsupported Fika {version}. Adapter inactive.");
                return;
            }
            var assembly=typeof(TowerDefencePlugin).Assembly;
            if(File.Exists(Path.Combine(Path.GetDirectoryName(assembly.Location)!,"TowerDefence.Fika.dll")))
            {
                log.LogWarning("[TD Fika] Remove legacy TowerDefence.Fika.dll and restart. Embedded adapter skipped.");
                return;
            }
            using var payload=assembly.GetManifestResourceStream("TowerDefence.Fika.dll")
                ?? throw new InvalidDataException("Build the unified plugin with Build.ps1");
            var context=AssemblyLoadContext.GetLoadContext(assembly)??AssemblyLoadContext.Default;
            var adapter=context.LoadFromStream(payload);
            var entry=adapter.GetType("TowerDefence.Coop.FikaPluginTD",true)!
                .GetMethod("Activate",BindingFlags.Static|BindingFlags.Public)
                ?? throw new MissingMethodException("Fika adapter entry point");
            entry.Invoke(null,new object[]{plugin});
        }
        catch(Exception ex)
        {
            SoloRaid.CoopEnabled=false;
            log.LogWarning("[TD Fika] Adapter inactive. "+ex.GetBaseException());
        }
    }
}
