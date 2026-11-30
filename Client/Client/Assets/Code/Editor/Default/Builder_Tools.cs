using Renci.SshNet;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.PackageManager;
using UnityEngine;
using YooAsset;
using YooAsset.Editor;

static class Builder_raw
{
    [RPCQuery("Builder_raw")]
    static Dictionary<string, string> query(RPCArgs args) => Builder_Tools.query(args);

    [RPCAttribute("Builder_raw", 1)]
    static Task GitOrSvnPull(RPCArgs args) => Builder_Tools.GitOrSvnPull(args);

    [RPCAttribute("Builder_raw", 3)]
    static void Build_Bundle(RPCArgs args) => Builder_Tools.Build_Bundle_raw(args);

    [RPCAttribute("Builder_raw", 4)]
    static IAsyncEnumerable<string> Up_Bundles(RPCArgs args) => Builder_Tools.Up_Bundles(args);
}
static class Builder_res
{
    [RPCQuery("Builder_res")]
    static Dictionary<string, string> query(RPCArgs args) => Builder_Tools.query(args);

    [RPCAttribute("Builder_res", 1)]
    static Task GitOrSvnPull(RPCArgs args) => Builder_Tools.GitOrSvnPull(args);

    [RPCAttribute("Builder_res", 3)]
    static void Build_Bundle(RPCArgs args) => Builder_Tools.Build_Bundle_res(args);

    [RPCAttribute("Builder_res", 4)]
    static IAsyncEnumerable<string> Up_Bundles(RPCArgs args) => Builder_Tools.Up_Bundles(args);
}
static class Builder_Tools
{
    public static Dictionary<string, string> query(RPCArgs args)
    {
        string packageName = args.GetValueOrDefault("PackageName");
        if (string.IsNullOrWhiteSpace(packageName))
            throw new ArgumentException("缺少 PackageName，请在 RPC 参数中填写资源包名。");
        GetBuildPackageVersion(packageName, out var version);
        return new Dictionary<string, string> { { "vs", version } };
    }


    // ============================================================
    // Git Pull（自动检测仓库和分支）
    // ============================================================
    const string CompilationCheckpoint = "Builder_Tools.CompilationCheckpoint";
    const string CompilationFailure = "Builder_Tools.CompilationFailure";

