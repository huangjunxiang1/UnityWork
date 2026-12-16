using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using ProtoBuf;

public enum CommandFormat { Int32, LegacyInt16 }

internal static class MessageCodec
{
    // Little endian: length excluding itself, checksum, command, rpc, actorId,
    // UTF-8 error byte count, error bytes, protobuf payload.
    internal const int MaxLength = ushort.MaxValue;
    static readonly UTF8Encoding Utf8 = new(false, true);

    internal static int FrameLength(byte[] buffer) => BinaryPrimitives.ReadUInt16LittleEndian(buffer) + 2;
    internal static int HeaderSize(CommandFormat format) => format == CommandFormat.Int32 ? 25 : 23;

    internal static byte[] Encode(Message message, CommandFormat format, int limit)
    {
        int cmd = MessageParser.GetCMDCode(message.GetType());
        int header = HeaderSize(format);
        int errorLength = Utf8.GetByteCount(message.error ?? "");
        if (header + errorLength > limit) throw new InvalidDataException("Error text exceeds packet limit.");
        using var stream = new MemoryStream();
        stream.Position = header + errorLength;
        Serializer.NonGeneric.Serialize(stream, message);
        if (stream.Position > limit) throw new InvalidDataException($"Packet exceeds {limit} bytes.");
        stream.SetLength(stream.Position);
        byte[] packet = stream.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(packet, (ushort)(packet.Length - 2));
        if (format == CommandFormat.Int32)
            BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(3), cmd);
        else
            BinaryPrimitives.WriteInt16LittleEndian(packet.AsSpan(3), checked((short)cmd));
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(header - 18), message.rpc);
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(header - 10), message.actorId);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(header - 2), (ushort)errorLength);
        if (errorLength > 0) Utf8.GetBytes(message.error, 0, message.error.Length, packet, header);
        packet[2] = Checksum(packet, packet.Length);
        return packet;
    }

    static byte Checksum(byte[] bytes, int length)
    {
        int sum = 0;
        for (int i = 3; i < length; i++) sum += bytes[i];
        return unchecked((byte)-sum);
    }

    internal static Message Decode(byte[] buffer, int count, CommandFormat format)
    {
        int header = HeaderSize(format);
        if (count < header || count > buffer.Length || count != FrameLength(buffer))
            throw new InvalidDataException($"Invalid packet length: {count}.");
        if (buffer[2] != Checksum(buffer, count)) throw new InvalidDataException("Invalid checksum.");
        int cmd = format == CommandFormat.Int32
            ? BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(3))
            : BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(3));
        int errorLength = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(header - 2));
        int offset = header + errorLength;
        if (offset > count) throw new InvalidDataException("Invalid error text length.");
        using var payload = new MemoryStream(buffer, offset, count - offset, false);
        var message = (Message)Serializer.NonGeneric.Deserialize(MessageParser.GetCMDType(cmd), payload);
        message.rpc = BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(header - 18));
        message.actorId = BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(header - 10));
        message.error = Utf8.GetString(buffer, header, errorLength);
        return message;
    }
}
