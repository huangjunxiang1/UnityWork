using System;

[AttributeUsage(AttributeTargets.Class)]
public class SceneAttribute : SAttribute
{
    public string AssetPath { get; }
    public SceneAttribute(string AssetPath = null)
    {
        this.AssetPath = AssetPath;
    }
}