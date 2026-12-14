using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace Shit.Editor
{
    internal static class GraphViewStyle
    {
        internal static void StyleNode(Node node, bool secondary)
        {
            ApplyRegionBorder(node.mainContainer, new Color32(155, 133, 83, 255), width: 3);
            node.mainContainer.style.paddingTop = node.mainContainer.style.paddingLeft = node.mainContainer.style.paddingRight = 0;
            bool dark = EditorGUIUtility.isProSkin;
            Color title = secondary
                ? dark ? new Color32(82, 65, 98, 255) : new Color32(221, 209, 235, 255)
                : dark ? new Color32(53, 75, 95, 255) : new Color32(193, 215, 234, 255);
            node.titleContainer.style.backgroundColor = title;
            node.titleContainer.style.alignItems = Align.Center;
        }

        internal static void ApplyRegionBorder(VisualElement region, Color? color = null, float width = 1)
        {
            Color blue = color ?? (EditorGUIUtility.isProSkin ? new Color32(79, 124, 178, 255) : new Color32(56, 105, 157, 255));
            region.style.borderTopColor = blue;
            region.style.borderRightColor = blue;
            region.style.borderBottomColor = blue;
            region.style.borderLeftColor = blue;
            region.style.borderTopWidth = width;
            region.style.borderRightWidth = width;
            region.style.borderBottomWidth = width;
            region.style.borderLeftWidth = width;
            var content = region is Foldout foldout ? foldout.contentContainer : region;
            float spacing = width + 1;
            content.style.paddingLeft = spacing;
            content.style.paddingRight = spacing;
            content.style.paddingTop = spacing;
            content.style.paddingBottom = spacing;
            region.style.borderTopLeftRadius = 3;
            region.style.borderTopRightRadius = 3;
            region.style.borderBottomLeftRadius = 3;
            region.style.borderBottomRightRadius = 3;
        }
    }
}
