#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static BuildTransfer;

internal static class PlayerUpload
{
    internal static RSA OpenSigner(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        path = path.Trim();
        if (!Path.IsPathRooted(path))
        {
            path = Path.Combine(ReleaseNetwork.Root, path);
        }
        if (!File.Exists(path)) throw new FileNotFoundException("signingKey 指定的私钥文件不存在或不可访问。");
        var rsa = RSA.Create();
        try
        {
            rsa.FromXmlString(File.ReadAllText(path));
            // Reject a public-only key before any resource upload starts.
            rsa.SignData(Array.Empty<byte>(), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return rsa;
        }
        catch
        {
            rsa.Dispose();
            throw new InvalidDataException("signingKey 无法用于签名，请检查文件权限及 RSA XML 私钥格式。");
        }
    }

    static JObject Manifest(Stream input, string version, string entry, string zip, RSA rsa)
    {
        using var sha = SHA256.Create();
        var digest = BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
        input.Position = 0;
        var data = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new
            { Version = new Version(version).ToString(), Entry = entry, Zip = zip, Sha256 = digest }));
        var signature = rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return new JObject
        {
            ["Data"] = Convert.ToBase64String(data),
            ["Signature"] = Convert.ToBase64String(signature)
        };
    }

    internal static void PublishPlayer(DirectoryInfo build, string fileName, bool android, Func<Remote> connect,
        string version, RSA signer, TransferContext args, string directory, string origin, string platform, string name)
    {
        args.ReportProgress(null, "扫描客户端文件");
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
            files.RemoveAll(file =>
            {
                var top = file.Name.Split('/')[0];
                return top.EndsWith("_BackUpThisFolder_ButDontShipItWithYourGame", StringComparison.OrdinalIgnoreCase) ||
                    top.EndsWith("_BurstDebugInformation_DoNotShip", StringComparison.OrdinalIgnoreCase) ||
                    file.Name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase);
            });
            long total = files.Sum(file => file.Size), processed = 0;
            using (var zip = new ZipArchive(input, ZipArchiveMode.Create, true))
            {
                foreach (var file in files)
                {
                    using var source = File.OpenRead(file.LocalPath);
                    using var dest = zip.CreateEntry(file.Name, CompressionLevel.Fastest).Open();
                    Copy(source, dest, bytes => args.ReportProgress((processed + bytes) / (double)total, "压缩客户端"));
                    processed += file.Size;
                }
            }
            input.Position = 0;
        }
        args.ReportProgress(null, "连接上传服务器");
        using var remote = connect();
        remote.EnsureDirectory("cdn/updater");
        remote.EnsureDirectory(directory);
        var manifest = !android && signer != null ? Manifest(input, version, fileName, name, signer) : null;
        var size = input.Length;
        var label = $"上传 {name}";
        args.ReportProgress(0, label);
        remote.Publish(directory + "/" + name, input, bytes => args.ReportProgress((double)bytes / size, label));
        args.ReportProgress(null, "更新启动配置");
        BootstrapDocument.UpdateTest(remote, origin, main =>
        {
            if (manifest == null) return;
            var players = main["players"] ??= new JObject();
            var record = players[platform] ??= new JObject();
            record["Data"] = manifest["Data"];
            record["Signature"] = manifest["Signature"];
        });
    }
}
