sealed record ProjectPathChoice(string FullPath, string ConfigPath);

sealed class UnityProjectCatalog(string projectBaseDirectory, CancellationToken stopping)
{
    readonly object gate = new();
    Task<ProjectPathChoice[]>? scan;

    public Task<ProjectPathChoice[]> Get(bool refresh)
    {
        lock (gate)
        {
            if (scan == null || scan.IsFaulted || scan.IsCanceled || (refresh && scan.IsCompleted))
                scan = Task.Run(() => Scan(stopping), stopping);
            return scan;
        }
    }

    static readonly StringComparer Paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    ProjectPathChoice[] Scan(CancellationToken token)
    {
        var roots = new List<string>();
        var omit = new HashSet<string>(Paths);
        if (OperatingSystem.IsWindows())
            omit.Add(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        else
            omit.UnionWith(["/proc", "/sys", "/dev", "/run", "/System", "/Volumes"]);

        foreach (var drive in DriveInfo.GetDrives())
        {
            var path = Path.TrimEndingDirectorySeparator(drive.RootDirectory.FullName);
            // Mounted filesystems are visited separately, including external volumes on macOS.
            omit.Add(path);
            try
            {
                if ((drive.DriveType is DriveType.Fixed or DriveType.Removable) && drive.IsReady &&
                    !(OperatingSystem.IsMacOS() && path.StartsWith("/System/", StringComparison.Ordinal)))
                    roots.Add(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        if (roots.Count == 0) throw new IOException("没有可扫描的本地磁盘。");
        return FindProjects(roots, omit, token).Select(path =>
        {
            var relative = Path.GetRelativePath(projectBaseDirectory, path);
            // Windows returns an absolute path for a project on another drive or share.
            var configPath = Path.IsPathFullyQualified(relative) ? path : relative.Replace(Path.DirectorySeparatorChar, '/');
            return new ProjectPathChoice(path, configPath);
        }).ToArray();
    }

    internal static bool IsProject(string root) => Directory.Exists(Path.Combine(root, "Assets")) &&
        File.Exists(Path.Combine(root, "ProjectSettings", "ProjectVersion.txt"));

    internal static string[] FindProjects(IEnumerable<string> roots, HashSet<string> omit, CancellationToken token)
    {
        var pending = new Stack<string>(roots);
        var projects = new SortedSet<string>(Paths);
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        while (pending.TryPop(out var path))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var children = Directory.GetDirectories(path, "*", options);
                var project = children.Any(child => Paths.Equals(Path.GetFileName(child), "Assets")) && IsProject(path);
                if (project) projects.Add(path);
                foreach (var child in children)
                {
                    var name = Path.GetFileName(child);
                    if (omit.Contains(child) || name is ".git" or ".svn" or "node_modules" or "$RECYCLE.BIN" or "System Volume Information") continue;
                    if (project && name is "Library" or "Temp" or "obj" or "Logs") continue;
                    pending.Push(child);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return projects.ToArray();
    }
}
