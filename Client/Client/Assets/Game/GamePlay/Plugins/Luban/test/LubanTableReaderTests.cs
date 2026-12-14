using System.IO;
using Luban;
using NUnit.Framework;

public class LubanTableReaderTests
{
    [Test]
    public void ReadsRowsFromTheRequestedSourceWithIndependentCursors()
    {
        var writer = new ByteBuf();
        writer.WriteSize(1);
        writer.WriteInt(300);
        writer.WriteString("示例");
        var bytes = writer.CopyData();
        var readTable = LubanTableReader.FromBytes(name => name == "sample" ? bytes : null);

        var first = readTable("sample");
        Assert.AreEqual(1, first.ReadSize());
        var second = readTable("sample");
        Assert.AreEqual(300, first.ReadInt());
        Assert.AreEqual("示例", first.ReadString());
        Assert.IsTrue(first.Empty);
        Assert.AreEqual(1, second.ReadSize());
        Assert.AreEqual(300, second.ReadInt());
    }

    [Test]
    public void EmptyTableDecodesAsZeroRowsAndMissingTableReportsItsName()
    {
        var readTable = LubanTableReader.FromBytes(name => name == "empty" ? new byte[] { 0 } : null);

        var empty = readTable("empty");
        Assert.AreEqual(0, empty.ReadSize());
        Assert.IsTrue(empty.Empty);
        var error = Assert.Throws<FileNotFoundException>(() => readTable("missing"));
        Assert.AreEqual("missing", error.FileName);
    }
}
