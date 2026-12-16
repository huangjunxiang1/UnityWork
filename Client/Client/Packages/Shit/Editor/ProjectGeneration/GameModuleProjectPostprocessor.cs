using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Newtonsoft.Json.Linq;
using Shit.Editor;
using Shit.Editor.Templates;
using UnityEditor;
using UnityEditor.Compilation;

internal sealed class GameModuleProjectPostprocessor : AssetPostprocessor
{
    internal static string OnGeneratedCSProject(string path, string content)
    {
        if (path.EndsWith(".gen.csproj", StringComparison.OrdinalIgnoreCase)) return content;
        string projectName = Path.GetFileNameWithoutExtension(path);
        if (projectName == "Shit.Runtime")
        {
            // Keep the compiler inputs intact. GamePlay already shows the module tree.
            var project = XDocument.Parse(content, LoadOptions.PreserveWhitespace);
            var ns = project.Root.Name.Namespace;
            string core = "/" + ModuleFolder.Core.RelativePath() + "/";
            foreach (var item in project.Root.Elements(ns + "ItemGroup").Elements())
            {
                var include = (string)item.Attribute("Include");
                if (include != null && include.Replace('\\', '/').Contains(core))
                    item.SetElementValue(ns + "Visible", "false");
            }
            content = project.ToString(SaveOptions.DisableFormatting);
        }
        if (projectName == "Game.HotFix")
        {
            var folders = GameModuleCatalog.ManifestPaths().Where(path => File.Exists(path))
                .Select(manifest => Path.GetDirectoryName(manifest).Replace('\\', '/'));
            var indexedAssemblies = CompilationPipeline.GetAssemblies(AssembliesType.Editor)
                .Where(assembly => GamePlayProjectName.IsBrowseOnlyAssembly(assembly.name))
                .OrderBy(assembly => assembly.name, StringComparer.Ordinal).ToArray();
            var sources = indexedAssemblies.SelectMany(assembly => assembly.sourceFiles.Append(
                CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName(assembly.name)));
            content = ModuleProjectPostprocessor.IncludeModuleFolders(path, content, folders,
                sources.Prepend(GameModuleCatalog.GameRoot + "/_Gen/**/*"));
            content = IncludeDesignTimeSources(content, indexedAssemblies);
        }
        return GamePlayProjectName.OnGeneratedProject(path, content);
    }

    // The single GamePlay node needs one source symbol for both declarations and callers.
    // Normal builds still compile just the HotFix sources supplied by Unity.
    static string IncludeDesignTimeSources(string content, Assembly[] assemblies)
    {
        var project = XDocument.Parse(content, LoadOptions.PreserveWhitespace);
        var root = project.Root;
        var ns = root.Name.Namespace;
        const string designTime = "'$(DesignTimeBuild)' == 'true'";
        var defines = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var assembly in assemblies)
        {
            string asmdef = CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName(assembly.name);
            var versions = JObject.Parse(File.ReadAllText(asmdef))["versionDefines"] as JArray;
            if (versions != null)
                defines.UnionWith(versions.Select(entry => (string)entry["define"]).Intersect(assembly.defines));
        }
        root.Add(new XElement(ns + "PropertyGroup", new XAttribute("Condition", designTime),
            new XElement(ns + "DefineConstants", "$(DefineConstants);" + string.Join(";", defines))));

        // VS evaluates its project tree separately from the design-time compiler invocation.
        const string insideVs = "'$(BuildingInsideVisualStudio)' == 'true'";
        const string indexedSource = "_GamePlayIndexedSource";
        var sources = new XElement(ns + "ItemGroup", new XAttribute("Condition", designTime + " Or " + insideVs));
        var items = new XElement(ns + "ItemGroup", new XAttribute("Condition", designTime));
        var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Game.HotFix" };
        foreach (var assembly in assemblies)
        {
            references.Add(assembly.name);
            items.Add(new XElement(ns + "Reference", new XAttribute("Remove", assembly.name)));
            // Assembly-level attributes belong to their original binary. Keep that file browsable.
            string assemblyInfo = $"{GameModuleCatalog.GameRoot}/Assemblies/{assembly.name}/AssemblyInfo.cs";
            foreach (string file in assembly.sourceFiles.Select(path => path.Replace('\\', '/')).OrderBy(path => path, StringComparer.Ordinal))
                if (file != assemblyInfo)
                    sources.Add(new XElement(ns + indexedSource, new XAttribute("Include", file)));
        }
        sources.Add(new XElement(ns + "Compile", new XAttribute("Include", $"@({indexedSource})"), new XAttribute("Exclude", "@(Compile)")),
            new XElement(ns + "None", new XAttribute("Remove", "@(Compile)")));
        root.Add(sources);
        root.Add(new XElement(ns + "Target", new XAttribute("Name", "ExcludeIndexedSourcesFromHotFixBuild"),
            new XAttribute("BeforeTargets", "BeforeCompile;CoreCompile"),
            new XAttribute("Condition", insideVs + " And '$(DesignTimeBuild)' != 'true'"),
            new XElement(ns + "ItemGroup", new XElement(ns + "Compile", new XAttribute("Remove", $"@({indexedSource})")))));

        foreach (var item in root.Elements(ns + "ItemGroup").Elements())
        {
            string include = (string)item.Attribute("Include");
            if (include == null) continue;
            if (item.Name == ns + "Reference") references.Add(include.Split(',')[0]);
            if (item.Name == ns + "ProjectReference") references.Add(Path.GetFileNameWithoutExtension(include.Replace('\\', '/')));
        }
        foreach (var path in assemblies.SelectMany(assembly => assembly.allReferences).OrderBy(path => path, StringComparer.Ordinal))
        {
            string name = Path.GetFileNameWithoutExtension(path);
            if (references.Add(name))
                items.Add(new XElement(ns + "Reference", new XAttribute("Include", name),
                    new XElement(ns + "HintPath", path), new XElement(ns + "Private", "False")));
        }
        root.Add(items);
        return project.ToString(SaveOptions.DisableFormatting);
    }
}
