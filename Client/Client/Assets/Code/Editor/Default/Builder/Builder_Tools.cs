using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.PackageManager;
using UnityEngine;
using YooAsset;
using YooAsset.Editor;

[Serializable]
public class BuilderArgs : RPCArgs
{
    public string PackageName = "";
    public string vs = "";
    public string upmethod = "ssh";
    public string url = "";
    public string user = "";
    public string pass = "";
    public string sshKey = "";
    public string path = "";
    public int uploadConcurrency = 4;

    [System.Runtime.Serialization.DataMember] internal string compilationCheckpoint;
}

[Serializable]
public sealed class BuilderQueryResult
{
    public string vs;
}

[Serializable]
public sealed class Builder_raw : BuilderArgs
{
    [RPCQuery]
    static BuilderQueryResult query(Builder_raw args) => Builder_Tools.query(args);

    [RPC(1)]
    static Task GitOrSvnPull(Builder_raw args) => Builder_Tools.GitOrSvnPull(args);

    [RPC(3)]
    static void Build_Bundle(Builder_raw args) => Builder_Tools.Build_Bundle_raw(args);

    [RPC(4)]
    static IAsyncEnumerable<string> Up_Bundles(Builder_raw args) => Builder_Tools.Up_Bundles(args);
}
[Serializable]
public sealed class Builder_res : BuilderArgs
{
    [RPCQuery]
    static BuilderQueryResult query(Builder_res args) => Builder_Tools.query(args);

    [RPC(1)]
    static Task GitOrSvnPull(Builder_res args) => Builder_Tools.GitOrSvnPull(args);

    [RPC(3)]
    static void Build_Bundle(Builder_res args) => Builder_Tools.Build_Bundle_res(args);

    [RPC(4)]
    static IAsyncEnumerable<string> Up_Bundles(Builder_res args) => Builder_Tools.Up_Bundles(args);
}
static class Builder_Tools
{
    public static BuilderQueryResult query(BuilderArgs args)
    {
        string packageName = args.PackageName;
        if (string.IsNullOrWhiteSpace(packageName))
            throw new ArgumentException("缺少 PackageName，请在 RPC 参数中填写资源包名。");
        string marker = YooAssetConfiguration.GetPackageVersionFileName(packageName);
        foreach (var dir in BuildVersions(packageName))
        {
            string file = Path.Combine(dir, marker);
            if (!File.Exists(file)) continue;
            string version = File.ReadAllText(file).Trim();
            if (version == Path.GetFileName(dir)) return new BuilderQueryResult { vs = version };
        }
        return new BuilderQueryResult { vs = "" };
    }


    // ============================================================
    // Git Pull（自动检测仓库和分支）
    // ============================================================
    const string CompilationFailure = "Builder_Tools.CompilationFailure";

    public static async Task GitOrSvnPull(BuilderArgs args)
    {
        if (PowerShellBuildWorker.IsRunning)
        {
            AssetDatabase.DisallowAutoRefresh();
            try
            {
                await UpdateWorkingCopy();
                PowerShellBuildWorker.RefreshScriptsAfterReturn();
            }
            finally { AssetDatabase.AllowAutoRefresh(); }
            return;
        }

        // A restored window invocation already reached this marker after the repository update.
        if (Guid.TryParseExact(args.compilationCheckpoint, "N", out _))
        {
            string failure = SessionState.GetString(CompilationFailure + "." + args.compilationCheckpoint, "");
            if (!string.IsNullOrEmpty(failure)) throw new InvalidOperationException(failure);
            UnityEngine.Debug.Log("源码已更新，程序集重载后继续构建。");
            return;
        }
        args.compilationCheckpoint = null;
        await UpdateWorkingCopy();

        var errors = new List<string>();
        string token = Guid.NewGuid().ToString("N");
        string failureKey = CompilationFailure + "." + token;
        bool finished = false;
        bool compiledAssembly = false;
        void OnAssemblyCompiled(string assembly, CompilerMessage[] messages)
        {
            compiledAssembly = true;
            errors.AddRange(messages.Where(message => message.type == CompilerMessageType.Error).Select(message => message.message));
            if (errors.Count > 0)
                SessionState.SetString(failureKey, "脚本编译失败\n" + string.Join("\n", errors));
        }
        void OnCompilationFinished(object context)
        {
            finished = true;
        }
        CompilationPipeline.assemblyCompilationFinished += OnAssemblyCompiled;
        CompilationPipeline.compilationFinished += OnCompilationFinished;
        try
        {
            args.compilationCheckpoint = token;
            AssetDatabase.Refresh();
            if (!finished && !EditorApplication.isCompiling) CompilationPipeline.RequestScriptCompilation();
            var deadline = DateTime.UtcNow.AddMinutes(10);
            while (!finished && DateTime.UtcNow < deadline) await Task.Delay(100);
            if (errors.Count > 0) throw new InvalidOperationException("脚本编译失败\n" + string.Join("\n", errors));
            if (!finished) throw new TimeoutException("等待脚本编译超时");
            while (compiledAssembly && DateTime.UtcNow < deadline) await Task.Delay(100);
            if (compiledAssembly) throw new TimeoutException("等待程序集重载超时");
        }
        finally
        {
            CompilationPipeline.assemblyCompilationFinished -= OnAssemblyCompiled;
            CompilationPipeline.compilationFinished -= OnCompilationFinished;
            SessionState.EraseString(failureKey);
            args.compilationCheckpoint = null;
        }
    }

