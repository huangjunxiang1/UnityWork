using System.IO;
using ProtoBuf;

public abstract class ProtobufMessage : Message, IExtensible
{
    private IExtension extensionData;

    public IExtension GetExtensionObject(bool createIfMissing) =>
        Extensible.GetExtensionObject(ref extensionData, createIfMissing);

    public sealed override void Write(Stream stream) =>
        Serializer.NonGeneric.Serialize(stream, this);

    public sealed override void Read(Stream stream) =>
        Serializer.NonGeneric.Deserialize(GetType(), stream, this);
}
