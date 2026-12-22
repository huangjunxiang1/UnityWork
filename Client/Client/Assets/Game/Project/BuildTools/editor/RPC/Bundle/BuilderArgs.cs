using System;

[Serializable]
public abstract class BuilderArgs : UploadArgs
{
    public ResourcePackageName PackageName = ResourcePackageName.Raw;
    public string vs = "";
    [UnityEngine.Range(1, 16)] public int uploadConcurrency = 4;
}


[Serializable]
public sealed class BuilderQueryResult
{
    public string vs = null!;
}
