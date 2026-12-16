using System;
using System.Collections.Generic;
using System.Reflection;

public static class MessageParser
{
    sealed class Registry
    {
        internal readonly Dictionary<Type, MessageAttribute> Messages = new();
        internal readonly Dictionary<int, Type> Commands = new();
    }

    static volatile Registry registry = new();

    public static void Parse(List<Type> types)
    {
        var next = new Registry();
        foreach (var type in types)
        {
            if (type.IsAbstract || !typeof(Message).IsAssignableFrom(type)) continue;
            var descriptor = type.GetCustomAttribute<MessageAttribute>(false);
            if (descriptor == null) continue;
            if (next.Commands.TryGetValue(descriptor.cmd, out var other))
                throw new InvalidOperationException($"Duplicate command {descriptor.cmd}: {other} and {type}.");
            next.Messages.Add(type, descriptor);
            next.Commands.Add(descriptor.cmd, type);
        }
        registry = next;
    }

    public static int GetCMDCode(Type type) =>
        registry.Messages.TryGetValue(type, out var descriptor) ? descriptor.cmd :
            throw new InvalidOperationException($"Unregistered message: {type}.");

    public static Type GetCMDType(int cmd) =>
        registry.Commands.TryGetValue(cmd, out var type) ? type :
            throw new InvalidOperationException($"Unknown command: {cmd}.");

    public static Type GetResponseType(Type request) =>
        registry.Messages.TryGetValue(request, out var descriptor) ? descriptor.ResponseType : null;
}
