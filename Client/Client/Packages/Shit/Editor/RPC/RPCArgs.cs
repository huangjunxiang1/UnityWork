using System;

[Serializable]
public class RPCArgs
{
}

[AttributeUsage(AttributeTargets.Field)]
public sealed class RPCBackendOnlyAttribute : Attribute { }
