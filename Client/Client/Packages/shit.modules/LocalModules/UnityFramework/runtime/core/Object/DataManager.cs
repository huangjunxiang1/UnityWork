using System;
using System.Collections.Generic;

public class DataManager
#if UNITY_EDITOR
    : UnityTrace.IWorldGraphData
#endif
{
#if UNITY_EDITOR
    System.Collections.IDictionary UnityTrace.IWorldGraphData.Entries => _dataMap;
#endif
    internal readonly Dictionary<Type, object> _dataMap = new();

    public T Get<T>(bool log = true) where T : class
    {
        if (!_dataMap.TryGetValue(typeof(T), out var value) && log)
            Loger.Error($"不包含数据 type={typeof(T)}");
        return value as T;
    }
    public bool TryGet<T>(out T value) where T : class
    {
        value = default;
        if (!_dataMap.TryGetValue(typeof(T), out var v))
            return false;
        value = (T)v;
        return true;
    }
    public void Add<T>(T o) where T : class
    {
        if (o == null) return;
        _dataMap[o.GetType()] = o;
        if (this == Game.Data)
            Game.Scene?.Data.Add(o);
    }
    public void Remove<T>() where T : class
    {
        _dataMap.Remove(typeof(T));
    }
    public void Clear()
    {
        _dataMap.Clear();
    }
}
