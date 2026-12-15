using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using UnityEditor;
using UnityEngine;

internal sealed class GamePlayProjectName : AssetPostprocessor
{
    const string UnityProject = "Game.HotFix.csproj";
    const string IdeProject = "GamePlay.csproj";
    // Unity can reload the editor domain between regenerating a hidden project and the next update.
    const string PendingSync = "UnityWork.GamePlay.PendingProjectSync";
    const int HiddenProject = 1, HotFixProject = 2;
    static bool syncing;

    internal static bool IsBrowseOnlyAssembly(string name) => name is "Game.Main" or "Game.Editor" or "Game.Test";

    static bool IsBrowseOnlyProject(string path) =>
        Path.GetExtension(path) == ".csproj" && IsBrowseOnlyAssembly(Path.ChangeExtension(path, null));

    internal static string OnGeneratedProject(string path, string content)
    {
        var name = Path.GetFileName(path);
        if (!syncing && (name == UnityProject || IsBrowseOnlyProject(name)))
        {
            int projects = SessionState.GetInt(PendingSync, 0);
            SessionState.SetInt(PendingSync, projects | (name == UnityProject ? HotFixProject : HiddenProject));
            ScheduleMergedProjectSync();
        }
        content = UpdateProjectReferences(content);
        if (name != UnityProject) return content;

        string destination = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), IdeProject);
        // The IDE may read the project as soon as SyncAll returns, even while Unity is in the background.
        string previous = ReadIdeProject(destination);
        if (!string.Equals(previous, content, StringComparison.Ordinal))
            File.WriteAllText(destination, content);
        EditorApplication.update -= FinishRename;
        EditorApplication.update += FinishRename;
        return content;
    }

    // A partial IDE sync can regenerate only the owning assembly after a script is added or moved.
    // A full pass already regenerated HotFix, regardless of the order of the project callbacks.
    static void ScheduleMergedProjectSync()
    {
        EditorApplication.update -= SyncMergedProject;
        EditorApplication.update += SyncMergedProject;
    }

    static void SyncMergedProject()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        EditorApplication.update -= SyncMergedProject;
        int projects = SessionState.GetInt(PendingSync, 0);
        SessionState.EraseInt(PendingSync);
        if (projects != HiddenProject || !File.Exists(Path.Combine(Path.GetDirectoryName(Application.dataPath), IdeProject))) return;
        syncing = true;
        try { Unity.CodeEditor.CodeEditor.CurrentEditor.SyncAll(); }
        finally { syncing = false; }
    }

    static string UpdateProjectReferences(string content)
    {
        if (!content.Contains("<ProjectReference ")) return content;
        var project = XDocument.Parse(content, LoadOptions.PreserveWhitespace);
        var ns = project.Root.Name.Namespace;
        bool changed = false;
        foreach (var reference in project.Descendants(ns + "ProjectReference").ToArray())
        {
            string include = (string)reference.Attribute("Include");
            if (IsBrowseOnlyProject(include))
            {
                // These projects are outside the IDE solution. Unity supplies their compiled assemblies.
                string assembly = Path.GetFileNameWithoutExtension(include);
                reference.Name = ns + "Reference";
                reference.SetAttributeValue("Include", assembly);
                reference.Elements(ns + "Project").Remove();
                reference.Elements(ns + "Name").Remove();
                reference.Add(new XElement(ns + "HintPath", $"Library/ScriptAssemblies/{assembly}.dll"),
                    new XElement(ns + "Private", "False"));
                changed = true;
            }
            else if (include == UnityProject)
            {
                reference.SetAttributeValue("Include", IdeProject);
                var name = reference.Element(ns + "Name");
                if (name != null) name.Value = Path.GetFileNameWithoutExtension(IdeProject);
                changed = true;
            }
        }
        return changed ? project.ToString(SaveOptions.DisableFormatting) : content;
    }

    internal static string OnGeneratedSlnSolution(string path, string content)
    {
        if (content.Contains("Game.HotFix.gen.csproj")) return content;
        if (Path.GetExtension(path).Equals(".slnx", StringComparison.OrdinalIgnoreCase))
        {
            var solution = XDocument.Parse(content);
            foreach (var project in solution.Descendants("Project").ToArray())
            {
                string name = (string)project.Attribute("Path");
                if (IsBrowseOnlyProject(name)) project.Remove();
                else if (name == UnityProject) project.SetAttributeValue("Path", IdeProject);
            }
            return solution + Environment.NewLine;
        }

        // A classic .sln also lists project GUIDs in its configurations and dependencies.
        var hiddenIds = new List<string>();
        const string projectBlock =
            @"^Project\([^\r\n]+\) = ""[^""]+"", ""(?<path>[^""\r\n]+\.csproj)"", ""(?<id>\{[\da-f-]+\})""[^\r\n]*\r?\n[\s\S]*?^EndProject[ \t]*(?:\r?\n|$)";
        content = Regex.Replace(content, projectBlock, match =>
        {
            if (!IsBrowseOnlyProject(match.Groups["path"].Value)) return match.Value;
            hiddenIds.Add(match.Groups["id"].Value);
            return "";
        }, RegexOptions.Multiline | RegexOptions.IgnoreCase);
        foreach (string id in hiddenIds)
            content = Regex.Replace(content, @"^[^\r\n]*" + Regex.Escape(id) + @"[^\r\n]*(?:\r?\n|$)",
                "", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        return content.Replace("\"Game.HotFix\", \"" + UnityProject + "\"", "\"GamePlay\", \"" + IdeProject + "\"");
    }

    static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom, bool didDomainReload)
    {
        // A script reload can discard a pending editor update.
        if (didDomainReload)
        {
            FinishRename();
            if (SessionState.GetInt(PendingSync, 0) != 0) ScheduleMergedProjectSync();
        }
    }

    static void FinishRename()
    {
        EditorApplication.update -= FinishRename;
        // Both IDE generators write the original filename after the project callbacks.
        // Use their final output, including changes made by other postprocessors.
        string root = Path.GetDirectoryName(Application.dataPath);
        string source = Path.Combine(root, UnityProject);
        string destination = Path.Combine(root, IdeProject);
        if (!File.Exists(source) || !File.Exists(destination)) return;
        string previous = ReadIdeProject(destination);
        if (previous.Contains("<GamePlayViewOnly>true</GamePlayViewOnly>")) return;
        if (string.Equals(File.ReadAllText(source), previous, StringComparison.Ordinal))
            File.Delete(source);
        else
            File.Replace(source, destination, null);
    }

    static string ReadIdeProject(string path)
    {
        if (!File.Exists(path)) return null;
        string content = File.ReadAllText(path);
        if (!content.Contains("<AssemblyName>Game.HotFix</AssemblyName>"))
            throw new InvalidDataException($"工程名已被其他程序集使用：{path}");
        return content;
    }
}
