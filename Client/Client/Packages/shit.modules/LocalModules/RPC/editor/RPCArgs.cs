using System;
using System.Collections.Generic;

[Serializable]
public class RPCArgs
{
    /// <summary>Web 所在时区的本地批次时间，同批次所有实例和步骤共用。</summary>
    public DateTimeOffset BatchTime { get; internal set; }
    public IReadOnlyDictionary<string, string> MethodResults { get; internal set; } = new Dictionary<string, string>();
}

[AttributeUsage(AttributeTargets.Field)]
public sealed class RPCBackendOnlyAttribute : Attribute
{
    public bool PublicInLinks { get; set; }
}
