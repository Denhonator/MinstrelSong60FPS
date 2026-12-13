// SkeletonInterp.cs - blends character poses between 30 FPS animation updates, at draw time. No animation data is changed.
//
// What the engine does (from the disassembly): chrRenderAnim_main writes each bone's local rotation (+0x48), translation (+0x58) and
// scale (+0x60) into the skeleton objects of a GObj (gobj+0x48 = array, gobj+0x50 = count; bone flags at +0x14, bit 0x10 = rotation is a
// quaternion, bit 0x20 = matrix must be rebuilt). chrRender_updateskeleton (0x717110), called from chrRender_drawmainS0 every draw, turns
// those local values into matrices, but only for bones whose 0x20 flag is set.
//
// This hook runs inside MainGame.draw_obj (field objects). For every bone it compares the logic values with last tick's. When the animation
// moved a bone (every 2nd tick when animation runs at 30 FPS) the bone is shown half way between the previous and the new value on that tick
// and at the new value on the next, then the logic values are restored right after chrRender_updateskeleton. Bones that change on every tick
// are left alone. The 0x20 flag is set on bones whose shown value changed, so the matrix gets rebuilt on the in-between ticks too.
//
// Needs draw_obj to run every 60 Hz tick. Battle drawing does not go through draw_obj and is not touched.
// Cost: poses lag the animation by one 30 FPS update (about 33 ms) - the same trade-off as ObjInterp. Not run in the game.

using System;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes;
using MelonLoader;

namespace SaGa60Anim
{
    internal static class SkelInterp
    {
        internal static MelonPreferences_Entry<bool> Enable;
        internal static MelonPreferences_Entry<int> Period;
        internal static MelonPreferences_Entry<bool> LogStats;
        static bool prefsReady;

        internal static readonly PoseInterpCore Rot = new PoseInterpCore(), Trans = new PoseInterpCore(), Scale = new PoseInterpCore();
        internal static bool InScope;
        internal static long Tick;

        const int MaxBones = 512;
        static readonly IntPtr[] savedPtr = new IntPtr[MaxBones * 3];
        static readonly float[] saved = new float[MaxBones * 3 * 4];
        static readonly byte[] savedN = new byte[MaxBones * 3];
        static int savedCount;
        static readonly float[] cur = new float[4], outv = new float[4];

        internal static void EnsurePrefs()
        {
            if (prefsReady) return;
            prefsReady = true;
            var cat = MelonPreferences.CreateCategory("SaGa60Anim");
            Enable = cat.CreateEntry("SkelInterp", true, "Blend character bone poses between 30 FPS animation updates (field objects, draw time only)");
            Period = cat.CreateEntry("SkelInterpPeriod", 2, "Ticks between animation updates (2 = 30 FPS animation on a 60 Hz loop)");
            LogStats = cat.CreateEntry("SkelInterpLog", false, "Every 600 draws log blend / pass-through counters");
            Apply(); Period.OnEntryValueChanged.Subscribe((a, b) => Apply());
        }
        static void Apply() { Rot.Period = Trans.Period = Scale.Period = Math.Max(1, Period.Value); }

        internal static bool Has(string method)
        {
            EnsurePrefs(); SaGa60Mod.EnsurePrefs();
            if (!SaGa60Mod.Enabled.Value || !Enable.Value) return false;
            bool found = AccessTools.Method(typeof(MainGame), method) != null;
            if (!found) MelonLogger.Error("[SaGa60Anim] MainGame." + method + " not found - skeleton interpolation disabled");
            return found;
        }

        internal static void FrameBegin()
        {
            InScope = true; Tick++;
            if ((Tick % 600) == 0)
            {
                Rot.Prune(Tick, 300); Trans.Prune(Tick, 300); Scale.Prune(Tick, 300);
                if (LogStats.Value)
                    SaGa60Mod.Log.Msg("skel interp: bones=" + Rot.Count + " blend rot/trans/scale=" + Rot.Blends + "/" + Trans.Blends + "/" + Scale.Blends
                        + " pass=" + Rot.Passthrough + "/" + Trans.Passthrough + "/" + Scale.Passthrough);
            }
        }

        static float Limit(float v)
        {
            const float Pi = 3.14159274f, TwoPi = 6.28318548f;
            if (v > Pi) v -= (1 - (int)(v / -TwoPi)) * TwoPi;
            if (v < -Pi) v += (1 - (int)(v / -TwoPi)) * TwoPi;
            return v;
        }