    static async Task UpdateWorkingCopy()
    {
        // 从当前 Unity 项目目录向上查找 .git .svn 目录
        string currentDir = Application.dataPath;
        string repoPath = null;
        bool isGit = false;
        while (!string.IsNullOrEmpty(currentDir))
        {
            if (Directory.Exists(Path.Combine(currentDir, ".git")) || File.Exists(Path.Combine(currentDir, ".git")))
            {
                repoPath = currentDir;
                isGit = true;
                break;
            }
            if (Directory.Exists(Path.Combine(currentDir, ".svn")))
            {
                repoPath = currentDir;
                break;
            }
            currentDir = Directory.GetParent(currentDir)?.FullName;
        }

        if (string.IsNullOrEmpty(repoPath))
            throw new Exception("未找到 git仓库或svn根 目录");

        if (isGit)
        {
            // 执行 git pull
            ProcessStartInfo psi;
            if (Application.platform == RuntimePlatform.WindowsEditor)
            {
                psi = new ProcessStartInfo("git", $"pull")
                {
                    WorkingDirectory = repoPath,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
            }
            else if (Application.platform == RuntimePlatform.OSXEditor)
            {
                // 执行 git pull，并临时指定 credential.helper（确保生效）
                psi = new ProcessStartInfo("git", "-c credential.helper=osxkeychain pull")
                {
                    WorkingDirectory = repoPath,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
            }
            else
                throw new NotSupportedException();

            await RunUpdate(psi, "git pull");
        }
        else
        {
            var psi = new ProcessStartInfo
            {
                FileName = "svn",
                Arguments = "update --non-interactive",
                WorkingDirectory = repoPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8
            };
            await RunUpdate(psi, "svn update");
        }
    }

    static async Task RunUpdate(ProcessStartInfo startInfo, string operation)
    {
        startInfo.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
        startInfo.EnvironmentVariables["GCM_INTERACTIVE"] = "Never";
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException($"无法启动 {operation}");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        Task completed = Task.WhenAll(output, error, Task.Run(() => process.WaitForExit()));
        using var timeout = new System.Threading.CancellationTokenSource();
        if (await Task.WhenAny(completed, Task.Delay(TimeSpan.FromMinutes(5), timeout.Token)) != completed)
        {
            if (!process.HasExited) process.Kill();
            throw new TimeoutException($"{operation} 超时");
        }
        timeout.Cancel();
        await completed;
        if (process.ExitCode != 0) throw new InvalidOperationException($"{operation} 失败: {await error}");
        UnityEngine.Debug.Log($"{operation} 成功: {await output}");
    }

    // ============================================================
    // 构建资源包
    // ============================================================
    public static string Build_Bundle_raw(BuilderArgs args)
    {
        var PackageName = args.PackageName;
        var vs = args.vs;
        var PipelineName = BundleBuilderSetting.GetPackageBuildPipeline(PackageName);
        
        var fileNameStyle = BundleBuilderSetting.GetPackageFileNameStyle(PackageName, PipelineName);
        var clearBuildCache = BundleBuilderSetting.GetPackageClearBuildCache(PackageName, PipelineName);
        var useAssetDependencyDB = BundleBuilderSetting.GetPackageUseAssetDependencyDB(PackageName, PipelineName);

        RawFileBuildParameters buildParameters = new RawFileBuildParameters();
        buildParameters.BuildOutputRoot = BundleBuilderHelper.GetDefaultBuildOutputRoot();
        buildParameters.BundledFileRoot = BundleBuilderHelper.GetStreamingAssetsRoot();
        buildParameters.BuildPipeline = PipelineName.ToString();
        buildParameters.BuildBundleType = (int)EBundleType.RawBundle;
        buildParameters.BuildTarget = EditorUserBuildSettings.activeBuildTarget;
        buildParameters.PackageName = PackageName;
        buildParameters.PackageVersion = args.vs = ResolveVersion(vs, GetNextBuildVersion(PackageName));
        buildParameters.VerifyBuildingResult = true;
        buildParameters.FileNameStyle = fileNameStyle;
        buildParameters.ClearBuildCacheFiles = clearBuildCache;
        buildParameters.UseAssetDependencyDB = useAssetDependencyDB;
        buildParameters.BundleEncryptor = CreateBundleEncryptorInstance(PackageName);
        buildParameters.ManifestEncryptor = CreateManifestEncryptorInstance(PackageName);
        buildParameters.ManifestDecryptor = CreateManifestDecryptorInstance(PackageName);

        RawFileBuildPipeline pipeline = new RawFileBuildPipeline();
        var buildResult = pipeline.Run(buildParameters, true);
        if (!buildResult.Success)
            throw new Exception($"构建失败 [{buildResult.ErrorInfo}]");

        RemoveBuildReports(buildParameters.PackageName, buildParameters.PackageVersion);
        return buildParameters.PackageVersion;
    }
    public static string Build_Bundle_res(BuilderArgs args)
    { 
        string[] guids = AssetDatabase.FindAssets("t:TMP_FontAsset");
        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var asset = AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>(path);
            if (asset != null && asset.atlasPopulationMode != TMPro.AtlasPopulationMode.Static)
                asset.ClearFontAssetData(true);
        }
        AssetDatabase.Refresh();
        var PackageName = args.PackageName;
        var vs = args.vs;
        var PipelineName = BundleBuilderSetting.GetPackageBuildPipeline(PackageName);

        var fileNameStyle = BundleBuilderSetting.GetPackageFileNameStyle(PackageName, PipelineName);
        var compressOption = BundleBuilderSetting.GetPackageCompressOption(PackageName, PipelineName);
        var clearBuildCache = BundleBuilderSetting.GetPackageClearBuildCache(PackageName, PipelineName);
        var useAssetDependencyDB = BundleBuilderSetting.GetPackageUseAssetDependencyDB(PackageName, PipelineName);

        ScriptableBuildParameters buildParameters = new ScriptableBuildParameters();
        buildParameters.BuildOutputRoot = BundleBuilderHelper.GetDefaultBuildOutputRoot();
        buildParameters.BundledFileRoot = BundleBuilderHelper.GetStreamingAssetsRoot();
        buildParameters.BuildPipeline = PipelineName.ToString();
        buildParameters.BuildBundleType = (int)EBundleType.AssetBundle;
        buildParameters.BuildTarget = EditorUserBuildSettings.activeBuildTarget;
        buildParameters.PackageName = PackageName;
        buildParameters.PackageVersion = args.vs = ResolveVersion(vs, GetNextBuildVersion(PackageName));
        buildParameters.EnableSharePackRule = true;
        buildParameters.VerifyBuildingResult = true;
        buildParameters.FileNameStyle = fileNameStyle;
        buildParameters.CompressOption = compressOption;
        buildParameters.ClearBuildCacheFiles = clearBuildCache;
        buildParameters.UseAssetDependencyDB = useAssetDependencyDB;
        buildParameters.BundleEncryptor = CreateBundleEncryptorInstance(PackageName);
        buildParameters.ManifestEncryptor = CreateManifestEncryptorInstance(PackageName);
        buildParameters.ManifestDecryptor = CreateManifestDecryptorInstance(PackageName);
        buildParameters.BuiltinShadersBundleName = GetBuiltinShaderBundleName(PackageName);

        ScriptableBuildPipeline pipeline = new ScriptableBuildPipeline();
        var buildResult = pipeline.Run(buildParameters, true);
        if (!buildResult.Success)
            throw new Exception($"构建失败 [{buildResult.ErrorInfo}]");

        RemoveBuildReports(buildParameters.PackageName, buildParameters.PackageVersion);
        return buildParameters.PackageVersion;
    }
    static IBundleEncryptor CreateBundleEncryptorInstance(string PackageName)
    {
        var className = BundleBuilderSetting.GetPackageBundleEncryptorClassName(PackageName, BundleBuilderSetting.GetPackageBuildPipeline(PackageName));
        var classTypes = EditorAssemblyUtility.GetAssignableTypes(typeof(IBundleEncryptor));
        var classType = classTypes.Find(x => x.FullName.Equals(className));
        if (classType != null)
            return (IBundleEncryptor)Activator.CreateInstance(classType);

        UnityEngine.Debug.LogWarning($"Bundle encryptor class type not found: '{className}'.");
        return null;
    }
    static IManifestEncryptor CreateManifestEncryptorInstance(string PackageName)
    {
        var className = BundleBuilderSetting.GetPackageManifestEncryptorClassName(PackageName, BundleBuilderSetting.GetPackageBuildPipeline(PackageName));
        var classTypes = EditorAssemblyUtility.GetAssignableTypes(typeof(IManifestEncryptor));
        var classType = classTypes.Find(x => x.FullName.Equals(className));
        if (classType != null)
            return (IManifestEncryptor)Activator.CreateInstance(classType);

        UnityEngine.Debug.LogWarning($"Manifest encryptor class type not found: '{className}'.");
        return null;
    }
    static IManifestDecryptor CreateManifestDecryptorInstance(string PackageName)
    {
        var className = BundleBuilderSetting.GetPackageManifestDecryptorClassName(PackageName, BundleBuilderSetting.GetPackageBuildPipeline(PackageName));
        var classTypes = EditorAssemblyUtility.GetAssignableTypes(typeof(IManifestDecryptor));
        var classType = classTypes.Find(x => x.FullName.Equals(className));
        if (classType != null)
            return (IManifestDecryptor)Activator.CreateInstance(classType);

        UnityEngine.Debug.LogWarning($"Manifest decryptor class type not found: '{className}'.");
        return null;
    }
    static string GetBuiltinShaderBundleName(string PackageName)
    {
        var uniqueBundleName = BundleCollectorSettingData.Setting.UniqueBundleName;
        var packRuleResult = DefaultBundlePackRule.CreateShadersPackRuleResult();
        return packRuleResult.GetBundleName(PackageName, uniqueBundleName);
    }

    // ============================================================
    // 上传资源包
    // ============================================================
    public static async IAsyncEnumerable<string> Up_Bundles(BuilderArgs args)
    {
        string packageDir = GetPackageOutputDirectory(args.PackageName);
        if (!Directory.Exists(packageDir)) throw new DirectoryNotFoundException($"包目录不存在: {packageDir}");
        string version = args.vs;
        if (string.IsNullOrEmpty(version))
            version = Directory.GetDirectories(packageDir).Select(Path.GetFileName)
                .Where(name => Version.TryParse(name, out _)).OrderByDescending(name => new Version(name)).FirstOrDefault();
        if (version == null) throw new InvalidOperationException($"未找到版本目录: {packageDir}");
        string versionDir = Path.Combine(packageDir, ResolveVersion(version, null));
        int lanes = args.uploadConcurrency;
        if (lanes < 1 || lanes > 16) throw new ArgumentOutOfRangeException(nameof(args.uploadConcurrency), "并发数必须为 1 到 16");
        var connect = BundleUpload.ConnectionFactory(args.upmethod, args.url,
            args.user, args.pass, args.sshKey,
            args.path, lanes);
        await foreach (var message in BundleUpload.Run(versionDir, lanes, connect))
            yield return message;
        yield return $"版本={version}";
    }

    // ============================================================
    // 获取版本号
    // ============================================================
    static string ResolveVersion(string requested, string fallback)
    {
        string version = string.IsNullOrEmpty(requested) ? fallback : requested;
        if (!Version.TryParse(version, out _)) throw new ArgumentException($"无效的资源版本: {version}");
        return version;
    }

    static string GetPackageOutputDirectory(string packageName)
    {
        if (string.IsNullOrWhiteSpace(packageName) || packageName == "." || packageName == ".." ||
            packageName.IndexOfAny(new[] { '/', '\\', ':' }) >= 0)
            throw new ArgumentException("PackageName 必须是单个目录名");
        return Path.Combine(BundleBuilderHelper.GetDefaultBuildOutputRoot(), EditorUserBuildSettings.activeBuildTarget.ToString(), packageName);
    }

    static IEnumerable<string> BuildVersions(string packageName)
    {
        string root = GetPackageOutputDirectory(packageName);
        if (!Directory.Exists(root)) return Enumerable.Empty<string>();
        return Directory.EnumerateDirectories(root)
            .Where(dir => Version.TryParse(Path.GetFileName(dir), out _))
            .OrderByDescending(dir => new Version(Path.GetFileName(dir)));
    }

    static string GetNextBuildVersion(string packageName)
    {
        string latest = BuildVersions(packageName).FirstOrDefault();
        if (latest == null) return "1.0.0";
        var version = new Version(Path.GetFileName(latest));
        return $"{version.Major}.{version.Minor}.{version.Build + 1}";
    }

    // ============================================================
    // 构建报告不参与发布，待传资源由目标服务器的实际内容决定。
    static void RemoveBuildReports(string packageName, string version)
    {
        string dir = Path.Combine(BundleBuilderHelper.GetDefaultBuildOutputRoot(),
            EditorUserBuildSettings.activeBuildTarget.ToString(), packageName, version);
        foreach (var file in new DirectoryInfo(dir).GetFiles())
        {
            if (file.Extension == ".json" || file.Extension == ".xml" || file.Extension == ".report")
                file.Delete();
        }
    }
}
