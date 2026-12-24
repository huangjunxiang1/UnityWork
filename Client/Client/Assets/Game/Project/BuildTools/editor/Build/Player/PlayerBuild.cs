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
public sealed class PlayerBuilder : BuildArgs
{
    static readonly GameMode[] Channels = (GameMode[])Enum.GetValues(typeof(GameMode));

    static GameMode?[] Variants(bool android, GameMode mode)
    {
        if (!android) return new GameMode?[] { null };
        var selected = Channels.Where(channel => mode.HasFlag(channel)).ToArray();
        if (selected.Length == 0 || selected.Aggregate((a, b) => a | b) != mode)
            throw new ArgumentException("请选择至少一个有效的 APK 环境。");
        return Array.ConvertAll(selected, item => (GameMode?)item);
    }

    static string ApkName(string stem, GameMode channel) => $"{stem}_{channel.ToString().ToLowerInvariant()}.apk";

    public enum ClientMode
    {
        OfflinePlayMode,
        HostPlayMode
    }

    public string fallBackResUrl = "";
    public string signingKey = "";
    public string applicationIdentifier = "";
    public string appVersion = "";
    public int androidVersionCode;
    [BuildFlags] public GameMode mode = GameMode.Test | GameMode.Publish;
    public CodeRuntime runtime = CodeRuntime.Native;

    public ClientMode playMode = ClientMode.HostPlayMode;

    public string rawVersion = "";
    public string resVersion = "";

    sealed class PlayerQueryResult
    {
        public string playerDirectory;
        public bool android;
        public string[] channels;
    }

    internal override System.Threading.Tasks.Task<object> Query()
    {
        var target = EditorUserBuildSettings.activeBuildTarget;
        bool android = target == BuildTarget.Android;
        return System.Threading.Tasks.Task.FromResult<object>(new PlayerQueryResult {
            playerDirectory = PlayerDirectory(target), android = android,
            channels = Variants(android, mode).Select(c => c.ToString().ToLowerInvariant()).ToArray()
        });
    }
    const string Backup = "Library/BuildHost/PlayerDefines.txt";
    static NamedBuildTarget CurrentTarget => NamedBuildTarget.FromBuildTargetGroup(
        BuildPipeline.GetBuildTargetGroup(EditorUserBuildSettings.activeBuildTarget));

