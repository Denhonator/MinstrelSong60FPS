// PoseInterpCore.cs - pure blending logic for skeleton poses (no game dependencies).
// One instance per component kind. Same idea as ObjInterpCore, but with 3 or 4 floats and three blend modes:
//   Linear : translation / scale
//   Euler  : rotation as 3 angles in radians, blended along the shortest arc
//   Quat   : rotation as xyzw quaternion, nlerp with hemisphere correction
// Evaluate() is called once per tick with the CURRENT logic value. A change of the value is a logic update;
// the display goes previous -> current over `Period` ticks (half way on the update tick, full value on the next).
// Values that change on consecutive ticks are shown unchanged.
using System;
using System.Collections.Generic;

namespace SaGa60Anim
{
    public enum PoseMode { Linear, Euler, Quat }

    public sealed class PoseInterpCore
    {
        public int Period = 2;
        public long Blends, Passthrough, Pruned;

        sealed class State
        {
            public float[] Prev = new float[4], Cur = new float[4], Shown = new float[4];
            public long ChangedTick = long.MinValue / 2, PrevChangedTick = long.MinValue / 2, SeenTick;
            public bool Fast;
        }
        readonly Dictionary<long, State> states = new Dictionary<long, State>();
        public int Count { get { return states.Count; } }

        const float Pi = 3.14159274f, TwoPi = 6.28318548f;
        static float Wrap(float d) { while (d > Pi) d -= TwoPi; while (d < -Pi) d += TwoPi; return d; }

        /// <summary>Returns true when outv differs from what was shown for this key last time (the caller must then make the
        /// engine rebuild the matrix for it).</summary>
        public bool Evaluate(long key, long tick, PoseMode mode, int n, float[] cur, float[] outv)
        {
            State st;
            if (!states.TryGetValue(key, out st))
            {
                st = new State(); states[key] = st;
                Array.Copy(cur, st.Cur, n); Array.Copy(cur, st.Prev, n); Array.Copy(cur, st.Shown, n);
                st.SeenTick = tick; Array.Copy(cur, outv, n); return false;
            }
            st.SeenTick = tick;
            bool changed = false;
            for (int i = 0; i < n; i++) if (cur[i] != st.Cur[i]) { changed = true; break; }
            if (changed)
            {
                Array.Copy(st.Cur, st.Prev, n); Array.Copy(cur, st.Cur, n);
                if (mode == PoseMode.Quat)
                {
                    float dot = 0; for (int i = 0; i < n; i++) dot += st.Prev[i] * st.Cur[i];
                    if (dot < 0) for (int i = 0; i < n; i++) st.Prev[i] = -st.Prev[i];   // take the short way round
                }
                st.PrevChangedTick = st.ChangedTick; st.ChangedTick = tick;
                st.Fast = (st.ChangedTick - st.PrevChangedTick) <= 1;
            }
            if (st.Fast || Period <= 1) { Passthrough++; Array.Copy(st.Cur, outv, n); }
            else
            {
                float a = (tick - st.ChangedTick + 1f) / Period; if (a > 1f) a = 1f; if (a < 0f) a = 0f;
                if (a >= 1f) Array.Copy(st.Cur, outv, n);
                else
                {
                    for (int i = 0; i < n; i++)
                    {
                        float d = st.Cur[i] - st.Prev[i];
                        if (mode == PoseMode.Euler) d = Wrap(d);
                        outv[i] = st.Prev[i] + d * a;
                    }
                    if (mode == PoseMode.Quat)
                    {
                        float len = 0; for (int i = 0; i < n; i++) len += outv[i] * outv[i];
                        len = (float)Math.Sqrt(len);
                        if (len > 1e-6f) for (int i = 0; i < n; i++) outv[i] /= len;
                    }
                    Blends++;
                }
            }
            bool diff = false;
            for (int i = 0; i < n; i++) if (outv[i] != st.Shown[i]) { diff = true; break; }
            Array.Copy(outv, st.Shown, n);
            return diff;
        }

        /// <summary>Drops states not evaluated for more than maxAge ticks (freed objects).</summary>
        public void Prune(long tick, long maxAge)
        {
            List<long> dead = null;
            foreach (var kv in states) if (tick - kv.Value.SeenTick > maxAge) { if (dead == null) dead = new List<long>(); dead.Add(kv.Key); }
            if (dead != null) { foreach (long k in dead) states.Remove(k); Pruned += dead.Count; }
        }
        public void Clear() { states.Clear(); }
    }
}
