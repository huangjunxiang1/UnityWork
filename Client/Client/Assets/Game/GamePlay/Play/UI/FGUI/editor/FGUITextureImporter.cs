using System;
using UnityEditor;
using UnityEngine;

internal sealed class FGUITextureImporter : AssetPostprocessor
{
    void OnPreprocessTexture()
    {
        if (assetPath.StartsWith(FGUIPlayEditor.RawRoot + "ComPkg/", StringComparison.Ordinal))
        {
            Debug.LogError($"FGUI 组件包不应导出贴图，请检查发布设置：{assetPath}");
            return;
        }
        if (!assetPath.StartsWith(FGUIPlayEditor.ResourceRoot, StringComparison.Ordinal)) return;

        var texture = (TextureImporter)assetImporter;
        texture.textureType = TextureImporterType.Sprite;
        texture.mipmapEnabled = false;
    }
}
