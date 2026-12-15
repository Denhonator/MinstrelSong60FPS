// MapCamInterp.cs - smooths the field camera when it is moved at 30 Hz (script/mess-code camera), and leaves 60 Hz camera movement alone.
//
// From the disassembly of main_loop_back (not run in the game):
//   * view = VIEW_WORK reached as  [[[[game+0x2010]+0xC0]+0x10]+0x20]   (get_MAPWK -> MAP_WORK.get_view(0)).
//     view.at = FVECTOR at view+0x28, view.eye = FVECTOR at view+0x30; an FVECTOR holds a float[] at +0x10, data at array+0x20.
//   * main_loop_back writes them with vcQuat_copy(dst, src, flag)  (0x71d440, also named sceVu0CopyVector):
//       0x5FD75B  view.at  <- ... (view.at_adr)           0x5FD7E6 / 0x5FD978  view.eye <- ...
//     and later reads them with the same function (src = view.at at 0x5FDF09, src = view.eye at 0x5FDF5F).
// Method: a postfix on vcQuat_copy records the raw value whenever dst is view.at / view.eye. A prefix on vcQuat_copy blends the first time
// the vector is used as a source in a tick, and writes the blend into the vector in place. The blend is the usual 30 Hz scheme
// (ObjInterpCore): a value that changes on every tick is treated as 60 Hz movement and passed through untouched; a value that changes every
// other tick is shown halfway on the tick it changes and fully on the next, so it lags the script by one tick. Steps larger than
// MapCamJump are cuts and snap. Because the game rewrites both vectors from their sources every tick, the blend never feeds back.
//
// Settings (category SaGa60Anim): MapCamInterp (default true), MapCamJump (default 400, world units), MapCamLog (default false).
// If the hook finds nothing (log line "MapCamInterp: no view vectors"), the path to view or the vcQuat_copy argument order differs.

using HarmonyLib;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes;
using MelonLoader;
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using static Il2Cpp.MainGame;

namespace SaGa60Anim
{
    internal static class MapCamInterp
    {
        internal static readonly ObjInterpCore Core = new ObjInterpCore { Period = 2 };
        internal static IntPtr atPtr, eyePtr;
        internal static readonly float[][] raw = { new float[3], new float[3] };
        internal static readonly long[] rawTick = { -1, -1 }, doneTick = { -1, -1 };
        static long lastLog; static bool warned;

        internal static IntPtr Vec(IntPtr game, int which)
        {
            try
            {
                IntPtr wk = Marshal.ReadIntPtr(game, 0x2010); if (wk == IntPtr.Zero) return IntPtr.Zero;
                IntPtr mw = Marshal.ReadIntPtr(wk, 0xC0); if (mw == IntPtr.Zero) return IntPtr.Zero;
                IntPtr arr = Marshal.ReadIntPtr(mw, 0x10); if (arr == IntPtr.Zero || Marshal.ReadInt32(arr, 0x18) < 1) return IntPtr.Zero;
                IntPtr view = Marshal.ReadIntPtr(arr, 0x20); if (view == IntPtr.Zero) return IntPtr.Zero;
                return Marshal.ReadIntPtr(view, which == 0 ? 0x28 : 0x30);
            }
            catch { return IntPtr.Zero; }
        }

        static IntPtr Data(IntPtr fvec)
        {
            IntPtr a = Marshal.ReadIntPtr(fvec, 0x10);
            return (a == IntPtr.Zero || Marshal.ReadInt32(a, 0x18) < 3) ? IntPtr.Zero : a + 0x20;
        }

        internal static void Refresh(MainGame g)
        {
            atPtr = Vec(g.Pointer, 0); eyePtr = Vec(g.Pointer, 1);
            if ((atPtr == IntPtr.Zero || eyePtr == IntPtr.Zero) && !warned) { warned = true; SaGa60Mod.Log.Warning("MapCamInterp: no view vectors"); }
        }

        static int Which(IntPtr p) { if (p == IntPtr.Zero) return -1; return p == atPtr ? 0 : (p == eyePtr ? 1 : -1); }

        static readonly float[][] lastRaw = { new float[3], new float[3] }, lastOut = { new float[3], new float[3] };
        static readonly bool[] haveOut = new bool[2];

        // the vector is about to be used by the view-matrix builder: blend once per tick
        internal static void Used(IntPtr vec)
        {
            int w = Which(vec); if (w < 0) return;
            long t = MainLoop.tick;
            if (doneTick[w] == t) return;
            doneTick[w] = t;
            IntPtr d = Data(vec); if (d == IntPtr.Zero) return;
            var cur = new float[3];
            for (int i = 0; i < 3; i++) cur[i] = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(d, i * 4));
            // if the game did not rewrite the vector since our last blend, the raw value is the one we remembered
            bool untouched = haveOut[w] && cur[0] == lastOut[w][0] && cur[1] == lastOut[w][1] && cur[2] == lastOut[w][2];
            var rawv = untouched ? lastRaw[w] : cur;
            var outv = new float[3];
            Core.Evaluate(w, t, rawv, outv);
            Array.Copy(rawv, lastRaw[w], 3); Array.Copy(outv, lastOut[w], 3); haveOut[w] = true;
            for (int i = 0; i < 3; i++) Marshal.WriteInt32(d, i * 4, BitConverter.SingleToInt32Bits(outv[i]));
        }
    }

    [HarmonyPatch]
    internal static class MapCamViewPatch
    {
        static bool Prepare() { return AccessTools.Method(typeof(MainGame), "yk_make_world_view_matrix") != null; }
        static MethodBase TargetMethod() { return AccessTools.Method(typeof(MainGame), "yk_make_world_view_matrix"); }
        static void Prefix(object[] __args)
        {
            if (MapCamInterp.atPtr == IntPtr.Zero || __args == null) return;
            foreach (var a in __args)
            {
                var o = a as Il2CppObjectBase;
                if (o != null) MapCamInterp.Used(o.Pointer);
            }
        }
    }
}