    internal override void Prepare()
    {
        ReportProgress(null, "检查构建平台和编译宏");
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
            if (!original.Split(';').Contains(debug)) return;
            RestoreDefines();
            throw new InvalidOperationException("已恢复上次中断的构建宏，请等待编译完成后重试。");
        }
        if (!original.Split(';').Contains(SSetting.CoreSetting.DebugEnableString)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Backup));
        File.WriteAllLines(Backup, new[] { target.TargetName, original });
        try
        {
            AppSettingEditor.SetDebug(target, false);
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

    internal override async System.Threading.Tasks.Task<object> Build()
    {
        try
        {
            if (SSetting.CoreSetting.Debug ||
                PlayerSettings.GetScriptingDefineSymbols(CurrentTarget).Split(';').Contains(SSetting.CoreSetting.DebugEnableString))
                throw new InvalidOperationException("准备构建后全局 DebugEnable 仍未关闭，测试 APK 会独立启用该宏。");
            return await Build(this);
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

    const string Timestamp = "yyyyMMdd-HHmmss";

    static string PlayerDirectory(BuildTarget target) => $"cdn/player/{target}";

    static string BuildRoot(BuildTarget target, string version) =>
        Path.GetFullPath(Path.Combine("Builds", target.ToString(), version));

    static async System.Threading.Tasks.Task<object> Build(PlayerBuilder args)
    {
        args.ReportProgress(null, "准备客户端构建");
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
        var variants = Variants(android, args.mode);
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
        if (args.playMode == ClientMode.OfflinePlayMode &&
            (string.IsNullOrWhiteSpace(args.rawVersion) || string.IsNullOrWhiteSpace(args.resVersion)))
            throw new ArgumentException("离线模式需要同时填写 rawVersion 和 resVersion，空包请使用 HostPlayMode。");
        await packages.Download(args, ResourcePackageName.Raw, args.rawVersion);
        await packages.Download(args, ResourcePackageName.Res, args.resVersion);
        var directory = Path.Combine(BuildRoot(target, version),
            args.BatchTime.ToString(Timestamp, System.Globalization.CultureInfo.InvariantCulture));
        if (Directory.Exists(directory) || File.Exists(directory + ".complete"))
            throw new IOException($"该批次的构建目录已存在，请重新发起任务：{directory}");
        Directory.CreateDirectory(directory);
        var product = PlayerSettings.productName.Trim();
        if (product.Length == 0 || product.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || product.Contains('\\'))
            throw new ArgumentException("请在 Player Settings 中设置可用作文件名的 Product Name。");
        var fileName = android ? product : product + ".exe";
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
            args.ReportProgress(null, "准备程序集");
            HotFixAssemblyExport.PreparePlayer(args.runtime, target);
            args.ReportProgress(null, "安装内置资源");
            packages.Install();
            foreach (var channel in variants) BuildVariant(channel);
            var receipt = new System.Collections.Generic.List<string> { fileName };
            if (android) receipt.Add(string.Join(",", variants.Select(channel => channel.ToString())));
            File.WriteAllLines(directory + ".complete", receipt);
            return new {
                artifact = "player", directory, version, android, fileName,
                channels = receipt.Skip(1).SelectMany(line => line.Split(',')).ToArray(),
                platform = target.ToString(), destination = PlayerDirectory(target), origin = AssetPackages.TestOrigin
            };

            void BuildVariant(GameMode? channel)
            {
                var path = Path.Combine(directory, android ? ApkName(product, channel.Value) : fileName);
                bool debug = channel == GameMode.Test;
                using var init = new InitCopy();
                var inputs = scenes.ToArray();
                inputs[0] = init.Create(scenes[0], args, channel);
                var label = android ? $"Android {channel}" : target.ToString();
                args.ReportProgress(null, $"Unity 正在构建 {label}");
                var report = CoreClrHotFixFilter.Build(new BuildPlayerOptions
                {
                    scenes = inputs, target = target, targetGroup = group,
                    extraScriptingDefines = debug ? new[] { SSetting.CoreSetting.DebugEnableString } : Array.Empty<string>(),
                    locationPathName = path, options = BuildOptions.None
                }, args.runtime);
                if (report == null || report.summary.result != BuildResult.Succeeded || !File.Exists(path))
                    throw new InvalidOperationException($"{label} 构建未成功，状态 {report?.summary.result}，错误数 {report?.summary.totalErrors}。请查看 Unity 构建日志。");
                if (args.runtime == CodeRuntime.Assembly && HotFixAssemblyExport.IsCoreClr(target) &&
                    report.GetFiles().Any(file => Path.GetFileName(file.path) == HotFixAssemblyExport.Dll))
                    throw new InvalidDataException("CoreCLR 热更程序集仍在主包中，已停止发布。");
            }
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

    static void ValidateUrl(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            throw new ArgumentException("联机资源地址必须是完整的 HTTP 或 HTTPS 地址。");
    }

    sealed class InitCopy : IDisposable
    {
        string folder;
        public string Create(string source, PlayerBuilder args, GameMode? channel)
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
                start.Mode = channel ?? GameMode.Publish;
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

        static readonly System.Net.Http.HttpClient Client = new();

        public async System.Threading.Tasks.Task Download(PlayerBuilder args, ResourcePackageName package, string version)
        {
            if (string.IsNullOrWhiteSpace(version)) return;
            version = version.Trim();
            var directory = AssetPackages.PackageDirectory(package);
            await YooAssetPackageBuilder.StagePublished(package, version, staging, async (file, path) =>
            {
                if (!args.TryDownloadLink($"{directory}/{file}", out var url))
                    throw new ArgumentException("内置资源需要有效的 downloadUrl。");
                args.ReportProgress(null, $"下载 {package} {version} / {file}");
                try
                {
                    using var response = await Client.GetAsync(url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();
                    using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
                    await response.Content.CopyToAsync(output).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    throw new IOException($"下载 {package} {version} 失败：{url}，{ex.Message}", ex);
                }
            });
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
