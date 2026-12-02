using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

[Serializable]
public class RPCArgs
{
    public string verifyCode = "";
}

internal static class RPCArgumentTypes
{
    public static readonly Type[] All = new[] { typeof(RPCArgs) }.Concat(TypeCache.GetTypesDerivedFrom<RPCArgs>()
        .Where(t => !t.IsAbstract && !t.ContainsGenericParameters && t.GetConstructor(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null) != null)
        .OrderBy(Id, StringComparer.Ordinal)).ToArray();

    static readonly Dictionary<string, Type> byId = All.ToDictionary(Id, StringComparer.Ordinal);
    public static string Id(Type type) => type.FullName + ", " + type.Assembly.GetName().Name;
    public static Type Find(string id) => id != null && byId.TryGetValue(id, out var type) ? type : null;
    public static Type Resolve(string id) => Find(id)
        ?? throw new JsonSerializationException($"找不到 RPC 参数类型 {id}");
    public static RPCArgs Create(Type type) => (RPCArgs)Activator.CreateInstance(type, true);

    public static IEnumerable<FieldInfo> Fields(Type type, bool checkpoint = false)
    {
        if (type != typeof(RPCArgs))
            foreach (var field in Fields(type.BaseType, checkpoint)) yield return field;
        foreach (var field in type.GetFields(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            if (!field.IsInitOnly && !field.IsNotSerialized && !field.IsDefined(typeof(JsonIgnoreAttribute)) &&
                (field.IsPublic || field.IsDefined(typeof(SerializeField)) || (checkpoint && field.IsDefined(typeof(DataMemberAttribute)))))
                yield return field;
    }

    public static JToken Token(object value) => value == null ? JValue.CreateNull() : JToken.FromObject(value);

    public static JObject Write(RPCArgs args, bool checkpoint = false)
    {
        var data = new JObject();
        foreach (var field in Fields(args.GetType(), checkpoint))
            data.Add(field.Name, Token(field.GetValue(args)));
        return data;
    }

    public static object ConvertField(FieldInfo field, JToken token)
    {
        try
        {
            return token.ToObject(field.FieldType, JsonSerializer.Create(new JsonSerializerSettings
            {
                TypeNameHandling = TypeNameHandling.None, MetadataPropertyHandling = MetadataPropertyHandling.Ignore
            }));
        }
        catch (Exception e) { throw new JsonSerializationException($"字段 {field.Name} 需要 {field.FieldType.Name} 类型的值", e); }
    }

    public static RPCArgs Read(Type type, JObject data, bool checkpoint = false)
    {
        var args = Create(type);
        foreach (var field in Fields(type, checkpoint))
        {
            if (!data.TryGetValue(field.Name, out var value))
            {
                string legacy = checkpoint ? field.GetCustomAttribute<DataMemberAttribute>()?.Name : null;
                if (legacy == null || !data.TryGetValue(legacy, out value)) continue;
            }
            field.SetValue(args, ConvertField(field, value));
        }
        return args;
    }

    // Older pages and checkpoints named the build job and used a shared parameter type.
    public static Type LegacyGroup(string oldName, Type savedType)
    {
        return Array.Find(All, t => t.FullName == oldName && (savedType == null || t.BaseType == savedType))
            ?? savedType ?? typeof(RPCArgs);
    }
}

// Persist the concrete page type without allowing JSON to instantiate arbitrary CLR types.
internal sealed class RPCArgsConverter : JsonConverter
{
    public override bool CanConvert(Type type) => typeof(RPCArgs).IsAssignableFrom(type);
    public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
    {
        var args = (RPCArgs)value;
        new JObject { ["type"] = RPCArgumentTypes.Id(args.GetType()), ["fields"] = RPCArgumentTypes.Write(args) }.WriteTo(writer);
    }
    public override object ReadJson(JsonReader reader, Type type, object existing, JsonSerializer serializer)
    {
        var item = JObject.Load(reader);
        return RPCArgumentTypes.Read(RPCArgumentTypes.Resolve((string)item["type"]),
            item["fields"] as JObject ?? throw new JsonSerializationException("RPC 参数缺少字段对象"));
    }
}
