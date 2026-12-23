using System;
using System.IO;
using System.Linq;
using UnityEditor;
using BuildResult = UnityEditor.Build.Reporting.BuildResult;
using UnityEditor.SceneManagement;
using UnityEditor.Build;
using YooAsset;
using YooAsset.Editor;

[Serializable]
public sealed class PlayerBuilder : UploadArgs
{
    public enum ClientMode
    {
        OfflinePlayMode,
        HostPlayMode
    }

    public enum ResourceMode
    {
        Rebuild,
        Empty,
        Reuse
    }

    public string applicationIdentifier = "";
    public string appVersion = "";
    public int androidVersionCode;
    public bool debug;
    public CodeRuntime runtime = CodeRuntime.Native;

    public ClientMode playMode = ClientMode.OfflinePlayMode;
    public string fallBackResUrl = "";

    public ResourceMode rawMode = ResourceMode.Rebuild;
    public ResourceMode resMode = ResourceMode.Rebuild;
    public string rawVersion = "";
    public string resVersion = "";

    [RPC(0)]
    static System.Threading.Tasks.Task GitOrSvnPull(PlayerBuilder args) => BuildSource.GitOrSvnPull();

    const string Backup = "Library/RpcHost/PlayerDefines.txt";
    static NamedBuildTarget CurrentTarget => NamedBuildTarget.FromBuildTargetGroup(
        BuildPipeline.GetBuildTargetGroup(EditorUserBuildSettings.activeBuildTarget));

