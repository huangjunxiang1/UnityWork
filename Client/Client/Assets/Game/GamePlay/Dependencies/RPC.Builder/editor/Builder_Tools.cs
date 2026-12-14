using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;


public sealed class Builder : BuilderArgs
{
    [RPCQuery]
    static BuilderQueryResult query(Builder args) => new BuilderQueryResult { vs = YooAssetPackageBuilder.LatestPublishedVersion(args.PackageName) ?? "" };

    [RPC(1)]
    static Task GitOrSvnPull(Builder args) => Builder_Tools.GitOrSvnPull();

    [RPC(3)]
    static void Build_Bundle(Builder args) => Builder_Tools.Build_Bundle(args, args.PackageName);

    [RPC(4)]
    static IAsyncEnumerable<string> Up_Bundles(Builder args) => Builder_Tools.Up_Bundles(args, args.PackageName);
}

static class Builder_Tools
{

    // ============================================================
    // Git Pull（自动检测仓库和分支）
    // ============================================================
    public static async Task GitOrSvnPull()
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

    public static void Build_Bundle(BuilderArgs args, ResourcePackageName package)
    {
        args.vs = YooAssetPackageBuilder.Build(package, args.vs, PrepareFonts);
    }

    static void PrepareFonts()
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
    }

    public static async IAsyncEnumerable<string> Up_Bundles(BuilderArgs args, ResourcePackageName package)
    {
        string versionDir = YooAssetPackageBuilder.GetPublishedDirectory(package, args.vs);
        int lanes = args.uploadConcurrency;
        if (lanes < 1 || lanes > 16) throw new ArgumentOutOfRangeException(nameof(args.uploadConcurrency), "并发数必须为 1 到 16");
        string directory = (args.path ?? "").TrimEnd('/');
        directory += "/" + package;
        if (package != ResourcePackageName.Raw)
            directory += "/" + EditorUserBuildSettings.activeBuildTarget;
        if (string.IsNullOrEmpty(args.path)) directory = directory.TrimStart('/');
        var connect = BundleUpload.ConnectionFactory(args.upmethod, args.url,
            args.user, args.pass, args.sshKey,
            directory, lanes);
        await foreach (var message in BundleUpload.Run(versionDir, lanes, connect))
            yield return message;
        yield return $"版本={Path.GetFileName(versionDir)}";
    }
}
