using System;

[Serializable]
public abstract class BuilderArgs : RPCArgs
{
    public string PackageName = "";
    public string vs = "";
    public string upmethod = "ssh";
    public string url = "";
    public string user = "";
    public string pass = "";
    public string sshKey = "";
    public string path = "";
    public int uploadConcurrency = 4;
}

[Serializable]
public sealed class Builder_raw : BuilderArgs { }

[Serializable]
public sealed class Builder_res : BuilderArgs { }

[Serializable]
public sealed class BuilderQueryResult
{
    public string vs = null!;
}