    [RPC(1)]
    static void PrepareBuild(PlayerBuilder args)
    {
        if (BuildPipeline.isBuildingPlayer || EditorApplication.isPlayingOrWillChangePlaymode ||
            EditorApplication.isCompiling || EditorApplication.isUpdating)
            throw new InvalidOperationException("请等待 Unity 回到空闲编辑状态再构建。");
        var target = CurrentTarget;
        if (target != NamedBuildTarget.Android && target != NamedBuildTarget.Standalone)
            throw new NotSupportedException($"不支持的平台：{target.TargetName}");
        var original = PlayerSettings.GetScriptingDefineSymbols(target);
        if (File.Exists(Backup))
        {
            var saved = File.ReadAllLines(Backup);
            var debug = SSetting.CoreSetting.DebugEnableString;
            if (saved.Length != 2 || saved[0] != target.TargetName ||
                !saved[1].Split(';').Except(new[] { debug }).ToHashSet()
                    .SetEquals(original.Split(';').Except(new[] { debug })))
                throw new InvalidOperationException("上次构建的平台或宏已变更，请检查并使用 Tools/恢复中断构建的编译宏。");
            // Retry the same preparation without overwriting the pre-build settings.
            if (original.Split(';').Contains(debug) == args.debug) return;
            RestoreDefines();
            throw new InvalidOperationException("已恢复上次中断的构建宏，请等待编译完成后重试。");
        }
        if (original.Split(';').Contains(SSetting.CoreSetting.DebugEnableString) == args.debug) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Backup));
        File.WriteAllLines(Backup, new[] { target.TargetName, original });
        try
        {
            AppSettingEditor.SetDebug(target, args.debug);
            AssetDatabase.SaveAssets();
        }
        catch
        {
            RestoreDefines();
            throw;
        }
    }

    [MenuItem("Tools/恢复中断构建的编译宏")]
    static void RestoreDefines()
    {
        if (!File.Exists(Backup)) return;
        var lines = File.ReadAllLines(Backup);
        var target = new[] { NamedBuildTarget.Android, NamedBuildTarget.Standalone }.Single(t => t.TargetName == lines[0]);
        PlayerSettings.SetScriptingDefineSymbols(target, lines[1]);
        AssetDatabase.SaveAssets();
        File.Delete(Backup);
    }

    [RPC(2)]
    static async System.Threading.Tasks.Task<string> Build_Player(PlayerBuilder args)
    {
        try
        {
            if (SSetting.CoreSetting.Debug != args.debug ||
                PlayerSettings.GetScriptingDefineSymbols(CurrentTarget).Split(';').Contains(SSetting.CoreSetting.DebugEnableString) != args.debug)
                throw new InvalidOperationException("DebugEnable 与打包参数不一致。请选择 PrepareBuild 和 Build_Player，或使用当前已编译的调试设置。");
            if (args.rawMode == ResourceMode.Rebuild)
                args.rawVersion = await args.ResourceVersion(ResourcePackageName.Raw, args.rawVersion);
            if (args.resMode == ResourceMode.Rebuild)
                args.resVersion = await args.ResourceVersion(ResourcePackageName.Res, args.resVersion);
            return Build(args);
        }
        finally { RestoreDefines(); }
    }

    string AppVersion()
    {
        var version = string.IsNullOrWhiteSpace(appVersion) ? PlayerSettings.bundleVersion : appVersion.Trim();
        if (!Version.TryParse(version, out var parsed) || parsed.ToString() != version)
            throw new ArgumentException("应用版本应为数字版本，例如 1.0.0。");
        return version;
    }

    const string Timestamp = "yyyyMMdd-HHmmss-fff";

    static string BuildRoot(BuildTarget target, string version) =>
        Path.GetFullPath(Path.Combine("Builds", target.ToString(), version));

    [RPC(3)]
    static async System.Collections.Generic.IAsyncEnumerable<string> Up_Player(PlayerBuilder args)
    {
        if (string.IsNullOrWhiteSpace(args.uploadHost))
        {
            yield return "未配置上传地址，跳过资源和客户端上传。";
            yield break;
        }
        var target = EditorUserBuildSettings.activeBuildTarget;
        var version = args.AppVersion();
        var root = new DirectoryInfo(BuildRoot(target, version));
        var build = root.Exists ? root.GetDirectories()
            .Where(d => DateTime.TryParseExact(d.Name, Timestamp, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out _) && File.Exists(d.FullName + ".complete"))
            .OrderByDescending(d => d.Name, StringComparer.Ordinal).FirstOrDefault() : null;
        if (build == null) throw new InvalidOperationException($"未找到成功构建的 {target} {version}，请先执行 Build_Player。");
        var relative = $"{target}/{version}/{build.Name}";
        var destination = relative;
        if (!string.IsNullOrEmpty(args.uploadPath)) destination = args.uploadPath.TrimEnd('/') + "/" + destination;
        var connect = BuildTransfer.ConnectionFactory(args.uploadMethod, args.uploadHost, args.username, args.password, args.sshKey, destination, 1);
        // Older receipts contain only the player filename.
        var receipt = File.ReadAllLines(build.FullName + ".complete");
        if (receipt.Length == 0) throw new InvalidDataException("构建记录为空。");
        var fileName = receipt[0];
        bool android = target == BuildTarget.Android;
        var cleanup = new System.Collections.Generic.List<Action>();
        foreach (var line in receipt.Skip(1))
        {
            var parts = line.Split('=');
            if (parts.Length != 2 || !Enum.TryParse<ResourcePackageName>(parts[0], out var package) ||
                !Enum.IsDefined(typeof(ResourcePackageName), package) || !Version.TryParse(parts[1], out _))
                throw new InvalidDataException($"构建记录中的资源版本无效：{line}");
            yield return $"上传重建资源 {package} {parts[1]}";
            await foreach (var message in BuilderTools.UploadBundlesAsync(args, package, parts[1], deferredCleanup: cleanup))
                yield return $"[{package}] {message}";
        }
        yield return $"准备上传 {build.FullName} 到 {destination}";
        var name = await System.Threading.Tasks.Task.Run(() => PlayerUpload.PublishPlayer(build, fileName, android, connect));
        if (cleanup.Count > 0)
        {
            // A later Up_Player retry should only need the retained player.
            var record = build.FullName + ".complete";
            var tmp = record + "." + Guid.NewGuid().ToString("N");
            File.WriteAllLines(tmp, new[] { fileName });
            File.Replace(tmp, record, null);
            foreach (var remove in cleanup) await System.Threading.Tasks.Task.Run(remove);
            yield return "已清理本次上传的本地资源版本";
        }
        yield return $"上传完成 {destination}/{name}";
        if (args.TryDownloadLink($"{relative}/{name}", out var link)) yield return $"客户端下载 {link}";
    }

    static string Build(PlayerBuilder args)
    {
        var target = EditorUserBuildSettings.activeBuildTarget;
        if (target != BuildTarget.Android && target != BuildTarget.StandaloneWindows64 &&
            target != BuildTarget.StandaloneWindows)
            throw new NotSupportedException($"当前平台 {target} 暂不支持客户端打包，请在 Unity 中选择 Android 或 Windows。");
        if (BuildPipeline.isBuildingPlayer || EditorApplication.isPlayingOrWillChangePlaymode ||
            EditorApplication.isCompiling || EditorApplication.isUpdating)
            throw new InvalidOperationException("请等待 Unity 回到空闲编辑状态再构建。");
        var group = BuildPipeline.GetBuildTargetGroup(target);
        if (!BuildPipeline.IsBuildTargetSupported(group, target))
            throw new InvalidOperationException($"构建机缺少 {target} 平台支持。");
        var scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
        if (scenes.Length == 0 || scenes.Any(path => AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null))
            throw new InvalidOperationException("构建场景为空或有场景丢失，请检查 Build Settings。");

        bool android = target == BuildTarget.Android;
        var namedTarget = NamedBuildTarget.FromBuildTargetGroup(group);
        var oldIdentifier = PlayerSettings.GetApplicationIdentifier(namedTarget);
        var identifier = args.applicationIdentifier?.Trim();
        bool changeIdentifier = !string.IsNullOrEmpty(identifier) && identifier != oldIdentifier;
        if (changeIdentifier && !System.Text.RegularExpressions.Regex.IsMatch(identifier,
                @"^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+$"))
            throw new ArgumentException("应用包名应为 com.company.game 格式，每段以字母开头，仅允许字母、数字和下划线。");
        var oldVersion = PlayerSettings.bundleVersion;
        int oldCode = PlayerSettings.Android.bundleVersionCode;
        var version = args.AppVersion();
        if (android && (args.androidVersionCode < 0 || args.androidVersionCode > 2100000000))
            throw new ArgumentException("Android 版本号应为正整数，0 表示沿用项目值。");
        if (args.playMode != ClientMode.HostPlayMode && args.playMode != ClientMode.OfflinePlayMode)
            throw new ArgumentException("客户端仅支持 HostPlayMode 或 OfflinePlayMode。");
        if (args.playMode == ClientMode.HostPlayMode)
        {
            ValidateUrl(args.downloadUrl);
            if (!string.IsNullOrWhiteSpace(args.fallBackResUrl)) ValidateUrl(args.fallBackResUrl);
        }
        using var packages = new BuiltinPackages();
        var raw = packages.Prepare(ResourcePackageName.Raw, args.rawMode, args.rawVersion);
        var res = packages.Prepare(ResourcePackageName.Res, args.resMode, args.resVersion);
        if (args.runtime == CodeRuntime.Assembly && args.rawMode == ResourceMode.Reuse)
            CheckRawBuild(packages.RawDirectory, raw, args.debug, false);
        var directory = Path.Combine(BuildRoot(target, version),
            DateTime.UtcNow.ToString(Timestamp, System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(directory);
        var product = PlayerSettings.productName.Trim();
        if (product.Length == 0 || product.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || product.Contains('\\'))
            throw new ArgumentException("请在 Player Settings 中设置可用作文件名的 Product Name。");
        var output = Path.Combine(directory, product + (android ? ".apk" : ".exe"));
        bool bundle = android && EditorUserBuildSettings.buildAppBundle;
        bool export = android && EditorUserBuildSettings.exportAsGoogleAndroidProject;
        try
        {
            if (bundle) EditorUserBuildSettings.buildAppBundle = false;
            if (export) EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
            if (changeIdentifier)
            {
                PlayerSettings.SetApplicationIdentifier(namedTarget, identifier);
                if (PlayerSettings.GetApplicationIdentifier(namedTarget) != identifier)
                    throw new InvalidOperationException($"Unity 未应用包名 {identifier}。");
            }
            PlayerSettings.bundleVersion = version;
            if (android && args.androidVersionCode > 0) PlayerSettings.Android.bundleVersionCode = args.androidVersionCode;
            using var init = new InitCopy();
            scenes[0] = init.Create(scenes[0], args);
            HotFixAssemblyExport.PreparePlayer(args.runtime, target, args.rawMode == ResourceMode.Rebuild);
            if (args.rawMode == ResourceMode.Rebuild)
            {
                raw = packages.Build(ResourcePackageName.Raw, raw);
                if (args.runtime == CodeRuntime.Assembly) CheckRawBuild(YooAssetPackageBuilder.GetPublishedDirectory(ResourcePackageName.Raw, raw), raw, args.debug, true);
            }
            if (args.resMode == ResourceMode.Rebuild) res = packages.Build(ResourcePackageName.Res, res);
            packages.Install();
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes, target = target, targetGroup = group,
                locationPathName = output, options = BuildOptions.None
            });
            if (report == null || report.summary.result != BuildResult.Succeeded || !File.Exists(output))
                throw new InvalidOperationException($"{target} 构建未成功，状态 {report?.summary.result}，错误数 {report?.summary.totalErrors}。请查看 Unity 构建日志。");
            var receipt = new System.Collections.Generic.List<string> { Path.GetFileName(output) };
            if (args.rawMode == ResourceMode.Rebuild) receipt.Add($"{ResourcePackageName.Raw}={raw}");
            if (args.resMode == ResourceMode.Rebuild) receipt.Add($"{ResourcePackageName.Res}={res}");
            File.WriteAllLines(directory + ".complete", receipt);
            return $"App {version} | DebugEnable={args.debug} | Raw {raw} | Res {res} | {output} ({report.summary.totalSize:N0} bytes)";
        }
        finally
        {
            PlayerSettings.bundleVersion = oldVersion;
            if (android) PlayerSettings.Android.bundleVersionCode = oldCode;
            if (export) EditorUserBuildSettings.exportAsGoogleAndroidProject = true;
            if (bundle) EditorUserBuildSettings.buildAppBundle = true;
            if (changeIdentifier) PlayerSettings.SetApplicationIdentifier(namedTarget, oldIdentifier);
        }
    }

    // Keep build provenance beside the version directory, outside the uploaded bundle files.
    static void CheckRawBuild(string dir, string version, bool debug, bool record)
    {

        string hash = File.ReadAllText(Path.Combine(dir,
            YooAssetConfiguration.GetPackageHashFileName(ResourcePackageName.Raw.ToString(), version))).Trim();
        string receipt = dir + ".player";
        string expected = $"{hash}|DebugEnable={debug}";
        if (record) File.WriteAllText(receipt, expected);
        else if (!File.Exists(receipt) || File.ReadAllText(receipt) != expected)
            throw new InvalidOperationException($"无法确认 Raw {version} 的热更代码与 DebugEnable={debug} 匹配，请重新构建 Raw。");
    }

    static void ValidateUrl(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            throw new ArgumentException("联机资源地址必须是完整的 HTTP 或 HTTPS 地址。");
    }

    sealed class InitCopy : IDisposable
    {
        string folder;
        public string Create(string source, PlayerBuilder args)
        {
            var id = AssetDatabase.CreateFolder("Assets", "PlayerInit_" + Guid.NewGuid().ToString("N"));
            folder = AssetDatabase.GUIDToAssetPath(id);
            if (string.IsNullOrEmpty(folder)) throw new IOException("无法创建构建场景临时目录");
            var path = folder + "/" + Path.GetFileName(source);
            if (!AssetDatabase.CopyAsset(source, path)) throw new IOException("无法复制启动场景");
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                var start = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<GameStart>(true)).Single();
                start.Debug = args.debug;
                start.Runtime = args.runtime;
                start.playMode = args.playMode == ClientMode.HostPlayMode ? EPlayMode.HostPlayMode : EPlayMode.OfflinePlayMode;
                start.resUrl = args.downloadUrl;
                start.fallBackResUrl = args.fallBackResUrl;
                if (PrefabUtility.IsPartOfPrefabInstance(start)) PrefabUtility.RecordPrefabInstancePropertyModifications(start);
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException("无法写入临时启动场景");
                return path;
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }
        public void Dispose()
        {
            if (!string.IsNullOrEmpty(folder)) AssetDatabase.DeleteAsset(folder);
        }
    }

    sealed class BuiltinPackages : IDisposable
    {
        readonly string staging = Path.GetFullPath("Library/PlayerBundles/" + Guid.NewGuid().ToString("N"));
        readonly System.Collections.Generic.Stack<Action> restore = new();

        public string RawDirectory { get; private set; }

        public string Prepare(ResourcePackageName package, ResourceMode mode, string version)
        {
            version = version?.Trim();
            switch (mode)
            {
                case ResourceMode.Empty:
                    return "未内置";
                case ResourceMode.Reuse:
                    string existing = YooAssetPackageBuilder.StagePublished(package, version, staging, out string source);
                    if (package == ResourcePackageName.Raw) RawDirectory = source;
                    return existing;
                case ResourceMode.Rebuild:
                    if (!string.IsNullOrEmpty(version) && !Version.TryParse(version, out _))
                        throw new ArgumentException($"无效的 {package} 版本 {version}");
                    return version;
                default:
                    throw new ArgumentOutOfRangeException(nameof(mode));
            }
        }

        public string Build(ResourcePackageName package, string version)
        {
            string result = YooAssetPackageBuilder.Build(package, version, builtinRoot: staging);
            string marker = Path.Combine(staging, package.ToString(), YooAssetConfiguration.GetPackageVersionFileName(package.ToString()));
            if (!File.Exists(marker) || File.ReadAllText(marker).Trim() != result)
                throw new InvalidDataException($"内置资源未正确生成：{package} {result}");
            return result;
        }

        public void Install()
        {
            var root = BundleBuilderHelper.GetStreamingAssetsRoot();
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(staging);
            foreach (var name in new[] { ResourcePackageName.Raw, ResourcePackageName.Res })
            {
                string src = Path.Combine(staging, name.ToString());
                string dest = Path.Combine(root, name.ToString());
                string backup = src + ".previous";
                if (Directory.Exists(dest))
                {
                    Directory.Move(dest, backup);
                    restore.Push(() => Directory.Move(backup, dest));
                }
                if (File.Exists(dest + ".meta"))
                {
                    File.Move(dest + ".meta", backup + ".meta");
                    restore.Push(() =>
                    {
                        if (File.Exists(dest + ".meta")) File.Move(dest + ".meta", src + ".meta");
                        File.Move(backup + ".meta", dest + ".meta");
                    });
                }
                if (!Directory.Exists(src)) continue;
                Directory.Move(src, dest);
                restore.Push(() => Directory.Move(dest, src));
            }
            AssetDatabase.Refresh();
        }

        public void Dispose()
        {
            bool changed = restore.Count > 0;
            while (restore.Count > 0) restore.Pop()();
            if (changed) AssetDatabase.Refresh();
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
        }
    }
}
