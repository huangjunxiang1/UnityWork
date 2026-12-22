using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using static BuildTransfer;

internal static class PlayerUpload
{
    internal static string PublishPlayer(DirectoryInfo build, string fileName, bool android, Func<Remote> connect)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName != Path.GetFileName(fileName) || fileName.Contains('\\'))
            throw new InvalidDataException($"构建记录中的文件名无效 {build.FullName}");
        var files = CollectFiles(build);
        var entry = files.FirstOrDefault(f => f.Name == fileName);
        if (entry == null || entry.Size == 0) throw new IOException($"客户端文件缺失或为空 {build.FullName}");
        using var input = android ? File.OpenRead(entry.LocalPath) :
            new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
        if (!android)
        {
            var dataFolder = Path.GetFileNameWithoutExtension(fileName) + "_Data";
            if (!files.Any(f => f.Name.StartsWith(dataFolder + "/", StringComparison.Ordinal)) ||
                !files.Any(f => f.Name == "UnityPlayer.dll"))
                throw new IOException($"Windows 客户端缺少 {dataFolder} 或 UnityPlayer.dll。");
            using (var zip = new ZipArchive(input, ZipArchiveMode.Create, true))
            {
                foreach (var file in files)
                {
                    var top = file.Name.Split('/')[0];
                    if (top.EndsWith("_BackUpThisFolder_ButDontShipItWithYourGame", StringComparison.OrdinalIgnoreCase) ||
                        top.EndsWith("_BurstDebugInformation_DoNotShip", StringComparison.OrdinalIgnoreCase) ||
                        file.Name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)) continue;
                    zip.CreateEntryFromFile(file.LocalPath, file.Name, CompressionLevel.Fastest);
                }
            }
            input.Position = 0;
        }
        using var remote = connect();
        remote.EnsureDirectory("");
        var name = android ? fileName : Path.ChangeExtension(fileName, ".zip");
        remote.Publish(name, input);
        return name;
    }
}
