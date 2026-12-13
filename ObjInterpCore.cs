// ObjInterpCore.cs - pure interpolation logic (no game dependencies) used by ObjInterp.cs.
//
// Called once per object per 60 Hz tick with the object's CURRENT logic position (or rotation). The logic side only changes
// the value on some ticks (every 2nd tick for objects driven by the throttled 30 Hz loop). The core notices when the value
// changes, remembers the previous value and shows a blend of previous -> current over `Period` ticks:
//   tick of change : alpha = 1/Period        (e.g. 0.5)
//   next tick      : alpha = 2/Period = 1.0
// Objects whose value changes on consecutive ticks (the player, anything already updated at 60 Hz) are shown unchanged.
// Large jumps (teleports, spawns) snap.
using System;
using System.Collections.Generic;

namespace SaGa60Anim
{
    public sealed class ObjInterpCore
    {
        public int Period = 2;                    // ticks between logic updates
        public float JumpThreshold = 150f;        // distance (or radians for angles) above which a change is a snap, not a move
        public bool Angles;                       // components are radians, blend along the shortest arc
        public long Snaps, Blends, Passthrough;
        public float MaxStep;                     // largest per-change step seen (for tuning JumpThreshold)

        sealed class State
        {
            public float[] Prev = new float[3], Cur = new float[3];
            public long ChangedTick = long.MinValue / 2, PrevChangedTick = long.MinValue / 2;
            public bool Fast;
        }
        readonly Dictionary<int, State> states = new Dictionary<int, State>();

        public void Invalidate(int id) { states.Remove(id); }
        public void Clear() { states.Clear(); }

        const float Pi = 3.14159274f, TwoPi = 6.28318548f;
        public static float Wrap(float d) { while (d > Pi) d -= TwoPi; while (d < -Pi) d += TwoPi; return d; }

        float Dist(float[] a, float[] b)
        {
            float s = 0;
            for (int i = 0; i < 3; i++) { float d = a[i] - b[i]; if (Angles) d = Wrap(d); s += d * d; }
            return (float)Math.Sqrt(s);
        }

        /// <summary>cur = the logic value this tick (3 floats). Writes the value to display into outv.</summary>
        public void Evaluate(int id, long tick, float[] cur, float[] outv)
        {
            State st;
            if (!states.TryGetValue(id, out st))
            {
                st = new State(); states[id] = st;
                Array.Copy(cur, st.Cur, 3); Array.Copy(cur, st.Prev, 3);
                Array.Copy(cur, outv, 3); return;
            }
            bool changed = false;
            for (int i = 0; i < 3; i++) if (cur[i] != st.Cur[i]) { changed = true; break; }
            if (changed)
            {
                float step = Dist(cur, st.Cur);
                if (step > MaxStep) MaxStep = step;
                if (step > JumpThreshold)
                {
                    Snaps++;
                    Array.Copy(cur, st.Cur, 3); Array.Copy(cur, st.Prev, 3);
                    st.ChangedTick = st.PrevChangedTick = long.MinValue / 2; st.Fast = false;
                    Array.Copy(cur, outv, 3); return;
                }
                Array.Copy(st.Cur, st.Prev, 3); Array.Copy(cur, st.Cur, 3);
                st.PrevChangedTick = st.ChangedTick; st.ChangedTick = tick;
                st.Fast = (st.ChangedTick - st.PrevChangedTick) <= 1;
            }
            if (st.Fast || Period <= 1) { Passthrough++; Array.Copy(st.Cur, outv, 3); return; }
            long since = tick - st.ChangedTick;
            float a = (since + 1f) / Period; if (a > 1f) a = 1f; if (a < 0f) a = 0f;
            for (int i = 0; i < 3; i++)
            {
                float d = st.Cur[i] - st.Prev[i];
                if (Angles) d = Wrap(d);
                outv[i] = st.Prev[i] + d * a;
            }
            Blends++;
        }
    }
}
