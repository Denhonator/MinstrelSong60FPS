// ObjInterp.cs - draws field objects (NPCs etc.) at 60 FPS when their logic only moves them at 30 FPS.
//
// How the game feeds the renderer (from the disassembly): main_loop_back -> make_fieldwk (0x5FC370) -> obj_detail_chk (0x6E6850).
// For each field object obj_detail_chk calls
//     chrIF_setGObjPos(gobjIndex, FVECTOR pos)  (0x708C80)   and   chrIF_setGObjRot(gobjIndex, FVECTOR rot)  (0x708D00)
// with the object's work vectors, then chrIF_remakeGObjMatrix. If your throttled main_loop_mid only moves objects every 2nd tick,
// those vectors change every 2nd tick while the player (and camera) move every tick.
//
// This file wraps those two calls ONLY while obj_detail_chk is running: it temporarily writes a blended value into the vector
// that is passed in and restores the logic value right after the call, so game logic never sees the blended value.
// See ObjInterpCore.cs for the blending rules (objects that change on consecutive ticks, such as the player, are left alone;
// big jumps snap; rotations take the shortest arc). Object history is dropped when setGObjPos/Rot is called outside
// obj_detail_chk (spawns, teleports, map loads).
//
// FVECTOR layout used: object+0x10 -> float[] (data at array+0x20). Not run in the game.

using System;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes;
using MelonLoader;
using static Il2Cpp.MainGame;

namespace SaGa60Anim
{
    internal static class ObjInterp
    {
        internal static MelonPreferences_Entry<bool> Enable;
        internal static MelonPreferences_Entry<int> Period;
        internal static MelonPreferences_Entry<float> Jump;
        internal static MelonPreferences_Entry<float> JumpRot;
        internal static MelonPreferences_Entry<bool> LogStats;
        static bool prefsReady;

        internal static readonly ObjInterpCore Pos = new ObjInterpCore();
        internal static readonly ObjInterpCore Rot = new ObjInterpCore { Angles = true };
        internal static bool InDetail;
        internal static long Tick;
        static readonly float[] cur = new float[3], blended = new float[3];

        internal static void EnsurePrefs()
        {
            if (prefsReady) return;
            prefsReady = true;
            var cat = MelonPreferences.CreateCategory("SaGa60Anim");
            Enable = cat.CreateEntry("ObjInterp", true, "Interpolate field object (NPC) position/rotation between 30 Hz logic updates (needs the object update to run every 60 Hz tick)");
            Period = cat.CreateEntry("ObjInterpPeriod", 2, "Ticks between logic updates of the objects (2 = 30 Hz logic on a 60 Hz loop)");
            Jump = cat.CreateEntry("ObjInterpJump", 150f, "Position change larger than this in one update is a teleport and is not blended (world units; ObjInterpLog shows the biggest normal step)");
            JumpRot = cat.CreateEntry("ObjInterpJumpRot", 3.0f, "Rotation change (radians) larger than this is not blended");
            LogStats = cat.CreateEntry("ObjInterpLog", false, "Every 600 object updates log blend/snap counters and the biggest step seen");
            Apply(); Period.OnEntryValueChanged.Subscribe((a, b) => Apply()); Jump.OnEntryValueChanged.Subscribe((a, b) => Apply()); JumpRot.OnEntryValueChanged.Subscribe((a, b) => Apply());
        }
        static void Apply()
        {
            Pos.Period = Rot.Period = Math.Max(1, Period.Value);
            Pos.JumpThreshold = Jump.Value; Rot.JumpThreshold = JumpRot.Value;
        }

        internal static bool Has(string method)
        {
            EnsurePrefs(); SaGa60Mod.EnsurePrefs();
            if (!SaGa60Mod.Enabled.Value || !Enable.Value) return false;
            bool found = AccessTools.Method(typeof(MainGame), method) != null;
            if (!found) MelonLogger.Error("[SaGa60Anim] MainGame." + method + " not found - object interpolation disabled");
            return found;
        }

