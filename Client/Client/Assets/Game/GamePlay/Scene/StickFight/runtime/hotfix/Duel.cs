using UnityEngine;
using static UnityEngine.Mathf;

namespace StickFight
{
    internal sealed class Duel
    {
        internal enum Move { Idle, Jab, Hook, Finish, Kick, Dash }
        internal sealed class Fighter
        {
            public float x, speed, recoil, stun, elapsed, wind, recovery, cooldown, flash, stride;
            public int face, hp, maxHp;
            public Move move;
            public bool connected, resolved;
            public bool Heavy => move == Move.Kick || move == Move.Finish;
            public bool Evading => move == Move.Dash && elapsed < .205f;
            public float Reach => Heavy ? 184 : 146;
            public Fighter(float x, int face, int hp)
            {
                this.x = x;
                this.face = face;
                this.hp = maxHp = hp;
            }
        }

        public Fighter player, enemy;
        public int round, combo;
        public float freeze, counter, delay, clock, comboTime;
        public bool Ended => player.hp == 0 || enemy.hp == 0 && round == 3;
        public System.Action<Fighter, int> impact;
        public System.Action<Fighter> swing;
        public System.Action evade;
        Move buffered;
        float bufferTime, think;
        int sequence, dashDir;

        public Duel() => Restart();
        public void Restart()
        {
            round = combo = sequence = 0;
            player = new Fighter(408, 1, 100);
            Next();
        }

        void Next()
        {
            round++;
            enemy = new Fighter(880, -1, 60 + 20 * round);
            player.x = 408;
            player.hp = Min(100, player.hp + 25);
            player.move = buffered = Move.Idle;
            player.face = 1;
            player.cooldown = player.speed = player.recoil = player.stun = 0;
            combo = 0;
            comboTime = counter = freeze = delay = 0;
            think = .52f;
        }

        public void Queue(Move move)
        {
            if (delay > 0 || Ended) return;
            if (buffered == Move.Dash && bufferTime > 0) return;
            buffered = move;
            bufferTime = .19f;
        }

        void Begin(Fighter f, Fighter target, Move move)
        {
            f.face = target.x >= f.x ? 1 : -1;
            f.move = move;
            f.elapsed = f.speed = 0;
            f.connected = f.resolved = false;
            f.wind = move switch { Move.Jab => .066f, Move.Hook => .086f, Move.Finish => .125f, _ => .18f };
            if (f == enemy) f.wind += .32f - .054f * round;
            else if (counter > 0) f.wind *= .52f;
            f.recovery = f.Heavy ? .34f : .22f;
            if (f == player || move == Move.Dash) swing?.Invoke(f);
        }

        void Control(float dir)
        {
            var p = player;
            if (bufferTime <= 0 || p.stun > 0 || p.move == Move.Dash) return;
            bool free = p.move == Move.Idle;
            if (buffered == Move.Dash && p.cooldown <= 0 && (free || p.connected || p.resolved))
            {
                Begin(p, enemy, Move.Dash);
                dashDir = dir == 0 ? p.face : (int)Sign(dir);
                p.cooldown = .74f;
                p.recoil = 0;
            }
            else if (buffered != Move.Dash && (free || p.connected && !p.Heavy && p.elapsed >= p.wind + .075f))
            {
                var move = buffered;
                if (move == Move.Jab && comboTime > 0)
                    move = combo % 3 == 1 ? Move.Hook : combo % 3 == 2 ? Move.Finish : Move.Jab;
                Begin(p, enemy, move);
            }
            else return;
            bufferTime = 0;
        }

