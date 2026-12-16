using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

public static partial class Util
{
    static Util()
    {
        int seed = Environment.TickCount ^ Guid.NewGuid().GetHashCode();
        random = new Random(seed);
    }
    static Random random;

    public static long ToUtc(DateTime time)
    {
        TimeSpan ts = time - DateTime.UnixEpoch.ToLocalTime();
        return (long)ts.TotalMilliseconds;
    }
    public static DateTime ToDateTime(long utc)
    {
        DateTime t = DateTime.UnixEpoch.ToLocalTime();
        return t.AddMilliseconds(utc);
    }
    public static int RandomInt() => random.Next();
    public static int RandomInt(int min, int max) => random.Next(min, max);
    public static float RandomFloat(float min, float max) => min + (max - min) * RandomFloat01();
    public static float RandomFloat01() => (float)random.NextDouble();
    public static long RandomLong() => (((long)random.Next()) << 32) | (random.Next() & 0xffffffff);
}
