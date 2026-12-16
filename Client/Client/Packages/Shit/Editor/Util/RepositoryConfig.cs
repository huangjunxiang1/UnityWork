using System;
using System.IO;

namespace Shit.Editor
{
    public static class RepositoryConfig
    {
        public static string FindRoot(string start)
        {
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                string git = Path.Combine(dir.FullName, ".git");
                if (Directory.Exists(git) || File.Exists(git) || Directory.Exists(Path.Combine(dir.FullName, ".svn")))
                    return dir.FullName;
            }
            return null;
        }

        public static string Read(string start, string key)
        {
            string root = FindRoot(start) ?? throw new DirectoryNotFoundException("Git/SVN root not found: " + start);
            string config = Path.Combine(root, "Repository.config");
            foreach (string line in File.ReadLines(config))
            {
                if (!line.StartsWith(key + "=", StringComparison.Ordinal)) continue;
                return line.Substring(key.Length + 1);
            }
            throw new InvalidDataException("Missing " + key + " in " + config);
        }

        public static string GetPath(string start, string key)
        {
            string value = Read(start, key);
            if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException("Empty path: " + key);
            string root = FindRoot(start);
            return Path.GetFullPath(Path.Combine(root, value));
        }
    }
}
