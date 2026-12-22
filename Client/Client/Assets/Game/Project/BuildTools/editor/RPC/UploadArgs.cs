using System;

public enum UploadMethod { ssh, ftp }

[Serializable]
public abstract class UploadArgs : RPCArgs
{
    public UploadMethod upmethod = UploadMethod.ssh;
    public string url = "";
    [RPCBackendOnly] public string user = "";
    [RPCBackendOnly] public string pass = "";
    [RPCBackendOnly] public string sshKey = "";
    public string path = "";
}
