using Event;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

static class MessageLog
{
    static JsonSerializerSettings settings = new JsonSerializerSettings
    {
        Formatting = Formatting.Indented,
        ReferenceLoopHandling = ReferenceLoopHandling.Ignore, // 处理循环引用
        Converters = UnityMathematicsJsonConverter.Converters,
    };
    [Conditional(SSetting.CoreSetting.DebugEnableString)]
    public static void Print(string format, object o)
    {
        if (o == null)
        {
            Loger.Log(string.Format(format, "null"));
            return;
        }
        var str = string.Empty;
        try { str = JsonConvert.SerializeObject(o, settings); }
        catch (Exception ex) { Loger.Error(ex); }
        Loger.Log(string.Format(format, str.ToString()));
    }
    [Conditional(SSetting.CoreSetting.DebugEnableString)]
    public static void Print(object o)
    {
        if (o == null)
        {
            Loger.Log("null");
            return;
        }
        var str = string.Empty;
        try { str = JsonConvert.SerializeObject(o, settings); }
        catch (Exception ex) { Loger.Error(ex); }
        Loger.Log(str.ToString());
    }

    [Event]
    static void EC_MessageQueued(EC_MessageQueued e)
    {
        MessageLog.Print($"<Color=#FF0000>发送消息</Color> msg:[{e.message.GetType().Name}]  content:\n{{0}}", e.message);
    }
    [Event]
    static void EC_MessageReceived(EC_MessageReceived e)
    {
        MessageLog.Print($"<Color=#00FF00>收到消息</Color> msg:[{e.message.GetType().Name}]  content:\n{{0}}", e.message);
    }
}
