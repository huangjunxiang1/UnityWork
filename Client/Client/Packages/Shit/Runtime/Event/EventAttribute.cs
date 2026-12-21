using System;

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = true)]
public sealed class EventAttribute : SAttribute
{
    public int Order { get; }
    public Type EventType { get; }
    public int Channel { get; set; }

    public EventAttribute(int order = 0) => Order = order;

    public EventAttribute(Type eventType, int order = 0) : this(order)
    {
        EventType = eventType;
    }

    public static readonly EventAttribute Default = new();
}