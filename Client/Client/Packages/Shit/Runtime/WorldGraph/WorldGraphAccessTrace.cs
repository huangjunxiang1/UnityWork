using Core;
using System;
#if UNITY_EDITOR
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
#endif

namespace UnityTrace
{
#if UNITY_EDITOR
    internal interface IWorldGraphData
    {
        System.Collections.IDictionary Entries { get; }
    }
#endif

    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public static class WorldGraphAccessTrace
    {
        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        [Obsolete("Reserved for WorldGraph IL post-processing.", true)]
        public static void ReportSystemCall(SComponent component, RuntimeMethodHandle method)
        {
#if UNITY_EDITOR
            if (component == null || suppressed != 0 || Volatile.Read(ref observers) == 0) return;
            var entity = ReadWithoutTracing(() => component.Entity);
            if (entity == null) return;
            SystemCalls.GetOrCreateValue(entity)[method] = Interlocked.Increment(ref sequence);
#endif
        }

#if UNITY_EDITOR
        static readonly ConditionalWeakTable<SObject, ConcurrentDictionary<RuntimeMethodHandle, long>> SystemCalls = new();

        internal static Func<(STree root, IWorldGraphData data)> ReadRoot;

        internal static Access GetSystemCall(SObject entity, RuntimeMethodHandle method) =>
            SystemCalls.TryGetValue(entity, out var methods) && methods.TryGetValue(method, out long lastCall)
                ? new Access(0, lastCall) : default;
        static readonly ConditionalWeakTable<object, ConcurrentDictionary<(Type, string), Access>> Records = new();
        static readonly ConcurrentDictionary<(Type, string), Type> Declarations = new();
        static long sequence;
        static int observers;
        [ThreadStatic] static int suppressed;

        internal readonly struct Access
        {
            public readonly long ReadSequence;
            public readonly long WriteSequence;
            public Access(long readSequence, long writeSequence)
            {
                ReadSequence = readSequence;
                WriteSequence = writeSequence;
            }

            public Access Merge(Access other) =>
                new Access(Math.Max(ReadSequence, other.ReadSequence), Math.Max(WriteSequence, other.WriteSequence));
        }

        internal static void Subscribe() => Interlocked.Increment(ref observers);
        internal static void Unsubscribe() => Interlocked.Decrement(ref observers);

        internal static T ReadWithoutTracing<T>(Func<T> read)
        {
            suppressed++;
            try { return read(); }
            finally { suppressed--; }
        }

        internal static void RunWithoutTracing(Action action)
        {
            suppressed++;
            try { action(); }
            finally { suppressed--; }
        }
#endif

        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        [Obsolete("Reserved for WorldGraph IL post-processing.", true)]
        [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
        public static void Report(object instance, RuntimeTypeHandle handle, string name, bool isWrite)
        {
#if UNITY_EDITOR
            if (suppressed != 0 || Volatile.Read(ref observers) == 0) return;
            var declaringType = Normalize(Type.GetTypeFromHandle(handle));
            var owner = Declarations.GetOrAdd((declaringType, name), FindOriginalDeclaration);
            var records = Records.GetOrCreateValue(instance);
            lock (records)
            {
                long next = Interlocked.Increment(ref sequence);
                var access = isWrite ? new Access(0, next) : new Access(next, 0);
                var member = (owner, name);
                records.TryGetValue(member, out var previous);
                records[member] = previous.Merge(access);
                records.TryGetValue((null, null), out var latest);
                records[(null, null)] = latest.Merge(access);
            }
#endif
        }

#if UNITY_EDITOR
        internal static bool TryGetLatest(object instance, out Access access)
        {
            access = default;
            return Records.TryGetValue(instance, out var records) && records.TryGetValue((null, null), out access);
        }

        internal static bool TryGet(object instance, Type declaringType, string name, out Access access)
        {
            access = default;
            return Records.TryGetValue(instance, out var records) &&
                records.TryGetValue((Normalize(declaringType), name), out access);
        }

        static Type FindOriginalDeclaration((Type type, string name) key)
        {
            const BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.Instance |
                BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var property in key.type.GetProperties(flags))
            {
                if (property.Name != key.name || property.GetIndexParameters().Length != 0) continue;
                var accessor = property.GetGetMethod(true) ?? property.GetSetMethod(true);
                if (accessor != null) return Normalize(accessor.GetBaseDefinition().DeclaringType);
            }
            return key.type;
        }

        static Type Normalize(Type type) => type.IsConstructedGenericType ? type.GetGenericTypeDefinition() : type;
#endif
    }
}
