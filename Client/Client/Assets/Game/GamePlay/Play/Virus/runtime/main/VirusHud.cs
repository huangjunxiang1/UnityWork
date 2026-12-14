using System;
using UnityEngine;
using UnityEngine.Scripting;

public sealed class VirusHud : MonoBehaviour
{
    public Action Draw { private get; set; }

    [Preserve]
    private void OnGUI() => Draw?.Invoke();
}
