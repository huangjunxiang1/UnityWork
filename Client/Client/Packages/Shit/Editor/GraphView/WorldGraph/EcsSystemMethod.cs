using Core;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityTrace;

namespace Shit.Editor
{
    internal class EcsSystemMethod
    {
        public List<temp> In = new();
        public List<temp> Out = new();
        public List<temp> Change = new();
        public List<temp> AnyChange = new();
        public List<temp> Update = new();
        public List<temp> KVWatcher = new();
        public List<temp> EventWatcher = new();
        public class temp
        {
            public MethodInfo Callback;
            public string Method;
            public string Parameter;
            public Delegate Action;
            public bool IsEvent;

            public void Invoke(SObject entity, string payload)
            {
                var types = Action.GetType().GetGenericArguments();
                var args = new object[types.Length];
                WorldGraphAccessTrace.RunWithoutTracing(() =>
                {
                    if (entity.Disposed) throw new InvalidOperationException("节点已销毁");
                    for (int i = 0; i < types.Length; i++)
                    {
                        if (IsEvent && i == 0)
                            args[i] = Newtonsoft.Json.JsonConvert.DeserializeObject(payload, types[i]);
                        else if (entity.TryGetComponent(types[i], out var component) && !component.Disposed)
                            args[i] = component;
                        else throw new InvalidOperationException($"缺少组件 {types[i].Name}");
                    }
                });
                Action.DynamicInvoke(args);
            }
        }

        public void Get(SObject obj)
        {
            if (obj == null) return;
            addView(obj._In, In);
            addView(obj._Out, Out);
            addView(obj._Other.FindAll(t => t.type == SystemType.Change), Change);
            addView(obj._Other.FindAll(t => t.type == SystemType.AnyChange), AnyChange);
            addView(obj._Other.FindAll(t => t.type == SystemType.Update), Update);
            addView(obj._Other.FindAll(t => t.type == SystemType.KvWatcher), KVWatcher);
            foreach (var handler in obj._EventWatcher)
                if (handler.GetActions() is IList callbacks)
                    foreach (Delegate callback in callbacks)
                        addToList(EventWatcher, callback, true);
        }
        void addView(List<ComponentFilter> ds, List<temp> ret)
        {
            var seen = new HashSet<Delegate>();
            foreach (var d in ds)
                if (!d.Disposed && d.system.GetActions() is IList callbacks)
                    foreach (Delegate callback in callbacks)
                        if (seen.Add(callback)) addToList(ret, callback);
        }

        void addToList(List<temp> ret, Delegate callback, bool isEvent = false)
        {
            temp s = new();
            s.Action = callback;
            s.IsEvent = isEvent;
            var method = s.Callback = callback.Method;

            var owner = method.DeclaringType;
            s.Method = $"{owner.Assembly.GetName().Name} · {GetTypeName(owner)}.{method.Name}";
            s.Parameter = GetTypeName(method.GetParameters());

            ret.Add(s);
        }
        static StringBuilder str = new(100);
        static string GetTypeName(ParameterInfo[] ps)
        {
            str.Clear();
            for (int i = 0; i < ps.Length; i++)
            {
                str.Append(GetTypeName(ps[i].ParameterType));
                if (i < ps.Length - 1)
                    str.Append("+");
            }
            return str.ToString();
        }
        static string GetTypeName(Type type)
        {
            string name;
            if (type.IsGenericType)
            {
                string fullName = type.GetGenericTypeDefinition().FullName ?? type.Name;
                name = string.Join(".", fullName.Split('+').Select(part => part.Split('`')[0]));
                name += "<";
                foreach (var item2 in type.GetGenericArguments())
                    name += $"{GetTypeName(item2)},";
                name = name[..^1];
                name += ">";
            }
            else
                name = (type.FullName ?? type.Name).Replace('+', '.');
            return name;
        }
    }
}