        public void Tick(float dt, float dir)
        {
            if (freeze > 0) { freeze -= dt; return; }
            clock += dt;
            if (Ended || delay > 0)
            {
                delay = Max(0, delay - dt);
                if (!Ended && delay <= 0) Next();
                return;
            }
            var p = player;
            var e = enemy;
            if ((comboTime -= dt) <= 0) combo = 0;
            counter -= dt;
            Control(dir);
            bufferTime -= dt;
            think -= dt;
            float gap = Abs(p.x - e.x);
            float ai = 0;
            if (e.move == Move.Idle && e.stun <= 0)
            {
                if (think <= 0 && gap < 158)
                {
                    Begin(e, p, (++sequence % 3 == 0 || gap > 138) ? Move.Kick : Move.Jab);
                    think = e.wind + e.recovery + .58f - round * .15f;
                }
                else if (gap > 126) ai = Sign(p.x - e.x);
                else if (think > .24f && gap < 100) ai = -Sign(p.x - e.x);
            }
            Advance(p, e, dir, dt);
            Advance(e, p, ai, dt);
            if (p.move != Move.Dash && Abs(e.x - p.x) < 76)
            {
                float sign = Sign(e.x - p.x);
                float center = Clamp((e.x + p.x) * .5f, 108, 1172);
                p.x = center - sign * 38;
                e.x = center + sign * 38;
            }
            Hit(p, e);
            if (e.hp > 0) Hit(e, p);
        }

        void Advance(Fighter f, Fighter target, float dir, float dt)
        {
            f.stun = Max(0, f.stun - dt);
            f.flash -= dt;
            f.cooldown -= dt;
            if (f == enemy && f.move != Move.Idle && f.elapsed < f.wind && f.elapsed + dt >= f.wind)
                swing?.Invoke(f);
            f.elapsed += dt;
            float travel = 0;
            if (f.move == Move.Dash)
            {
                travel = dashDir * 1850 * Max(0, 1 - f.elapsed / .245f);
                if (f.elapsed >= .245f) f.move = Move.Idle;
            }
            else if (f.move != Move.Idle)
            {
                if (f.elapsed > f.wind - .085f && f.elapsed < f.wind && Abs(f.x - target.x) > 85)
                    travel = f.face * (f.Heavy ? 740 : 490);
                if (f.elapsed >= f.wind + f.recovery) f.move = Move.Idle;
            }
            else if (f.stun <= 0)
            {
                f.face = target.x >= f.x ? 1 : -1;
                f.speed = MoveTowards(f.speed, dir * (f == player ? 485 : 148 + round * 42), dt * 5600);
                travel = f.speed;
                f.stride += Abs(travel) * dt * .033f;
            }
            f.x = Clamp(f.x + (travel + f.recoil) * dt, 70, 1210);
            f.recoil *= Exp(-10 * dt);
        }

        void Hit(Fighter a, Fighter b)
        {
            if (a.move == Move.Idle || a.move == Move.Dash || a.resolved || a.elapsed < a.wind) return;
            
            float distance = (b.x - a.x) * a.face;
            if (a.elapsed > a.wind + .064f) { a.resolved = true; return; }
            if (b.Evading && Abs(distance) < a.Reach + 60)
            {
                a.resolved = true;
                counter = .68f;
                freeze = .055f;
                evade?.Invoke();
                return;
            }
            if (distance < 0 || distance > a.Reach) return;
            a.resolved = a.connected = true;
            int damage = a.move == Move.Kick ? 26 : a.Heavy ? 21 : 10;
            if (a == player)
            {
                if (counter > 0) damage += 16;
                counter = 0;
                combo++;
                comboTime = .66f;
            }
            else { damage = a.Heavy ? 17 : 10; combo = 0; }
            b.hp = Max(0, b.hp - damage);
            b.move = Move.Idle;
            b.speed = 0;
            b.stun = a.Heavy ? .39f : .235f;
            b.flash = .082f;
            b.recoil = a.face * (a.Heavy ? 1620 : 370);
            freeze = b.hp == 0 ? .145f : a.Heavy ? .092f : .052f;
            if (b.hp == 0) delay = 1.18f;
            impact?.Invoke(a, damage);
        }
    }
}
