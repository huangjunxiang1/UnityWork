using System;

public enum ResourcePackageName { Raw, Res }
public enum UploadMethod { ssh, ftp }

[Serializable]
public abstract class BuilderArgs : RPCArgs
{
    public ResourcePackageName PackageName = ResourcePackageName.Raw;
    public string vs = "";
    public UploadMethod upmethod = UploadMethod.ssh;
    public string url = "";
    [RPCBackendOnly] public string user = "";
    [RPCBackendOnly] public string pass = "";
    [RPCBackendOnly] public string sshKey = "";
    public string path = "";
    [UnityEngine.Range(1, 16)] public int uploadConcurrency = 4;
}


[Serializable]
public sealed class BuilderQueryResult
{
    public string vs = null!;
}
