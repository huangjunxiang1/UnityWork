using System;
using System.IO;
using Luban;

public static class LubanTableReader
{
    public static Func<string, ByteBuf> FromBytes(Func<string, byte[]> readBytes)
    {
        if (readBytes == null)
            throw new ArgumentNullException(nameof(readBytes));

        return name =>
        {
            var bytes = readBytes(name);
            if (bytes == null)
                throw new FileNotFoundException($"找不到 Luban 表 {name}", name);
            return new ByteBuf(bytes);
        };
    }
}
