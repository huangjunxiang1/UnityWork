using System;
using System.Collections.Generic;

[Serializable]
public class RPCArgs
{
    /// <summary>Web 所在时区的本地批次时间，同批次所有实例和步骤共用。</summary>
    public DateTimeOffset BatchTime { get; internal set; }
    public IReadOnlyDictionary<string, string> MethodResults { get; internal set; } = new Dictionary<string, string>();
    internal Action<double?, string> ProgressSink { get; set; }

    /// <summary>上报当前阶段进度，0 到 1。无法计量时传 null，仅显示阶段及耗时。</summary>
    public void ReportProgress(double? fraction, string message = "")
    {
        if (fraction is double value)
            fraction = double.IsNaN(value) || double.IsInfinity(value) ? (double?)null : Math.Max(0, Math.Min(1, value));
        ProgressSink?.Invoke(fraction, message);
    }
}

[AttributeUsage(AttributeTargets.Field)]
public sealed class RPCBackendOnlyAttribute : Attribute
{
    public bool PublicInLinks { get; set; }
}
