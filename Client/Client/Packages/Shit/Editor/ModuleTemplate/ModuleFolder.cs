using System;
using System.Collections.Generic;
using System.Linq;

namespace Shit.Editor
{
    public enum ModuleFolder { Main, HotFix, Editor, Test, Resources, Core }

    public static class ModuleFolders
    {
        public const string Assets = "assets";
        public const string Runtime = "runtime";
        public const string Generated = "_Gen";
        public static readonly IReadOnlyList<ResourcePackageName> Packages =
            Array.AsReadOnly((ResourcePackageName[])Enum.GetValues(typeof(ResourcePackageName)));
        public static readonly IReadOnlyList<string> Paths = Array.AsReadOnly(
            Enum.GetValues(typeof(ModuleFolder)).Cast<ModuleFolder>().Select(RelativePath)
                .Concat(Packages.Select(RelativePath)).ToArray());

        public static string FolderName(this ResourcePackageName package) => package.ToString().ToLowerInvariant();
        public static string RelativePath(this ResourcePackageName package) => Assets + "/" + package.FolderName();
        public static string In(this ResourcePackageName package, string moduleDirectory) =>
            moduleDirectory + "/" + package.RelativePath();

        public static string FolderName(this ModuleFolder folder) =>
            folder == ModuleFolder.Resources ? folder.ToString() : folder.ToString().ToLowerInvariant();

        public static string RelativePath(this ModuleFolder folder)
        {
            switch (folder)
            {
                case ModuleFolder.Core:
                case ModuleFolder.Main:
                case ModuleFolder.HotFix:
                    return Runtime + "/" + folder.FolderName();
                case ModuleFolder.Editor:
                case ModuleFolder.Test:
                    return folder.FolderName();
                default:
                    return Assets + "/" + folder.FolderName();
            }
        }

        public static string In(this ModuleFolder folder, string moduleDirectory) =>
            moduleDirectory + "/" + folder.RelativePath();
    }
}
