using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace Shit.Editor
{
    [InitializeOnLoad]
    internal static class GamePlayEntryPoint
    {
        const string Entry = "Main.EntryPoint.csproj";
        const string PendingFile = "UnityWork.GamePlay.OpenFile";
        const string TargetFile = "Editor/ProjectGeneration/GamePlay.targets";
        static readonly string Targets;
        static readonly string Root = Path.GetDirectoryName(Application.dataPath);
        static readonly SynchronizationContext Context = SynchronizationContext.Current;
        static readonly FileSystemWatcher Watcher;
        static int pending;

        static GamePlayEntryPoint()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(GamePlayEntryPoint).Assembly);
            if (package == null) return;
            Targets = Path.GetRelativePath(Root, Path.Combine(package.resolvedPath, TargetFile)).Replace('\\', '/');
            if (!File.Exists(Path.Combine(Root, Targets)) ||
                (!File.Exists(Path.Combine(Root, Entry)) && !Directory.Exists(Path.Combine(Root, "Library/MSBuild"))))
                return;

            Watcher = new FileSystemWatcher(Root, Entry);
            Watcher.Created += Changed;
            Watcher.Changed += Changed;
            Watcher.Renamed += Changed;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.quitting += Stop;
            Watcher.EnableRaisingEvents = true;
            EditorApplication.delayCall += Check;
#if UNITY_7000_0_OR_NEWER
            if (SessionState.GetString(PendingFile, "") != "")
                EditorApplication.update += ResumeOpen;
#endif
        }

#if UNITY_7000_0_OR_NEWER
        static readonly string Solution = Path.Combine(Root, Path.GetFileName(Root) + ".slnx");

        static bool HasBuildFiles() => File.Exists(Path.Combine(Root, Entry)) &&
            File.Exists(Path.Combine(Root, "global.json")) && File.Exists(Path.Combine(Root, "NuGet.config"));

        static bool Ready()
        {
            if (!File.Exists(Solution) || !File.Exists(Path.Combine(Root, "GamePlay.csproj")) || !HasBuildFiles())
                return false;
            try { return File.ReadAllText(Solution).Contains("GamePlay.csproj"); }
            catch (IOException) { return false; }
        }

        // The MSBuild VS integration opens the solution directly, even if it was deleted.
        [UnityEditor.Callbacks.OnOpenAsset(-100)]
        static bool RecoverBeforeOpen(EntityId id, int line, int column)
        {
            string path = AssetDatabase.GetAssetPath(id);
            if (Watcher == null || !string.Equals(Path.GetExtension(path), ".cs", StringComparison.OrdinalIgnoreCase) ||
                Ready() || !Directory.Exists(Path.Combine(Root, "Library/MSBuild"))) return false;

            if (!HasBuildFiles())
            {
                // Unity 7's incremental compilation can skip SDK setup after manual deletion.
                const string type = "UnityEditor.Scripting.ScriptCompilation.MsBuild.UnityEditorMSBuildPropsTargetsGeneration";
                var setup = typeof(EditorApplication).Assembly.GetType(type)?.GetMethod("UpdateEssentialPropsOnly",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
                    null, new[] { typeof(BuildTarget) }, null);
                if (setup != null)
                {
                    // Missing files have an older timestamp than Unity's cached stamp.
                    // Give the generator fresh, valid documents without replacing user settings.
                    try
                    {
                        SeedMissing("global.json", "{}");
                        SeedMissing("NuGet.config", "<configuration />");
                        setup.Invoke(null, new object[] { EditorUserBuildSettings.activeBuildTarget });
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"无法恢复 Unity MSBuild 配置：{e.GetBaseException().Message}");
                        return true;
                    }
                }
            }
            bool waiting = SessionState.GetString(PendingFile, "") != "";
            SessionState.SetString(PendingFile, Path.GetFullPath(path));
            SessionState.SetInt(PendingFile + ".line", line);
            SessionState.SetInt(PendingFile + ".column", column);
            if (!waiting)
            {
                SessionState.SetFloat(PendingFile + ".deadline", (float)EditorApplication.timeSinceStartup + 180);
                EditorApplication.update += ResumeOpen;
                Check();
                if (!StartSolutionGeneration()) CompilationPipeline.RequestScriptCompilation();
            }
            return true;
        }

        static void SeedMissing(string name, string content)
        {
            string path = Path.Combine(Root, name);
            if (File.Exists(path)) return;
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            using var writer = new StreamWriter(stream);
            writer.Write(content);
        }

        static System.Diagnostics.Process generation;

        static bool StartSolutionGeneration()
        {
            string dotnet = Path.Combine(EditorApplication.applicationContentsPath, "DotNetSdk",
                Application.platform == RuntimePlatform.WindowsEditor ? "dotnet.exe" : "dotnet");
            if (!File.Exists(dotnet) || !HasBuildFiles()) return false;
            try
            {
                generation = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = dotnet,
                    Arguments = $"msbuild {Entry} -t:GenerateUnitySolution -nologo -v:q",
                    WorkingDirectory = Root,
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                return generation != null;
            }
            catch (System.ComponentModel.Win32Exception) { return false; }
        }

        static void ResumeOpen()
        {
            if (generation != null)
            {
                if (!generation.HasExited && EditorApplication.timeSinceStartup < SessionState.GetFloat(PendingFile + ".deadline", 0)) return;
                generation.Dispose();
                generation = null;
                if (!Ready()) CompilationPipeline.RequestScriptCompilation();
            }
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            bool ready = Ready();
            if (!ready && EditorApplication.timeSinceStartup < SessionState.GetFloat(PendingFile + ".deadline", 0)) return;

            EditorApplication.update -= ResumeOpen;
            string file = SessionState.GetString(PendingFile, "");
            int line = SessionState.GetInt(PendingFile + ".line", -1);
            int column = SessionState.GetInt(PendingFile + ".column", -1);
            SessionState.EraseString(PendingFile);
            SessionState.EraseInt(PendingFile + ".line");
            SessionState.EraseInt(PendingFile + ".column");
            SessionState.EraseFloat(PendingFile + ".deadline");
            if (!ready)
            {
                Debug.LogError($"工程恢复超时，请检查 Unity 编译日志。未打开 {file}");
                return;
            }
            if (!Unity.CodeEditor.CodeEditor.CurrentEditor.OpenProject(file, line, column))
                Debug.LogWarning($"工程已恢复，外部编辑器未能打开 {file}");
        }
