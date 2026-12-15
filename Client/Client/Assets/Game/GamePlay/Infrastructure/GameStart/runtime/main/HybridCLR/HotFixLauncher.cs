using System.Reflection;
using UnityEngine;
using UnityEngine.Assemblies;

internal static class HotFixLauncher
{
    internal static void PrepareMetadata()
    {
#if HybridCLR && ENABLE_IL2CPP && !UNITY_EDITOR
        if (GameStart.Inst.Runtime == CodeRuntime.Assembly)
            foreach (var asset in Resources.LoadAll<TextAsset>("AOT"))
                HybridCLR.RuntimeApi.LoadMetadataForAOTAssembly(asset.bytes, HybridCLR.HomologousImageMode.SuperSet);
#endif
    }

    internal static void Start()
    {
        Assembly assembly;
        if (Application.isEditor || GameStart.Inst.Runtime == CodeRuntime.Native)
        {
            assembly = null;
            foreach (var candidate in CurrentAssemblies.GetLoadedAssemblies())
            {
                if (candidate.GetName().Name != "Game.HotFix") continue;
                assembly = candidate;
                break;
            }
            if (assembly == null)
            {
                Debug.LogError("找不到 Game.HotFix 程序集");
                return;
            }
        }
        else
        {
            var bytes = SLoader.DefaultProvider.LoadRaw("Module_GameStart_code");
#if ENABLE_CORECLR
            assembly = CurrentAssemblies.LoadFromBytes(bytes);
#else
            assembly = Assembly.Load(bytes);
#endif
        }

        assembly.GetType("Program", throwOnError: true)
            .GetMethod("Main", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .Invoke(null, null);
    }
}
