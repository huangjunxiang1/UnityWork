using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace Core
{
    public class EventSystem
    {
        struct EventKey : IEquatable<EventKey>
        {
            public EventKey(Type k, long actorId = 0, long gid = 0, int type = 0)
            {
                this.keyType = k;
                this.actorid = actorId;
                this.gid = gid;
                this.type = type;
            }

            public Type keyType;
            public long actorid;
            public long gid;
            public int type;

            public bool Equals(EventKey other) => other.keyType == keyType && other.actorid == actorid && other.gid == gid && other.type == type;
            public override int GetHashCode() => keyType.GetHashCode() ^ actorid.GetHashCode() ^ gid.GetHashCode() ^ type;
            public override string ToString() => $"key={keyType} actorid={actorid} gid={gid} type={type}";
        }
       
        readonly Dictionary<EventKey, EvtQueue> _evtMap = new(97);
        Queue<EvtQueue> removed = ObjectPool.Get<Queue<EvtQueue>>();

        /// <summary>
        /// 反射注册所有静态函数的消息和事件监听
        /// </summary>
        internal void Load(List<MethodParseData> methods)
        {
            _evtMap.Clear();
            removed.Clear();
            for (int i = 0; i < methods.Count; i++)
            {
                MethodParseData m = methods[i];
                if (m.attribute is EventAttribute ea)
                {
                    if (m.field != null && !m.field.IsStatic) continue;
                    if (m.method != null && !m.method.IsStatic) continue;
                    EventKey k = new(m.mainKey, 0, 0, ea.Type);
                    if (!_evtMap.TryGetValue(k, out var queue))
                        _evtMap[k] = queue = new();

                    EvtData e = new(m, null);
                    queue.Add(e);
                }
            }
        }

        /// <summary>
        /// 注册消息和事件监听
        /// </summary>
        /// <param name="target"></param>
        public void RigisteEvent(IEvent target)
        {
            if (target == null)
            {
                Loger.Error("添加事件对象为空");
                return;
            }
            Type t = target.GetType();
            if (!t.IsClass)
            {
                Loger.Error("Only rigister event in class");
                return;
            }

            var ms = Types.GetInstanceMethodsAttribute(t);
            for (int i = 0; i < ms.Length; i++)
            {
                var m = ms[i];
                if (m.attribute is EventAttribute ea)
                {
                    EvtData e = new(m, target);
                    {
                        EventKey k = new(m.mainKey, 0, 0, ea.Type);
                        if (!_evtMap.TryGetValue(k, out var queue))
                            _evtMap[k] = queue = new();
                        queue.Add(e);
                    }
                    if (target.ActorId != 0)
                    {
                        EventKey k = new(m.mainKey, target.ActorId, 0, ea.Type);
                        if (!_evtMap.TryGetValue(k, out var queue))
                            _evtMap[k] = queue = new();
                        queue.Add(e);
                    }
                    {
                        EventKey k = new(m.mainKey, 0, target.gid, ea.Type);
                        if (!_evtMap.TryGetValue(k, out var queue))
                            _evtMap[k] = queue = new();
                        queue.Add(e);
                    }
                }
            }
        }
        public void RigisteEvent<T>(Action<T> callBack, long actorId = 0, int sortOrder = 0)
        {
            if (callBack == null) throw new ArgumentNullException(nameof(callBack));
            Checker.CheckDynamicEventType(typeof(T));
            EventKey k = new(typeof(T), actorId);
            if (!_evtMap.TryGetValue(k, out var queue))
                _evtMap[k] = queue = new();

            EvtData e = new();
            e.action = callBack;
            e.sortOrder = sortOrder;
            e.isParamDefine = true;
            queue.Add(e);
        }
        public void RigisteEvent(Delegate callBack, long actorId = 0, int sortOrder = 0)
        {
            var (invoke, parameters, custom) = ReadCallbackSignature(callBack);
            EventKey k = new(parameters[0].ParameterType, actorId);
            if (!_evtMap.TryGetValue(k, out var queue))
                _evtMap[k] = queue = new();

            EvtData e = new();
            e.action = callBack;
            e.sortOrder = sortOrder;
            e.isTask = invoke.ReturnType == typeof(STask);
            e.isParamDefine = true;
            e.setHandler = parameters.Length == 2;
            e.customDelegate = custom;
            queue.Add(e);
        }

        static (MethodInfo invoke, ParameterInfo[] parameters, bool custom) ReadCallbackSignature(Delegate callback)
        {
            if (callback == null) throw new ArgumentNullException(nameof(callback));
            var type = callback.GetType();
            var invoke = type.GetMethod(nameof(Action.Invoke));
            var parameters = invoke.GetParameters();
            var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : null;
            bool custom = definition != typeof(Action<>) && definition != typeof(Action<,>) &&
                definition != typeof(Func<,>) && definition != typeof(Func<,,>);
            Checker.CheckDynamicCallback(callback, invoke, parameters, custom);
            return (invoke, parameters, custom);
        }

        /// <summary>
        /// 移除事件
        /// </summary>
        /// <param name="target"></param>
        public void RemoveEvent(IEvent target)
        {
            if (target == null)
            {
                Loger.Error("移除事件对象为空");
                return;
            }
            Type t = target.GetType();
            if (!t.IsClass)
            {
                Loger.Error("Only rigister event in class");
                return;
            }
            var ms = Types.GetInstanceMethodsAttribute(t);
            for (int i = 0; i < ms.Length; i++)
            {
                var m = ms[i];
                if (m.attribute is EventAttribute ea)
                {
                    {
                        if (_evtMap.TryGetValue(new EventKey(m.mainKey, 0, 0, ea.Type), out var queue))
                        {
                            if (!queue.addToQueue)
                            {
                                queue.addToQueue = true;
                                removed.Enqueue(queue);
                            }
                        }
                    }
                    if (target.ActorId != 0)
                    {
                        if (_evtMap.TryGetValue(new EventKey(m.mainKey, target.ActorId, 0, ea.Type), out var queue))
                        {
                            if (!queue.addToQueue)
                            {
                                queue.addToQueue = true;
                                removed.Enqueue(queue);
                            }
                        }
                    }
                    {
                        if (_evtMap.TryGetValue(new EventKey(m.mainKey, 0, target.gid, ea.Type), out var queue))
                        {
                            if (!queue.addToQueue)
                            {
                                queue.addToQueue = true;
                                removed.Enqueue(queue);
                            }
                        }
                    }
                }
            }
        }
        public void RemoveEvent<T>(Action<T> callBack, long actorId = 0)
        {
            if (callBack == null) throw new ArgumentNullException(nameof(callBack));
            Checker.CheckDynamicEventType(typeof(T));
            if (!_evtMap.TryGetValue(new EventKey(typeof(T), actorId), out var queue))
                return;

            if (queue.Remove(callBack))
            {
                if (!queue.addToQueue)
                {
                    queue.addToQueue = true;
                    removed.Enqueue(queue);
                }
            }
        }
        public void RemoveEvent(Delegate callBack, long actorId = 0)
        {
            var (_, parameters, _) = ReadCallbackSignature(callBack);
            if (!_evtMap.TryGetValue(new EventKey(parameters[0].ParameterType, actorId), out var queue))
                return;

            if (queue.Remove(callBack))
            {
                if (!queue.addToQueue)
                {
                    queue.addToQueue = true;
                    removed.Enqueue(queue);
                }
            }
        }

        public bool HasEvent<T>() => _evtMap.TryGetValue(new EventKey(typeof(T)), out var queue) && queue.evts.Count > 0;
        public bool HasEvent(Type type) => _evtMap.TryGetValue(new EventKey(type), out var queue) && queue.evts.Count > 0;

        /// <summary>
        /// 执行事件
        /// </summary>
        /// <param name="data"></param>
        public void RunEvent<T>(T data, long actorId = 0, long gid = 0, int type = 0)
        {
#if DebugEnable
            if (actorId != 0 && gid != 0)
                Loger.Error($"actorId 和 gid  不可同时为有效值");
#endif
            Game.System.EventWatcher(data, actorId, gid);
            if (actorId != 0)
            {
                if (_evtMap.TryGetValue(new EventKey(typeof(T), actorId, 0, type), out var queue))
                    queue.Run(data).Forget();
            }
            else if (gid != 0)
            {
                if (_evtMap.TryGetValue(new EventKey(typeof(T), 0, gid, type), out var queue))
                    queue.Run(data).Forget();
            }
            else
            {
                if (_evtMap.TryGetValue(new EventKey(typeof(T), 0, 0, type), out var queue))
                    queue.Run(data).Forget();
            }
        }
        public STask RunEventAsync<T>(T data, long actorId = 0, long gid = 0, int type = 0)
        {
#if DebugEnable
            if (actorId != 0 && gid != 0)
                Loger.Error($"actorId 和 gid  不可同时为有效值");
#endif
            Game.System.EventWatcher(data, actorId, gid);
            if (actorId != 0)
            {
                if (_evtMap.TryGetValue(new EventKey(typeof(T), actorId, 0, type), out var queue))
                    return queue.RunAsync(data);
                else return STask.Completed;
            }
            else if (gid != 0)
            {
                if (_evtMap.TryGetValue(new EventKey(typeof(T), 0, gid, type), out var queue))
                    return queue.RunAsync(data);
                else return STask.Completed;
            }
            else
            {
                if (_evtMap.TryGetValue(new EventKey(typeof(T), 0, 0, type), out var queue))
                    return queue.RunAsync(data);
                else return STask.Completed;
            }
        }
        public void RunEvent(object data, long actorId = 0, long gid = 0, int type = 0)
        {
#if DebugEnable
            if (actorId != 0 && gid != 0)
                Loger.Error($"actorId 和 gid  不可同时为有效值");
#endif
            Game.System.EventWatcher(data, actorId, gid);
            if (actorId != 0)
            {
                if (_evtMap.TryGetValue(new EventKey(data.GetType(), actorId, 0, type), out var queue))
                    queue.Run(data).Forget();
            }
            else if (gid != 0)
            {
                if (_evtMap.TryGetValue(new EventKey(data.GetType(), 0, gid, type), out var queue))
                    queue.Run(data).Forget();
            }
            else
            {
                if (_evtMap.TryGetValue(new EventKey(data.GetType(), 0, 0, type), out var queue))
                    queue.Run(data).Forget();
            }
        }
        public STask RunEventAsync(object data, long actorId = 0, long gid = 0, int type = 0)
        {
#if DebugEnable
            if (actorId != 0 && gid != 0)
                Loger.Error($"actorId 和 gid  不可同时为有效值");
#endif
            Game.System.EventWatcher(data, actorId, gid);
            if (actorId != 0)
            {
                if (_evtMap.TryGetValue(new EventKey(data.GetType(), actorId, 0, type), out var queue))
                    return queue.RunAsync(data);
                else return STask.Completed;
            }
            else if (gid != 0)
            {
                if (_evtMap.TryGetValue(new EventKey(data.GetType(), 0, gid, type), out var queue))
                    return queue.RunAsync(data);
                else return STask.Completed;
            }
            else
            {
                if (_evtMap.TryGetValue(new EventKey(data.GetType(), 0, 0, type), out var queue))
                    return queue.RunAsync(data);
                else return STask.Completed;
            }
        }

        public void Clear()
        {
            _evtMap.Clear();
        }

        internal void LateUpdate()
        {
            if (removed.Count > 0)
            {
                var tmp = removed;
                removed = ObjectPool.Get<Queue<EvtQueue>>();
                while (tmp.TryDequeue(out var queue))
                {
                    if (queue.counter != 0)
                    {
                        removed.Enqueue(queue);
                        continue;
                    }
                    queue.RemoveAll();
                    queue.addToQueue = false;
                }
                ObjectPool.Return(tmp);
            }
        }

        internal class EvtData
        {
            public EvtData()
            {
                this.Attribute = EventAttribute.Default;
            }
            public EvtData(MethodParseData m, IEvent target)
            {
                this.Attribute = (EventAttribute)m.attribute;
                this.isTask = m.method?.ReturnType == typeof(STask);
                if (this.isTask && this.Attribute.Parallel)
                    throw new ArgumentException($"{m.method.DeclaringType}.{m.method} — Parallel 仅支持 void 方法");
                this.isField = m.field != null;
                this.isParamDefine = this.Attribute.EventType == null;
                this.method = m.method;
                this.field = m.field;
                this.sortOrder = this.Attribute.SortOrder;
                this.target = target;
                this.setHandler = m.parameters != null && m.parameters.Length == (this.isParamDefine ? 2 : 1)
                    && m.parameters[m.parameters.Length - 1].ParameterType == typeof(EventHandler);

                if (!this.isTask)
                {
                    if (!this.isField)
                    {
                        if (this.setHandler)
                        {
                            if (this.isParamDefine)
                            {
                                var ts = ArrayCache.Get<Type>(2);
                                ts[0] = m.mainKey;
                                ts[1] = typeof(EventHandler);
                                this.action = this.method.CreateDelegate(typeof(Action<,>).MakeGenericType(ts), target);
                            }
                            else
                            {
                                var ts = ArrayCache.Get<Type>(1);
                                ts[0] = typeof(EventHandler);
                                this.action = this.method.CreateDelegate(typeof(Action<>).MakeGenericType(ts), target);
                            }
                        }
                        else
                        {
                            if (this.isParamDefine)
                            {
                                var ts = ArrayCache.Get<Type>(1);
                                ts[0] = m.mainKey;
                                this.action = this.method.CreateDelegate(typeof(Action<>).MakeGenericType(ts), target);
                            }
                            else
                                this.action = this.method.CreateDelegate(typeof(Action), target);
                        }
                    }
                }
                else
                {
                    if (this.setHandler)
                    {
                        if (this.isParamDefine)
                        {
                            var ts = ArrayCache.Get<Type>(3);
                            ts[0] = m.mainKey;
                            ts[1] = typeof(EventHandler);
                            ts[2] = typeof(STask);
                            this.action = this.method.CreateDelegate(typeof(Func<,,>).MakeGenericType(ts), target);
                        }
                        else
                        {
                            var ts = ArrayCache.Get<Type>(2);
                            ts[0] = typeof(EventHandler);
                            ts[1] = typeof(STask);
                            this.action = this.method.CreateDelegate(typeof(Func<,>).MakeGenericType(ts), target);
                        }
                    }
                    else
                    {
                        if (this.isParamDefine)
                        {
                            var ts = ArrayCache.Get<Type>(2);
                            ts[0] = m.mainKey;
                            ts[1] = typeof(STask);
                            this.action = this.method.CreateDelegate(typeof(Func<,>).MakeGenericType(ts), target);
                        }
                        else
                        {
                            var ts = ArrayCache.Get<Type>(1);
                            ts[0] = typeof(STask);
                            this.action = this.method.CreateDelegate(typeof(Func<>).MakeGenericType(ts), target);
                        }
                    }
                }
            }

            public EventAttribute Attribute;
            public bool disposed;

            public bool isTask;
            public bool isField;
            public bool isParamDefine;
            public MethodInfo method;
            public FieldInfo field;
            public int sortOrder;
            public IEvent target;
            public bool setHandler;
            public bool customDelegate;

            public Delegate action;
        }
        internal class EvtQueue
        {
            public List<EvtData> evts = new();
            public int counter = 0;
            public bool addToQueue = false;

            public void Add(EvtData evt)
            {
                int inserIdx = evts.FindIndex(t => t.sortOrder > evt.sortOrder);
                if (inserIdx != -1)
                    evts.Insert(inserIdx, evt);
                else
                    evts.Add(evt);
            }
            public bool Remove(Delegate callBack)
            {
                for (int i = 0; i < evts.Count; i++)
                {
                    if (evts[i].action == callBack)
                    {
                        evts[i].disposed = true;
                        return true;
                    }
                }
                return false;
            }
            public void RemoveAll() => evts.RemoveAll(t => t.disposed || (t.target != null && t.target.Disposed));
            public STask Run<T>(T data) => Dispatch(data, false);
            public STask RunAsync<T>(T data) => Dispatch(data, true);

            async STask Dispatch<T>(T data, bool waitAll)
            {
                List<STask> tasks = null;
                try
                {
                    ++counter;
                    try
                    {
                        int cnt = evts.Count;
                        EventHandler eh = new();
                        for (int i = 0; i < cnt && !eh.isBreak; ++i)
                        {
                            EvtData e = evts[i];
                            var task = invoke(e, data, eh);
                            if (task == null) continue;
                            if (e.Attribute.Queue) await task;
                            else if (waitAll) (tasks ??= ObjectPool.Get<List<STask>>()).Add(task);
                            else task.Forget();
                        }
                    }
                    finally { --counter; }
                    if (tasks != null) await STask.All(tasks, false);
                }
                finally
                {
                    if (tasks != null)
                    {
                        tasks.Clear();
                        ObjectPool.Return(tasks);
                    }
                }
            }
            public STask Run(object data) => Dispatch(data, false);
            public STask RunAsync(object data) => Dispatch(data, true);

            async STask Dispatch(object data, bool waitAll)
            {
                List<STask> tasks = null;
                try
                {
                    ++counter;
                    try
                    {
                        int cnt = evts.Count;
                        EventHandler eh = new();
                        for (int i = 0; i < cnt && !eh.isBreak; ++i)
                        {
                            EvtData e = evts[i];
                            var task = invoke(e, data, eh);
                            if (task == null) continue;
                            if (e.Attribute.Queue) await task;
                            else if (waitAll) (tasks ??= ObjectPool.Get<List<STask>>()).Add(task);
                            else task.Forget();
                        }
                    }
                    finally { --counter; }
                    if (tasks != null) await STask.All(tasks, false);
                }
                finally
                {
                    if (tasks != null)
                    {
                        tasks.Clear();
                        ObjectPool.Return(tasks);
                    }
                }
            }

            STask invoke<T>(EvtData e, T data, EventHandler eh)
            {
                if (e.customDelegate) return invoke(e, (object)data, eh);
                STask task = default;
                if (e.disposed || (e.target != null && (e.target.Disposed || !e.target.EventEnable))) return default;
                try
                {
                    if (!e.setHandler)
                    {
                        if (e.isTask)
                        {
                            if (e.isParamDefine)
                                task = ((Func<T, STask>)e.action).Invoke(data);
                            else
                                task = ((Func<STask>)e.action).Invoke();
                        }
                        else
                        {
                            if (e.isField)
                                e.field.SetValue(e.target, data);
                            else
                            {
                                if (e.isParamDefine)
                                {
                                    if (e.Attribute.Parallel)
                                        ThreadPool.QueueUserWorkItem((Action<T>)e.action, data, false);
                                    else
                                        ((Action<T>)e.action).Invoke(data);
                                }
                                else
                                    ((Action)e.action).Invoke();
                            }
                        }
                    }
                    else
                    {
                        if (e.isTask)
                        {
                            if(e.isParamDefine)
                                task = ((Func<T, EventHandler, STask>)e.action).Invoke(data, eh);
                            else
                                task = ((Func<EventHandler, STask>)e.action).Invoke(eh);
                        }
                        else
                        {
                            if(e.isParamDefine)
                                ((Action<T, EventHandler>)e.action).Invoke(data, eh);
                            else
                                ((Action<EventHandler>)e.action).Invoke(eh);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Loger.Error("Event Execute Error :" + ex.ToString());
                }
                return task;
            }
            STask invoke(EvtData e, object data, EventHandler eh)
            {
                STask task = default;
                if (e.disposed || (e.target != null && (e.target.Disposed || !e.target.EventEnable))) return task;
                try
                {
                    if (!e.setHandler)
                    {
                        if (e.method != null)
                        {
                            if (e.isParamDefine)
                            {
                                var ps = ArrayCache.Get<object>(1);
                                ps[0] = data;
                                task = e.method.Invoke(e.target, ps) as STask;
                            }
                            else
                                task = e.method.Invoke(e.target, Array.Empty<object>()) as STask;
                        }
                        else if (e.isField)
                            e.field.SetValue(e.target, data);
                        else
                        {
                            if (e.isParamDefine)
                            {
                                var ps = ArrayCache.Get<object>(1);
                                ps[0] = data;
                                task = e.action.DynamicInvoke(ps) as STask;
                            }
                            else
                                task = e.action.DynamicInvoke(Array.Empty<object>()) as STask;
                        }
                    }
                    else
                    {
                        if (e.isParamDefine)
                        {
                            var ps = ArrayCache.Get<object>(2);
                            ps[0] = data;
                            ps[1] = eh;
                            task = e.action.DynamicInvoke(ps) as STask;
                        }
                        else
                        {
                            var ps = ArrayCache.Get<object>(1);
                            ps[0] = eh;
                            task = e.action.DynamicInvoke(ps) as STask;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Loger.Error("Event Execute Error :" + ex.ToString());
                }
                return task;
            }
        }
    }
}