    public static async Task GitOrSvnPull(RPCArgs args)
    {
        // A restored invocation already reached this marker after the repository update.
        if (args.IsResuming && Guid.TryParseExact(args[CompilationCheckpoint], "N", out _))
        {
            string failure = SessionState.GetString(CompilationFailure + "." + args[CompilationCheckpoint], "");
            if (!string.IsNullOrEmpty(failure)) throw new InvalidOperationException(failure);
            UnityEngine.Debug.Log("源码已更新，程序集重载后继续构建。");
            return;
        }
        args.map.Remove(CompilationCheckpoint);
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
            args.map[CompilationCheckpoint] = token;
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
            args.map.Remove(CompilationCheckpoint);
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
    public static string Build_Bundle_raw(RPCArgs args)
    {
        var PackageName = args.GetValueOrDefault("PackageName");
        var vs = args.GetValueOrDefault("vs");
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
        GetBuildPackageVersion(PackageName,out var vsStr);
        buildParameters.PackageVersion = args.map["vs"] = ResolveVersion(vs, vsStr);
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

        cull_res(buildParameters.PackageName, buildParameters.PackageVersion);
        return buildParameters.PackageVersion;
    }
    public static string Build_Bundle_res(RPCArgs args)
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
        var PackageName = args.GetValueOrDefault("PackageName");
        var vs = args.GetValueOrDefault("vs");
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
        GetBuildPackageVersion(PackageName, out var vsStr);
        buildParameters.PackageVersion = args.map["vs"] = ResolveVersion(vs, vsStr);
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

        cull_res(buildParameters.PackageName, buildParameters.PackageVersion);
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
    public static async IAsyncEnumerable<string> Up_Bundles(RPCArgs args)
    {
        string outputRoot = BundleBuilderHelper.GetDefaultBuildOutputRoot();
        BuildTarget target = EditorUserBuildSettings.activeBuildTarget;
        string packageDir = Path.Combine(outputRoot, target.ToString(), args.GetValueOrDefault("PackageName"));

        if (!Directory.Exists(packageDir)) throw new DirectoryNotFoundException($"包目录不存在: {packageDir}");
        string version = args.GetValueOrDefault("vs");
        if (string.IsNullOrEmpty(version))
            version = Directory.GetDirectories(packageDir).Select(Path.GetFileName)
                .Where(name => Version.TryParse(name, out _)).OrderByDescending(name => new Version(name)).FirstOrDefault();
        if (version == null) throw new InvalidOperationException($"未找到版本目录: {packageDir}");
        string versionDir = Path.Combine(packageDir, ResolveVersion(version, null));
        if (!Directory.Exists(versionDir)) throw new DirectoryNotFoundException($"版本目录不存在: {versionDir}");
        var files = Directory.GetFiles(versionDir, "*", SearchOption.AllDirectories).ToList();
        if (files.Count == 0) throw new InvalidOperationException($"版本目录没有可上传文件: {versionDir}");

        string username = args.GetValueOrDefault("user");
        string password = args.GetValueOrDefault("pass");
        var uploadMethod = args.GetValueOrDefault("upmethod");
        string url = args.GetValueOrDefault("url");
        if (uploadMethod == "ftp")
        {
            UnityEngine.Debug.Log($"Up_Bundles: FTP 上传到 {url}");
            await foreach (var item in UploadViaFTP(url, username, password, files, versionDir))
                yield return item;
            yield return $"版本={version}";
        }
        else if (uploadMethod == "ssh")
        {
            UnityEngine.Debug.Log($"Up_Bundles: SSH 上传到 {url}");
            await foreach (var item in UploadViaSSH(url, username, password, args.GetValueOrDefault("sshKey"), files, args.GetValueOrDefault("path"), versionDir))
                yield return item;
            yield return $"版本={version}";
        }
        else
            throw new ArgumentException("上传方式必须为 ftp 或 ssh");
    }
    // 辅助：把字节数格式化成可读字符串
    static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.0} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024):0.0} MB";
        return $"{bytes / (1024.0 * 1024 * 1024):0.00} GB";
    }

    // ============================================================
    // FTP 上传
    // ============================================================
    private static async IAsyncEnumerable<string> UploadViaFTP(string url, string username, string password, List<string> files, string root)
    {
        if (string.IsNullOrEmpty(url))
            throw new ArgumentException("URL 不能为空", nameof(url));
        if (files == null || files.Count == 0)
        {
            UnityEngine.Debug.Log("FTP 文件列表为空，无需上传");
            yield return "FTP 文件列表为空，无需上传";
        }

        // 确保 url 以 '/' 结尾，方便拼接文件名
        string baseUrl = url.TrimEnd('/') + "/";

        // 局部函数：创建单级目录（已存在则跳过，失败抛出）
        void EnsureOneDir(string dirUrl)
        {
            try
            {
                FtpWebRequest mkdirReq = (FtpWebRequest)WebRequest.Create(dirUrl);
                mkdirReq.Method = WebRequestMethods.Ftp.MakeDirectory;
                mkdirReq.Credentials = new NetworkCredential(username, password);
                mkdirReq.UsePassive = true;
                mkdirReq.Timeout = 10000;            // 问题3：连接/响应超时
                mkdirReq.ReadWriteTimeout = 10000;   // 问题3：读写超时
                                                     // 服务器要求 FTPS 时启用：
                                                     // mkdirReq.EnableSsl = true;

                using (FtpWebResponse resp = (FtpWebResponse)mkdirReq.GetResponse()) { }
                UnityEngine.Debug.Log($"FTP 目录已创建: {dirUrl}");
            }
            catch (WebException ex)
            {
                // 问题2：把 Response 取出来用 using 释放，避免连接泄漏
                var ftpResp = ex.Response as FtpWebResponse;
                if (ftpResp == null)
                {
                    // 非 FTP 响应（DNS 失败、连接被拒等），必须抛出
                    throw;
                }

                using (ftpResp)
                {
                    // 550 = 目录已存在 或 无权限
                    if (ftpResp.StatusCode == FtpStatusCode.ActionNotTakenFileUnavailable)
                    {
                        UnityEngine.Debug.Log($"FTP 目录已存在或无权限，跳过: {dirUrl}，状态: {ftpResp.StatusDescription.Trim()}");
                    }
                    else
                    {
                        throw;
                    }
                }
            }
        }

        // 问题1：逐级创建，父目录必须先存在
        var uri = new Uri(baseUrl);
        string hostRoot = $"{uri.Scheme}://{uri.Host}:{uri.Port}";
        string[] segments = uri.AbsolutePath.Trim('/')
            .Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);

        string currentPath = hostRoot;
        foreach (var seg in segments)
        {
            currentPath += "/" + seg;
            EnsureOneDir(currentPath + "/");
        }

        // 上传前先算总大小（可选，用于显示总进度）
        long totalBytes = 0;
        for (int i = 0; i < files.Count; i++)
        {
            if (File.Exists(files[i]))
                totalBytes += new FileInfo(files[i]).Length;
        }
        long uploadedBytes = 0;

        // 上传每个文件
        for (int i = 0; i < files.Count; i++)
        {
            var localFile = files[i];
            if (!File.Exists(localFile))
            {
                throw new FileNotFoundException("待上传文件不存在", localFile);
            }

            string fileName = Path.GetRelativePath(root, localFile).Replace('\\', '/');
            var parts = fileName.Split('/');
            string remoteDir = baseUrl;
            foreach (string part in parts.Take(parts.Length - 1))
            {
                remoteDir += Uri.EscapeDataString(part) + "/";
                EnsureOneDir(remoteDir);
            }
            string ftpUrl = remoteDir + Uri.EscapeDataString(parts.Last());

            FtpWebRequest req = (FtpWebRequest)WebRequest.Create(ftpUrl);
            req.Method = WebRequestMethods.Ftp.UploadFile;
            req.Credentials = new NetworkCredential(username, password);
            req.UsePassive = true;
            req.UseBinary = true;
            req.Timeout = 10000;
            req.ReadWriteTimeout = 10000;

            using var input = File.OpenRead(localFile);
            long fileSize = input.Length;
            req.ContentLength = fileSize;

            using (Stream s = req.GetRequestStream())
                await input.CopyToAsync(s);

            using (FtpWebResponse resp = (FtpWebResponse)req.GetResponse())
            {
            }

            uploadedBytes += fileSize;

            // 显示：序号/总数 -> 文件名 (当前大小) [累计/总大小 百分比]
            yield return $"上传成功={i + 1}/{files.Count} ({FormatSize(fileSize)}) [{FormatSize(uploadedBytes)}/{FormatSize(totalBytes)} {(totalBytes > 0 ? uploadedBytes * 100.0 / totalBytes : 0):0}%] -> {fileName}";
        }
    }

    // ============================================================
    // SSH 上传（暂未实现）
    // ============================================================
    private static async IAsyncEnumerable<string> UploadViaSSH(string url, string username, string password, string privateKeyPath, List<string> files, string path, string root)
    {
        if (string.IsNullOrEmpty(url))
            throw new ArgumentException("URL 不能为空", nameof(url));
        if (string.IsNullOrEmpty(username))
            throw new ArgumentException("用户名不能为空", nameof(username));
        if (files == null || files.Count == 0)
        {
            UnityEngine.Debug.Log("文件列表为空，无需上传");
            yield return "文件列表为空，无需上传";
        }

        // 解析主机和端口（格式: "host" 或 "host:port"）
        string host = url;
        int port = 22;
        int colonIndex = url.IndexOf(':');
        if (colonIndex > 0 && int.TryParse(url.Substring(colonIndex + 1), out int parsedPort))
        {
            host = url.Substring(0, colonIndex);
            port = parsedPort;
        }

        // 构建连接信息
        ConnectionInfo connectionInfo;
        if (!string.IsNullOrEmpty(privateKeyPath) && File.Exists(privateKeyPath))
        {
            var privateKeyFile = new PrivateKeyFile(privateKeyPath);
            var authMethod = new PrivateKeyAuthenticationMethod(username, privateKeyFile);
            connectionInfo = new ConnectionInfo(host, port, username, authMethod);
            UnityEngine.Debug.Log($"使用私钥认证: {privateKeyPath}");
        }
        else if (!string.IsNullOrEmpty(password))
        {
            var authMethod = new PasswordAuthenticationMethod(username, password);
            connectionInfo = new ConnectionInfo(host, port, username, authMethod);
            UnityEngine.Debug.Log("使用密码认证");
        }
        else
        {
            throw new ArgumentException("必须提供密码或有效的私钥路径");
        }

        using (var client = new SftpClient(connectionInfo))
        {
            client.Connect();
            UnityEngine.Debug.Log($"已连接到 {host}:{port}");

            void CreateRemoteDirectory(SftpClient client, string path)
            {
                if (string.IsNullOrEmpty(path)) return;
                path = path.Replace('\\', '/');
                // 分割路径
                string[] parts = path.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                string currentPath = path.StartsWith("/") ? "/" : client.WorkingDirectory;
                foreach (string part in parts)
                {
                    currentPath = currentPath.TrimEnd('/') + "/" + part;
                    if (!client.Exists(currentPath))
                    {
                        client.CreateDirectory(currentPath);
                        UnityEngine.Debug.Log($"创建远程目录: {currentPath}");
                    }
                }
            }
            // 如果指定了远程目录，则切换（若目录不存在则创建）
            if (!string.IsNullOrEmpty(path))
            {
                CreateRemoteDirectory(client, path);
                client.ChangeDirectory(path);
                UnityEngine.Debug.Log($"切换到远程目录: {path}");
            }

            // 上传前算总大小（可选，用于显示总进度）
            long totalBytes = 0;
            for (int i = 0; i < files.Count; i++)
            {
                if (File.Exists(files[i]))
                    totalBytes += new FileInfo(files[i]).Length;
            }
            long uploadedBytes = 0;

            for (int i = 0; i < files.Count; i++)
            {
                string filePath = files[i];
                if (!File.Exists(filePath))
                    throw new FileNotFoundException("待上传文件不存在", filePath);

                string fileName = Path.GetRelativePath(root, filePath).Replace('\\', '/');
                int separator = fileName.LastIndexOf('/');
                if (separator >= 0) CreateRemoteDirectory(client, fileName.Substring(0, separator));
                long fileSize = new FileInfo(filePath).Length;   // 上传前读大小即可

                using (var fileStream = File.OpenRead(filePath))
                    await client.UploadFileAsync(fileStream, fileName);

                uploadedBytes += fileSize;

                yield return $"上传成功={i + 1}/{files.Count} ({FormatSize(fileSize)}) [{FormatSize(uploadedBytes)}/{FormatSize(totalBytes)} {(totalBytes > 0 ? uploadedBytes * 100.0 / totalBytes : 0):0}%] -> {fileName}";
            }

            if (client.IsConnected)
                client.Disconnect();
        }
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

    static bool GetBuildPackageVersion(string packageName, out string vs)
    {
        string dir = $"{BundleBuilderHelper.GetDefaultBuildOutputRoot()}/{EditorUserBuildSettings.activeBuildTarget}/{packageName}";

        if (Directory.Exists(dir))
        {
            var ds = Directory.GetDirectories(dir)
            .Select(t => new DirectoryInfo(t))
            .Where(t => Version.TryParse(t.Name, out _))
            .ToList();
            ds.Sort((x, y) =>
            {
                Version v1 = new Version(x.Name);
                Version v2 = new Version(y.Name);
                return v1.CompareTo(v2);
            });

            if (!Version.TryParse(ds.LastOrDefault()?.Name, out var ret))
            {
                vs = "1.0.0";
                return false;
            }
            vs = $"{ret.Major}.{ret.Minor}.{ret.Build + 1}";
            return true;
        }
        else
        {
            vs = "1.0.0";
            return false;
        }
    }

    // ============================================================
    // 清理旧版本
    // ============================================================
    static void cull_res(string packageName, string packageVersion)
    {
        string dir = $"{BundleBuilderHelper.GetDefaultBuildOutputRoot()}/{EditorUserBuildSettings.activeBuildTarget}/{packageName}";
        if (!Directory.Exists(dir)) return;

        var ds = Directory.GetDirectories(dir)
            .Select(t => new DirectoryInfo(t))
            .Where(t => Version.TryParse(t.Name, out _))
            .ToList();

        if (ds.Count == 0) return;

        ds.Sort((x, y) =>
        {
            Version v1 = new Version(x.Name);
            Version v2 = new Version(y.Name);
            return v1.CompareTo(v2);
        });

        var src = ds.Find(item => item.Name == packageVersion);
        if (src == null) return;

        var oldFiles = new Dictionary<string, FileInfo>();
        foreach (var previous in ds)
        {
            if (new Version(previous.Name) >= new Version(packageVersion)) break;
            foreach (var item in previous.GetFiles())
                oldFiles[item.Name] = item;
        }

        foreach (var item in src.GetFiles())
        {
            if (item.Name.EndsWith(".version"))
                continue;
            if (item.Name.EndsWith(".json") || item.Name.EndsWith(".xml") || item.Name.EndsWith(".report"))
                item.Delete();
            else if (oldFiles.TryGetValue(item.Name, out var previous) && SameContent(item, previous))
                item.Delete();
        }
    }

    static bool SameContent(FileInfo first, FileInfo second)
    {
        if (first.Length != second.Length) return false;
        using var hash = System.Security.Cryptography.SHA256.Create();
        using var a = first.OpenRead();
        using var b = second.OpenRead();
        return hash.ComputeHash(a).SequenceEqual(hash.ComputeHash(b));
    }
}