#endif

        static void Stop()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= Stop;
            EditorApplication.quitting -= Stop;
            EditorApplication.delayCall -= Check;
            Watcher.Dispose();
        }

        static void Changed(object sender, FileSystemEventArgs args)
        {
            if (Interlocked.Exchange(ref pending, 1) == 0)
                Context.Post(_ => { Interlocked.Exchange(ref pending, 0); EditorApplication.delayCall += Check; }, null);
        }

        static void Check()
        {
            string path = Path.Combine(Root, Entry);
            if (!File.Exists(path)) return;
            try
            {
                string original = File.ReadAllText(path);
                string updated = AddImport(original);
                if (original == updated || File.ReadAllText(path) != original) return;
                File.WriteAllText(path, updated);
                // The first solution may already have been generated before Shit.Editor loaded.
                if (SessionState.GetString(PendingFile, "") == "")
                    CompilationPipeline.RequestScriptCompilation();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is XmlException)
            {
                Debug.LogWarning($"GamePlay 工程入口更新失败：{e.Message}");
            }
        }

        internal static string AddImport(string content)
        {
            var project = XDocument.Parse(content, LoadOptions.PreserveWhitespace).Root;
            if (Targets == null || (string)project.Attribute("Sdk") != "Unity.EntryPoint.Sdk") return content;
            var existing = project.Elements("Import").Where(item =>
                ((string)item.Attribute("Project"))?.Replace('\\', '/').EndsWith("/" + TargetFile, StringComparison.OrdinalIgnoreCase) == true).ToList();
            if (existing.Count > 0)
            {
                if (existing.Count == 1 && (string)existing[0].Attribute("Project") == Targets) return content;
                existing[0].SetAttributeValue("Project", Targets);
                foreach (var duplicate in existing.Skip(1)) duplicate.Remove();
                return project.Document.ToString(SaveOptions.DisableFormatting);
            }

            string newline = content.Contains("\r\n") ? "\r\n" : "\n";
            var import = new XElement("Import", new XAttribute("Project", Targets));
            int end = content.LastIndexOf("</Project>", StringComparison.Ordinal);
            if (end >= 0) return content.Insert(end, "    " + import + newline);
            project.Add(import);
            return project.Document.ToString(SaveOptions.DisableFormatting);
        }
    }
}
