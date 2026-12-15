using System;
using UnityEngine;
using UnityEngine.Scripting;
using UnityEngine.UI;

[Preserve]
[RequireComponent(typeof(CanvasRenderer))]
public sealed class RuntimeMeshGraphic : MaskableGraphic
{
    public Action<VertexHelper> Populate;

    protected override void OnPopulateMesh(VertexHelper vertices)
    {
        vertices.Clear();
        Populate?.Invoke(vertices);
    }
}
