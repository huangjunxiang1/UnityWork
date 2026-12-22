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
                if (File.Exists(Path.Combine(dir.FullName, "Repository.config")))
                    return dir.FullName;
            }
            return null;
        }

        static string RequireRoot(string start) =>
            FindRoot(start) ?? throw new FileNotFoundException("Repository.config not found above " + start);

        public static string Read(string start, string key) => ReadValue(RequireRoot(start), key);

        static string ReadValue(string root, string key)
        {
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
            string root = RequireRoot(start);
            string value = ReadValue(root, key);
            if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException("Empty path: " + key);
            return Path.GetFullPath(Path.Combine(root, value));
        }
    }
}
