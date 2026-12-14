using System;
using Event;

public static class LubanTables
{
    [Event(-99)]
    static void OnGamePreview(EC_GamePreview e)
    {
        Load((format, name) => AssetPackages.LoadRaw($"Module_Luban_{format}_{name}"));
    }

    public static void Load(Func<string, string, byte[]> readTable)
    {
        var managed = new cfg.Tables(LubanTableReader.FromBytes(name => readTable("Bytes", name)));
        var native = new Native.Tables(LubanTableReader.FromBytes(name => readTable("Native", name)));
        TabM.Init(native);
        TabL.Init(managed);
    }

    [Event(1)]
    static void OnGameQuit(EC_QuitGame e)
    {
        TabM.Dispose();
        TabL.Init(null);
    }
}
