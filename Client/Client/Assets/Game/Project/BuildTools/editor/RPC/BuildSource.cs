using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

internal static class BuildSource
{
    public static async Task GitOrSvnPull(RPCArgs args)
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

            psi.Arguments += " --progress";
            args.ReportProgress(null, "拉取 Git 更新");
            await RunUpdate(psi, "git pull", args);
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
            args.ReportProgress(null, "更新 SVN 工作副本");
            await RunUpdate(psi, "svn update", null);
        }
    }

    static async Task<string> ReadGitProgress(StreamReader reader, RPCArgs args)
    {
        var errors = new System.Text.StringBuilder();
        var pattern = new System.Text.RegularExpressions.Regex(@"(?:^|: )([^:]+):\s*(\d{1,3})%");
        string line;
        while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
        {
            var match = pattern.Match(line);
            if (!match.Success) { errors.AppendLine(line); continue; }
            var stage = match.Groups[1].Value.Trim() switch
            {
                "Receiving objects" => "接收对象",
                "Resolving deltas" => "解析差异",
                "Counting objects" => "统计对象",
                "Compressing objects" => "压缩对象",
                "Updating files" => "更新文件",
                _ => "同步仓库"
            };
            args.ReportProgress(int.Parse(match.Groups[2].Value) / 100d, "Git · " + stage);
        }
        return errors.ToString();
    }

    static async Task RunUpdate(ProcessStartInfo startInfo, string operation, RPCArgs git)
    {
        startInfo.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
        startInfo.EnvironmentVariables["GCM_INTERACTIVE"] = "Never";
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException($"无法启动 {operation}");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = git == null ? process.StandardError.ReadToEndAsync() : ReadGitProgress(process.StandardError, git);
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
}
