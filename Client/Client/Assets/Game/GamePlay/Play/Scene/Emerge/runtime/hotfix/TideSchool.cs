using UnityEngine;

namespace Emerge.Tide
{
    // All distances are in pond coordinates. Decisions read the previous tick's school.
    internal sealed class TideSchool
    {
        internal struct Fish
        {
            public Vector2 position, velocity;
            public float phase, size, lanternGlow;
            public bool golden;
        }

        internal readonly struct Reef
        {
            public readonly Vector2 center;
            public readonly float radius;
            public Reef(float x, float y, float r) { center = new Vector2(x, y); radius = r; }
        }

        internal const int Width = 1100, Height = 520, Count = 78;
        internal const float StepTime = 1f / 30f, LightRange = 220f, GateRadius = 69f;
        internal static readonly Reef[] Reefs = {
            new Reef(508, 252, 61), new Reef(681, 384, 49), new Reef(830, 222, 37)
        };
        internal static readonly Vector2[] Gates = {
            new Vector2(345, 332), new Vector2(685, 133), new Vector2(941, 357)
        };
        internal static readonly int[] Quotas = { 14, 23, 32 };
        internal readonly Fish[] fish = new Fish[Count];
        internal const int WakeSamples = 8;
        readonly Vector2[,] wakes = new Vector2[Count, WakeSamples];
        readonly Vector2[] nextVelocity = new Vector2[Count];
        readonly float[] nextGlow = new float[Count];
        int wakeHead, wakeTick;
        internal Vector2 Wake(int fishIndex, int age) =>
            wakes[fishIndex, (wakeHead + WakeSamples - age) % WakeSamples];
        internal int Gate { get; private set; }
        internal int Gathering { get; private set; }
        internal float Charge { get; private set; }
        internal float Elapsed { get; private set; }
        internal float Clock { get; private set; }
        internal bool Started { get; private set; }
        internal bool Complete => Gate == Gates.Length;

        internal readonly Vector2[] lanterns = new Vector2[3];
        internal int LanternCount { get; private set; }
        internal void ClearLanterns() => LanternCount = 0;

        // Follow the nearest lit stretch, looking ahead so fish pass intermediate lights.
        Vector2 Current(Vector2 position, Vector2 velocity)
        {
            if (LanternCount == 0) return default;
            Vector2 target = lanterns[LanternCount - 1];
            float distance = Vector2.Distance(position, target);
            for (int i = LanternCount - 1; i > 0; i--)
            {
                Vector2 start = lanterns[i - 1];
                Vector2 line = lanterns[i] - start;
                float length = line.magnitude;
                if (length < 1) continue;
                Vector2 direction = line / length;
                float along = Mathf.Clamp(Vector2.Dot(position - start, direction), 0, length);
                float gap = Vector2.Distance(position, start + direction * along);
                if (gap + 3 >= distance) continue;
                distance = gap;
                target = start + direction * Mathf.Min(length, along + 48);
            }
            float strength = Mathf.Clamp01(1 - distance / 112f);
            Vector2 desired = Vector2.ClampMagnitude((target - position) * 1.6f, 64);
            return (desired - velocity) * (strength * 2.8f);
        }

        internal Vector2 EchoCenter { get; private set; }
        internal float EchoTime { get; private set; } = -10;
        internal float EchoAge => Clock - EchoTime;
        internal bool Ring(Vector2 point)
        {
            foreach (var reef in Reefs)
                if (Vector2.Distance(point, reef.center) < reef.radius + 8) return false;
            Started = true;
            if (LanternCount > 0 && Vector2.Distance(point, lanterns[LanternCount - 1]) < 28)
                LanternCount--;
            if (LanternCount == lanterns.Length)
            {
                System.Array.Copy(lanterns, 1, lanterns, 0, LanternCount - 1);
                LanternCount--;
            }
            lanterns[LanternCount++] = point;
            if (EchoAge < 2.4f) return false;
            EchoCenter = point;
            EchoTime = Clock;
            return true;
        }

        internal void Reset()
        {
            var random = new System.Random(7261);
            ClearLanterns();
            Gate = Gathering = 0;
            wakeHead = wakeTick = 0;
            Charge = Clock = Elapsed = 0;
            Started = false;
            EchoTime = -10;
            for (int i = 0; i < Count; i++)
            {
                float angle = (float)random.NextDouble() * Mathf.PI * 2;
                float along = i / (Count - 1f);
                float spread = ((float)random.NextDouble() - .5f) * 64;
                float bend = along * 5.1f;
                fish[i] = new Fish {
                    position = new Vector2(45 + 243 * along + 10 * Mathf.Cos(angle), 241 + 61 * Mathf.Sin(bend) + spread),
                    velocity = new Vector2(23 + 7 * Mathf.Cos(angle), 15 * Mathf.Cos(bend)),
                    phase = angle, size = 0.8f + 0.42f * (float)random.NextDouble(),
                    golden = i % 7 == 0
                };
                for (int j = 0; j < WakeSamples; j++) wakes[i,j] = fish[i].position;
            }
        }

