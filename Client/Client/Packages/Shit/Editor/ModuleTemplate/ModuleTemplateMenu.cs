using System;
using System.IO;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.ProjectWindowCallback;
using UnityEngine;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Shit.Editor.Templates
{
    internal sealed class ModuleTemplateMenu : AssetCreationEndAction
    {
        private const string Menu = "Assets/创建或补全模组";

        [MenuItem(Menu, true)]
        private static bool CanCreate() => Selection.objects.Length == 1 &&
            PhysicalFolder(AssetDatabase.GetAssetPath(Selection.activeObject)) != null;

        [MenuItem(Menu, false, 20)]
        private static void Create()
        {
            string folder = AssetDatabase.GetAssetPath(Selection.activeObject);
            string physical = PhysicalFolder(folder);
            if (File.Exists(Path.Combine(physical, "module.json")) && !ModuleCreator.IsGroup(physical))
            {
                CreateInstance<ModuleTemplateMenu>().Action(default, folder, null);
                return;
            }
            ProjectWindowUtil.StartNameEditingIfProjectWindowExists(default(EntityId), CreateInstance<ModuleTemplateMenu>(),
                folder + "/NewModule", EditorGUIUtility.FindTexture("Folder Icon"), null);
        }

        private static string PhysicalFolder(string path)
        {
            if (!AssetDatabase.IsValidFolder(path))
                return null;
            if (path == "Assets" || path.StartsWith("Assets/", StringComparison.Ordinal))
                return Path.GetFullPath(path);
            var package = PackageInfo.FindForAssetPath(path);
            if (package == null || (package.source != PackageSource.Embedded && package.source != PackageSource.Local))
                return null;
            return Path.Combine(package.resolvedPath, path.Substring(package.assetPath.Length).TrimStart('/'));
        }

        public override void Action(EntityId id, string pathName, string resourceFile)
        {
            try
            {
                string path = pathName.Replace('\\', '/');
                string assetFolder = path.Substring(0, path.LastIndexOf('/'));
                string folder = PhysicalFolder(assetFolder);
                string script = ModuleCreator.Create(folder, Path.GetFileName(path));
                AssetDatabase.Refresh();
                var asset = AssetDatabase.LoadMainAssetAtPath(assetFolder + "/" + Path.GetRelativePath(folder, script).Replace('\\', '/'));
                ProjectWindowUtil.ShowCreatedAsset(asset);
            }
            catch (Exception error)
            {
                EditorUtility.DisplayDialog("创建或补全模组", error.Message, "确定");
            }
        }
    }
}
