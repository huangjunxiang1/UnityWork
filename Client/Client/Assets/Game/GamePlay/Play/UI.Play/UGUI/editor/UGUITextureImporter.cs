using System;
using Shit.Editor;
using UnityEditor;

internal sealed class UGUITextureImporter : AssetPostprocessor
{
    void OnPreprocessTexture()
    {
        if (assetPath.StartsWith(GameModuleCatalog.SharedResourceRoot + "/UI/", StringComparison.Ordinal) ||
            assetPath.StartsWith("Assets/Art/UI/UGUI/icons/", StringComparison.Ordinal) ||
            assetPath.StartsWith(UGUIPlayEditor.ResourceRoot, StringComparison.Ordinal))
        {
            var texture = (TextureImporter)assetImporter;
            texture.textureType = TextureImporterType.Sprite;
            texture.mipmapEnabled = false;
        }
    }
}
