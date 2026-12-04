using System.IO;
using Luban;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

public class LubanTableTests
{
    private static ByteBuf Load(string directory, string table)
    {
        var path = Path.Combine(Application.dataPath, "Res/Config/raw/Tabs", directory, table + ".bytes");
        return new ByteBuf(File.ReadAllBytes(path));
    }

    [Test]
    public void ManagedTableModesAndIndexes()
    {
        var tables = new cfg.Tables(name => Load("Bytes", name));
        Assert.AreEqual(101, tables.Tbtest.Id);
        Assert.AreEqual(1000, tables.Tbtest2.Get(1000).Id);
        Assert.IsNull(tables.Tbtest2.GetOrDefault(-1));
        Assert.AreEqual(1001, tables.Tbtest3.DataList[0].Id);
        Assert.AreEqual(1002, tables.Tbtest3.DataList[1].Id);
        Assert.AreEqual(102, tables.TbRegionTier.Get(1, 2).Id);
        Assert.AreEqual(103, tables.TbRegionTier.Get(2, 1).Id);
        Assert.IsNull(tables.TbRegionTier.Get(2, 2));
        Assert.AreSame(tables.TbLookup.GetById(102), tables.TbLookup.GetByCode(730));
        Assert.IsNull(tables.TbLookup.GetByCode(-1));
        Assert.AreEqual(4, tables.TbByCode.DataList.Count);
        Assert.AreEqual(104, tables.TbByCode.GetByCode(560).Id);
        Assert.IsEmpty(tables.TbEmpty.DataList);
    }

    [Test]
    public void ManagedFieldsAndReferences()
    {
        var tables = new cfg.Tables(name => Load("Bytes", name));
        var first = tables.Tbtest2.Get(1000);
        var second = tables.Tbtest2.Get(1002);
        Assert.IsTrue(first.DemoEnabled);
        Assert.AreEqual(7, first.DemoLevel);
        Assert.AreEqual(-12, first.DemoShortValue);
        Assert.AreEqual(123456789012L, first.DemoScore);
        Assert.AreEqual(1.25f, first.DemoSpeed);
        Assert.AreEqual(0.125d, first.DemoRatio);
        Assert.AreEqual("第一行\n第二行", first.DemoEscaped);
        Assert.AreEqual("item.des1001", first.DemoDesc);
        Assert.AreEqual(86400L, second.DemoDate - first.DemoDate);
        Assert.AreEqual(0, first.DemoOptional);
        Assert.IsNull(second.DemoOptional);
        Assert.AreEqual(cfg.DemoQuality.Rare, first.DemoQuality);
        Assert.AreEqual(cfg.DemoAccess.Read | cfg.DemoAccess.Write, first.DemoAccess);
        Assert.AreEqual(20, ((cfg.DemoCoins)first.DemoReward).Amount);
        Assert.AreEqual(1002, ((cfg.DemoItem)second.DemoReward).ItemId);
        Assert.AreSame(second, first.DemoRef_Ref);
        Assert.AreSame(first, second.DemoRef_Ref);
        CollectionAssert.AreEqual(new[] { second, first }, first.DemoRefs_Ref);
        CollectionAssert.AreEqual(new[] { 8, 9, 8 }, first.DemoItems);
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, first.DemoLevels);
        CollectionAssert.AreEquivalent(new[] { 8, 9 }, first.DemoTags);
        Assert.IsEmpty(second.DemoItems);
        Assert.AreEqual(2.5f, first.DemoWeights[20]);
        Assert.AreEqual(new float3(6, 7, 8), first.DemoCache[5]);
        Assert.AreEqual(new float3(4, 5, 6), first.DemoPoints[1]);
        Assert.AreEqual(new int4(1, 2, 3, 4), first.V5[7]);
        Assert.AreEqual(9, first.DemoStats.C[0]);
        Assert.AreEqual(new float2(1.25f, 2.5f), first.DemoFloat2);
        Assert.AreEqual(new float3(1.25f, 2.5f, 3.75f), first.DemoFloat3);
        Assert.AreEqual(new float4(1.25f, 2.5f, 3.75f, 4.5f), first.DemoFloat4);
        Assert.AreEqual(new int2(1, -2), first.DemoInt2);
        Assert.AreEqual(new int3(1, -2, 3), first.DemoInt3);
        Assert.AreEqual(new int4(1, -2, 3, -4), first.DemoInt4);
        Assert.AreEqual(new bool2(true, false), first.DemoBool2);
        Assert.AreEqual(new bool3(true, false, true), first.DemoBool3);
        Assert.AreEqual(new bool4(true, false, true, false), first.DemoBool4);
        Assert.AreEqual(new double2(1.25, 2.5), first.DemoDouble2);
        Assert.AreEqual(new double3(1.25, 2.5, 3.75), first.DemoDouble3);
        Assert.AreEqual(new double4(1.25, 2.5, 3.75, 4.5), first.DemoDouble4);
        Assert.AreEqual(quaternion.identity, first.DemoRotation);
    }

    [Test]
    public void NativeTableModesAndFields()
    {
        var tables = new Native.Tables(name => Load("Native", name));
        try
        {
            Assert.AreEqual(101, tables.Tbtest.Data.Id);
            Assert.AreEqual(1001, tables.Tbtest3.DataList[0].Id);
            Assert.AreEqual(1002, tables.Tbtest3.DataList[1].Id);
            Assert.AreEqual(102, tables.TbRegionTier.Get(1, 2).Id);
            Assert.AreEqual(103, tables.TbRegionTier.Get(2, 1).Id);
            Assert.AreEqual(0, tables.TbRegionTier.Get(2, 2).Id);
            Assert.AreEqual(730, tables.TbLookup.GetById(102).Code);
            Assert.AreEqual(102, tables.TbLookup.GetByCode(730).Id);
            Assert.AreEqual(0, tables.TbLookup.GetByCode(-1).Id);
            Assert.AreEqual(104, tables.TbByCode.GetByCode(560).Id);
            Assert.AreEqual(0, tables.TbEmpty.DataList.Length);

            var row = tables.Tbtest2.Get(1000);
            Assert.AreEqual(10, row.DemoNativeTag);
            Assert.AreEqual(Native.DemoQuality.Rare, row.DemoQuality);
            Assert.AreEqual(Native.DemoAccess.Read | Native.DemoAccess.Write, row.DemoAccess);
            Assert.AreEqual(new float4(1, 2, 3, 4), row.DemoPosition4);
            Assert.AreEqual(new float3(4, 5, 6), row.DemoPoints[1]);
            Assert.AreEqual(new int2(3, 4), row.V6[1]);
            Assert.AreEqual(new int4(1, 2, 3, 4), row.V5[7]);
            Assert.AreEqual(new float3(6, 7, 8), row.DemoCache[5]);
            Assert.IsTrue(row.DemoTags.Contains(9));
            Assert.AreEqual(3, row.DemoLevels.Length);
            Assert.AreEqual(9, row.DemoStats.C[0]);
            Assert.AreEqual(0, tables.Tbtest2.Get(1002).DemoCache.Count);
        }
        finally
        {
            tables.Dispose();
        }
    }

    [TestCase(0)]
    [TestCase(2)]
    public void SingletonRejectsWrongRowCount(int count)
    {
        var bytes = new[] { (byte)count };
        Assert.Throws<SerializationException>(() => new cfg.Tbtest(new ByteBuf(bytes)));
        Assert.Throws<SerializationException>(() => new Native.Tbtest(new ByteBuf(bytes)));
    }
}
