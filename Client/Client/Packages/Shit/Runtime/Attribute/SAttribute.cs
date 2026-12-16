using System;

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public class SAttribute
#if UNITY_2017_1_OR_NEWER
    : UnityEngine.Scripting.PreserveAttribute
#else
    : Attribute
#endif
{

}
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class AssemblyInfoInShitRuntime : SAttribute
{
    public int SortOrder { get; }
    public AssemblyInfoInShitRuntime(int sortOrder = 0)
    {
        this.SortOrder = sortOrder;
    }
}