        /// <summary>Pointer to the first float of the FVECTOR at skeleton+off, or Zero.</summary>
        static IntPtr VecData(IntPtr skeleton, int off)
        {
            IntPtr v = Marshal.ReadIntPtr(skeleton, off);
            if (v == IntPtr.Zero) return IntPtr.Zero;
            IntPtr arr = Marshal.ReadIntPtr(v, 0x10);
            if (arr == IntPtr.Zero || Marshal.ReadInt32(arr, 0x18) < 3) return IntPtr.Zero;
            return IntPtr.Add(arr, 0x20);
        }

        static void Do(PoseInterpCore core, long key, PoseMode mode, int n, IntPtr data, ref bool dirty)
        {
            if (savedCount >= savedPtr.Length) return;
            Marshal.Copy(data, cur, 0, n);
            if (mode == PoseMode.Euler) for (int i = 0; i < 3; i++) cur[i] = Limit(cur[i]);   // the engine normalises these in place anyway
            int s = savedCount++;
            savedPtr[s] = data; savedN[s] = (byte)n;
            for (int i = 0; i < n; i++) saved[s * 4 + i] = cur[i];
            if (core.Evaluate(key, Tick, mode, n, cur, outv)) dirty = true;
            Marshal.Copy(outv, 0, data, n);
        }

        internal static void Apply(object gobj)
        {
            savedCount = 0;
            var b = gobj as Il2CppObjectBase;
            if (b == null || b.Pointer == IntPtr.Zero) return;
            IntPtr g = b.Pointer;
            int count = (ushort)Marshal.ReadInt16(g, 0x50);
            IntPtr arr = Marshal.ReadIntPtr(g, 0x48);
            if (arr == IntPtr.Zero) return;
            int len = Marshal.ReadInt32(arr, 0x18);
            if (count > len) count = len;
            if (count > MaxBones) count = MaxBones;
            for (int i = 0; i < count; i++)
            {
                IntPtr sk = Marshal.ReadIntPtr(arr, 0x20 + 8 * i);
                if (sk == IntPtr.Zero) continue;
                int flag = Marshal.ReadInt32(sk, 0x14);
                long baseKey = ((long)g * 4096 + i) * 4;
                bool dirty = false;
                IntPtr d = VecData(sk, 0x48);
                if (d != IntPtr.Zero)
                {
                    bool quat = (flag & 0x10) != 0;
                    if (quat && Marshal.ReadInt32(Marshal.ReadIntPtr(Marshal.ReadIntPtr(sk, 0x48), 0x10), 0x18) < 4) quat = false;
                    Do(Rot, baseKey, quat ? PoseMode.Quat : PoseMode.Euler, quat ? 4 : 3, d, ref dirty);
                }
                d = VecData(sk, 0x58); if (d != IntPtr.Zero) Do(Trans, baseKey + 1, PoseMode.Linear, 3, d, ref dirty);
                d = VecData(sk, 0x60); if (d != IntPtr.Zero) Do(Scale, baseKey + 2, PoseMode.Linear, 3, d, ref dirty);
                if (dirty) Marshal.WriteInt32(sk, 0x14, flag | 0x20);      // make chrRender_updateskeleton rebuild this bone's matrix
            }
        }

        internal static void Restore()
        {
            for (int s = 0; s < savedCount; s++)
            {
                int n = savedN[s];
                for (int i = 0; i < n; i++) cur[i] = saved[s * 4 + i];
                Marshal.Copy(cur, 0, savedPtr[s], n);
            }
            savedCount = 0;
        }
    }

    [HarmonyPatch]
    internal static class SkelDrawScopePatch
    {
        static bool Prepare() { return SkelInterp.Has("draw_obj") && SkelInterp.Has("chrRender_updateskeleton"); }
        static MethodBase TargetMethod() { return AccessTools.Method(typeof(MainGame), "draw_obj"); }
        static void Prefix() { SkelInterp.FrameBegin(); }
        static void Postfix() { SkelInterp.InScope = false; }
    }

    [HarmonyPatch]
    internal static class SkelUpdatePatch
    {
        static bool Prepare() { return SkelInterp.Has("draw_obj") && SkelInterp.Has("chrRender_updateskeleton"); }
        static MethodBase TargetMethod() { return AccessTools.Method(typeof(MainGame), "chrRender_updateskeleton"); }
        // arguments: (chrRenderCtrl ctrl, <gobj> gobj)  -> __1 is the GObj
        static void Prefix(object __1) { if (SkelInterp.InScope) SkelInterp.Apply(__1); }
        static void Postfix() { if (SkelInterp.InScope) SkelInterp.Restore(); }
    }
}