        /// <summary>Pointer to the float data of an FVECTOR, or Zero.</summary>
        static IntPtr Data(object v)
        {
            var b = v as Il2CppObjectBase;
            if (b == null || b.Pointer == IntPtr.Zero) return IntPtr.Zero;
            IntPtr arr = Marshal.ReadIntPtr(b.Pointer, 0x10);
            if (arr == IntPtr.Zero || Marshal.ReadInt32(arr, 0x18) < 3) return IntPtr.Zero;
            return IntPtr.Add(arr, 0x20);
        }

        // Same normalisation chrIF_setGObjRot applies to the vector it is given (so restoring after the call keeps game behaviour).
        static float Limit(float v)
        {
            const float Pi = 3.14159274f, TwoPi = 6.28318548f;
            if (v > Pi) v -= (1 - (int)(v / -TwoPi)) * TwoPi;
            if (v < -Pi) v += (1 - (int)(v / -TwoPi)) * TwoPi;
            return v;
        }

        internal struct Saved { public IntPtr Data; public float X, Y, Z; }

        internal static Saved Begin(int id, object vec, bool rot)
        {
            if (!InDetail) { (rot ? Rot : Pos).Invalidate(id); return default(Saved); }
            IntPtr d = Data(vec);
            if (d == IntPtr.Zero) return default(Saved);
            Marshal.Copy(d, cur, 0, 3);
            var s = new Saved { Data = d, X = cur[0], Y = cur[1], Z = cur[2] };
            if (rot) { for (int i = 0; i < 3; i++) cur[i] = Limit(cur[i]); s.X = cur[0]; s.Y = cur[1]; s.Z = cur[2]; }
            (rot ? Rot : Pos).Evaluate(id, Tick, cur, blended);
            Marshal.Copy(blended, 0, d, 3);
            return s;
        }

        internal static void End(Saved s)
        {
            if (s.Data == IntPtr.Zero) return;
            cur[0] = s.X; cur[1] = s.Y; cur[2] = s.Z;
            Marshal.Copy(cur, 0, s.Data, 3);
        }

        internal static void MaybeLog()
        {
            if (!LogStats.Value || (Tick % 600) != 0) return;
            SaGa60Mod.Log.Msg("obj interp: pos blend=" + Pos.Blends + " pass=" + Pos.Passthrough + " snap=" + Pos.Snaps + " maxStep=" + Pos.MaxStep.ToString("F2")
                + " | rot blend=" + Rot.Blends + " snap=" + Rot.Snaps + " maxStep=" + Rot.MaxStep.ToString("F2"));
        }
    }

    [HarmonyPatch]
    internal static class ObjDetailScopePatch
    {
        static bool Prepare() { return ObjInterp.Has("obj_detail_chk") && ObjInterp.Has("chrIF_setGObjPos") && ObjInterp.Has("chrIF_setGObjRot"); }
        static MethodBase TargetMethod() { return AccessTools.Method(typeof(MainGame), "obj_detail_chk"); }
        static void Prefix() { ObjInterp.InDetail = true; ObjInterp.Tick++; ObjInterp.MaybeLog(); }
        static void Postfix() { ObjInterp.InDetail = false; }
    }

    [HarmonyPatch]
    internal static class ObjSetPosPatch
    {
        static bool Prepare() { return ObjInterp.Has("obj_detail_chk") && ObjInterp.Has("chrIF_setGObjPos"); }
        static MethodBase TargetMethod() { return AccessTools.Method(typeof(MainGame), "chrIF_setGObjPos"); }
        static void Prefix(int __0, FVECTOR __1, out ObjInterp.Saved __state) { __state = ObjInterp.Begin(__0, __1, false); }
        static void Postfix(ObjInterp.Saved __state) { ObjInterp.End(__state); }
    }

    [HarmonyPatch]
    internal static class ObjSetRotPatch
    {
        static bool Prepare() { return ObjInterp.Has("obj_detail_chk") && ObjInterp.Has("chrIF_setGObjRot"); }
        static MethodBase TargetMethod() { return AccessTools.Method(typeof(MainGame), "chrIF_setGObjRot"); }
        static void Prefix(int __0, FVECTOR __1, out ObjInterp.Saved __state) { __state = ObjInterp.Begin(__0, __1, true); }
        static void Postfix(ObjInterp.Saved __state) { ObjInterp.End(__state); }
    }
}
