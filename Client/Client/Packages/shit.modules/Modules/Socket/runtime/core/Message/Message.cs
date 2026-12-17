using ProtoBuf;

public abstract class Message : IExtensible
{
    public long rpc { get; set; }
    public long actorId { get; set; }
    public string error { get; set; }

    private IExtension __pbn__extensionData;
    public IExtension GetExtensionObject(bool createIfMissing) => Extensible.GetExtensionObject(ref __pbn__extensionData, createIfMissing);
}