        internal void Step(bool lit, Vector2 light)
        {
            Clock += StepTime;
            Started |= lit;
            if (Started && !Complete) Elapsed += StepTime;
            for (int i = 0; i < Count; i++)
            {
                Fish f = fish[i];
                Vector2 center = default, alignment = default, separation = default;
                float weight = 0, neighborGlow = 0;
                for (int j = 0; j < Count; j++)
                {
                    if (i == j) continue;
                    Vector2 offset = fish[j].position - f.position;
                    float d2 = offset.sqrMagnitude;
                    if (d2 >= 84 * 84) continue;
                    float influence = (1 - d2 / (84 * 84)) * (fish[j].golden ? 2.8f : 1f);
                    center += offset * influence;
                    alignment += fish[j].velocity * influence;
                    weight += influence;
                    neighborGlow = Mathf.Max(neighborGlow, fish[j].lanternGlow * (1 - d2 / (84 * 84)));
                    if (d2 < 24 * 24)
                        separation -= offset * (1f - Mathf.Sqrt(d2) / 24f);
                }

                float turn = f.phase + Clock * .37f;
                Vector2 force = new Vector2(Mathf.Cos(turn), Mathf.Sin(turn * 1.21f)) * 8f;
                if (weight > .001f)
                    force += center * (1.7f / weight) + (alignment / weight - f.velocity) * 2.2f;
                force += separation * 6.4f;
                Vector2 toLight = light - f.position;
                bool tracking = lit && f.golden && toLight.sqrMagnitude < LightRange * LightRange;
                // The wake shows the same local neighborhood that steers this fish.
                float targetGlow = tracking ? 1f : neighborGlow * .84f;
                nextGlow[i] = Mathf.MoveTowards(f.lanternGlow, targetGlow, StepTime * (tracking ? 4f : 1.6f));
                if (tracking)
                {
                    // Golden koi circle the lantern, leaving room for one another at rest.
                    float angle = i * 2.4f + Clock * .72f;
                    Vector2 orbit = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * 21;
                    force += (Vector2.ClampMagnitude((toLight + orbit) * 2.6f, 88f) - f.velocity) * 5.5f;
                }
                else
                    force += f.velocity.normalized * 9f - f.velocity * .36f;

                if (!tracking) force += Current(f.position, f.velocity);

                // Each fish reacts only as the ripple passes its position.
                if (EchoAge < 1.1f)
                {
                    Vector2 inward = EchoCenter - f.position;
                    float band = 1f - Mathf.Abs(inward.magnitude - EchoAge * 195f) / 34f;
                    if (band > 0) force += inward.normalized * (220f * band);
                }
                foreach (Reef reef in Reefs)
                {
                    Vector2 ahead = f.position + f.velocity * .38f - reef.center;
                    float gap = ahead.magnitude - reef.radius;
                    if (gap < 26) force += ahead.normalized * ((26 - gap) * 4.7f);
                }
                const float margin = 44;
                force.x += 3f * (Mathf.Max(0, margin - f.position.x) - Mathf.Max(0, f.position.x - Width + margin));
                force.y += 3f * (Mathf.Max(0, margin - f.position.y) - Mathf.Max(0, f.position.y - Height + margin));
                nextVelocity[i] = Vector2.ClampMagnitude(f.velocity + Vector2.ClampMagnitude(force, 245) * StepTime, 91);
            }

            Gathering = 0;
            bool sampleWake = ++wakeTick % 3 == 0;
            if (sampleWake) wakeHead = (wakeHead + 1) % WakeSamples;
            for (int i = 0; i < Count; i++)
            {
                ref Fish f = ref fish[i];
                f.velocity = nextVelocity[i];
                f.lanternGlow = nextGlow[i];
                f.position += f.velocity * StepTime;
                foreach (Reef reef in Reefs)
                {
                    Vector2 offset = f.position - reef.center;
                    if (offset.sqrMagnitude >= reef.radius * reef.radius) continue;
                    Vector2 normal = offset.normalized;
                    f.position = reef.center + normal * reef.radius;
                    f.velocity -= normal * Mathf.Min(0, Vector2.Dot(normal, f.velocity));
                }
                f.position.x = Mathf.Clamp(f.position.x, 9, Width - 9);
                f.position.y = Mathf.Clamp(f.position.y, 9, Height - 9);
                if (sampleWake) wakes[i,wakeHead] = f.position;
                f.phase += StepTime * (1.7f + f.velocity.magnitude * .07f);
                if (!Complete && (f.position - Gates[Gate]).sqrMagnitude <= GateRadius * GateRadius) Gathering++;
            }
            if (Complete || !Started) return;
            Charge = Mathf.Clamp01(Charge + StepTime * (Gathering >= Quotas[Gate] ? .72f : -.52f));
            if (Charge < 1) return;
            Gate++;
            ClearLanterns();
            Charge = 0;
            Gathering = 0;
        }
    }
}
