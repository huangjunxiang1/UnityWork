using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;

namespace Core
{
    internal static class Checker
    {
        [Conditional(SSetting.CoreSetting.DebugEnableString)]
        public static void Check(List<Type> types)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            var errors = new HashSet<string>();
            foreach (var type in types)
            {
                foreach (var method in type.GetMethods(flags))
                {
                    var parameters = method.GetParameters();
                    foreach (var attribute in method.GetCustomAttributes<SAttribute>(inherit: true))
                    {
                        string error;
                        switch (attribute)
                        {
                            case EventAttribute evt:
                                error = CheckEvent(method, parameters, evt);
                                break;
                            case Timer _:
                                error = method.IsGenericMethod || method.ReturnType != typeof(void) || parameters.Length != 0
                                    ? "Timer 需要非泛型的 void 方法，且不能有参数" : null;
                                break;
                            case SystemAttribute system:
                                error = CheckSystem(method, parameters, system is EventWatcherSystem);
                                break;
                            default:
                                continue;
                        }
                        if (error != null) errors.Add($"{method.DeclaringType?.FullName}.{method} — [{attribute.GetType().Name}] {error}");
                    }
                }

                foreach (var field in type.GetFields(flags))
                    CheckMember(field, field.FieldType, errors);
                foreach (var property in type.GetProperties(flags))
                    CheckMember(property, property.PropertyType, errors);
            }

            if (errors.Count != 0)
                throw new InvalidOperationException("ECS 定义校验失败：\n" + string.Join("\n", errors));
        }

        static string CheckSystem(MethodInfo method, ParameterInfo[] parameters, bool eventWatcher)
        {
            if (!method.IsStatic || method.IsGenericMethod || method.ReturnType != typeof(void))
                return "需要静态、非泛型、返回 void 的方法";
            int firstComponent = eventWatcher ? 1 : 0;
            int components = parameters.Length - firstComponent;
            if (components < 1 || components > SSystem.MaxSystemComponentCount)
                return eventWatcher ? $"需要 1 个事件参数和 1 至 {SSystem.MaxSystemComponentCount} 个组件参数" : $"需要 1 至 {SSystem.MaxSystemComponentCount} 个组件参数";
            if (eventWatcher && (parameters[0].ParameterType.IsByRef || parameters[0].ParameterType.IsPointer))
                return "事件参数不支持 ref、out、in 或指针";
            for (int i = firstComponent; i < parameters.Length; i++)
                if (!typeof(SComponent).IsAssignableFrom(parameters[i].ParameterType))
                    return $"参数 {parameters[i].Name} 必须是按值传递的 {nameof(SComponent)}";
            return null;
        }

        static string CheckEvent(MethodInfo method, ParameterInfo[] parameters, EventAttribute evt)
        {
            if (method.IsGenericMethod || (method.ReturnType != typeof(void) && method.ReturnType != typeof(STask)))
                return "需要非泛型方法，返回 void 或 STask";
            if (evt.Parallel && (method.ReturnType != typeof(void) || evt.EventType != null || parameters.Length != 1))
                return "Parallel 仅支持 void 方法，且只接收一个事件数据参数";
            if (evt.EventType != null)
            {
                if (evt.EventType.IsPrimitive) return "EventType 不能是基元类型";
                if (parameters.Length == 0 || (parameters.Length == 1 && parameters[0].ParameterType == typeof(EventHandler)))
                    return null;
                return $"显式指定 EventType={evt.EventType} 时需要 () 或 (EventHandler)";
            }
            return CheckEventParameters(parameters);
        }

        static string CheckEventParameters(ParameterInfo[] parameters, bool allowPrimitive = false)
        {
            if (parameters.Length < 1 || parameters.Length > 2 ||
                (parameters.Length == 2 && parameters[1].ParameterType != typeof(EventHandler)))
                return "需要 (事件数据) 或 (事件数据, EventHandler)";
            var data = parameters[0].ParameterType;
            return data == typeof(EventHandler) || (!allowPrimitive && data.IsPrimitive) || data.IsByRef || data.IsPointer
                ? "首个参数必须是按值传递的非基元事件数据" : null;
        }

        static void CheckMember(MemberInfo member, Type type, HashSet<string> errors)
        {
            foreach (var evt in member.GetCustomAttributes<EventAttribute>(inherit: true))
            {
                string error = null;
                if (member is FieldInfo f && (f.IsLiteral || f.IsInitOnly))
                    error = "事件字段必须可赋值";
                else if (member is PropertyInfo p && (!p.CanWrite || p.GetIndexParameters().Length != 0))
                    error = "事件属性需要 setter，且不能是索引器";
                else if (type.IsValueType || type.ContainsGenericParameters)
                    error = "事件成员需要封闭的引用类型";
                else if (evt.EventType != null || evt.Parallel)
                    error = "事件成员由成员类型推断事件，且不支持 Parallel";
                if (error != null) errors.Add($"{member.DeclaringType?.FullName}.{member} — [Event] {error}");
            }
        }

        [Conditional(SSetting.CoreSetting.DebugEnableString)]
        internal static void CheckDynamicCallback(Delegate callback, MethodInfo invoke, ParameterInfo[] parameters, bool custom)
        {
            var error = invoke.ReturnType != typeof(void) && invoke.ReturnType != typeof(STask)
                ? "返回类型必须是 void 或 STask"
                : CheckEventParameters(parameters, allowPrimitive: !custom && !SSetting.CoreSetting.Debug);
            if (error != null)
                throw new ArgumentException($"{callback.GetType()} ({callback.Method}) — {error}", nameof(callback));
        }

        [Conditional(SSetting.CoreSetting.DebugEnableString)]
        internal static void CheckDynamicEventType(Type data)
        {
            if (data.IsPrimitive || data == typeof(EventHandler))
                throw new ArgumentException($"需要非基元事件数据类型，实际为 {data}");
        }
    }
}
