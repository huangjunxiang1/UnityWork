using System;
using System.IO;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.ProjectWindowCallback;
using UnityEngine;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

#if !UNITY_7000_0_OR_NEWER
using AssetCreationEndAction = UnityEditor.ProjectWindowCallback.EndNameEditAction;
using EntityId = System.Int32;
#endif

namespace Shit.Editor.Templates
{
    internal sealed class ModuleTemplateMenu : AssetCreationEndAction
    {
        private const string Menu = "Assets/创建模组";

        [MenuItem(Menu, true)]
        private static bool CanCreate() => Selection.objects.Length == 1 &&
            PhysicalFolder(AssetDatabase.GetAssetPath(Selection.activeObject)) != null;

        [MenuItem(Menu, false, 20)]
        private static void Create()
        {
            string folder = AssetDatabase.GetAssetPath(Selection.activeObject);
            ProjectWindowUtil.StartNameEditingIfProjectWindowExists(default(EntityId), CreateInstance<ModuleTemplateMenu>(),
                folder + "/NewModule", EditorGUIUtility.FindTexture("Folder Icon"), null);
        }

        [MenuItem("Assets/补全模组", true)]
        private static bool CanComplete() => CanCreate() &&
            ModuleCreator.CanComplete(PhysicalFolder(AssetDatabase.GetAssetPath(Selection.activeObject)));

        [MenuItem("Assets/补全模组", false, 21)]
        private static void Complete()
        {
            try
            {
                ModuleCreator.Complete(PhysicalFolder(AssetDatabase.GetAssetPath(Selection.activeObject)));
                AssetDatabase.Refresh();
            }
            catch (Exception error)
            {
                EditorUtility.DisplayDialog("补全模组", error.Message, "确定");
            }
        }

        private static string PhysicalFolder(string path)
        {
            if (!AssetDatabase.IsValidFolder(path) || !ModulePaths.Writable(path))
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
                EditorUtility.DisplayDialog("创建模组", error.Message, "确定");
            }
        }
    }
}
