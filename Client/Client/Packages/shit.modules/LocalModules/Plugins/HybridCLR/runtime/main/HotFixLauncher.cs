using System.Reflection;
using UnityEngine;
#if UNITY_7000_0_OR_NEWER && ENABLE_CORECLR
using UnityEngine.Assemblies;
#endif

public enum CodeRuntime
{
    Native,
    Assembly,
}

internal static class HotFixLauncher
{
    internal static void PrepareMetadata(CodeRuntime runtime)
    {
#if HybridCLR && ENABLE_IL2CPP && !UNITY_EDITOR
        if (runtime == CodeRuntime.Assembly)
            foreach (var asset in Resources.LoadAll<TextAsset>("AOT"))
                HybridCLR.RuntimeApi.LoadMetadataForAOTAssembly(asset.bytes, HybridCLR.HomologousImageMode.SuperSet);
#endif
    }

    internal static void Start(CodeRuntime runtime)
    {
        Assembly assembly;
        if (Application.isEditor || runtime == CodeRuntime.Native)
        {
            assembly = null;
            foreach (var candidate in Types.GetLoadedAssemblies())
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
            var bytes = SLoader.DefaultProvider.LoadRaw("Module_HybridCLR_code");
#if UNITY_7000_0_OR_NEWER && ENABLE_CORECLR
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
