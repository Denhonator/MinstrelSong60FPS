// FreeCam.cs - right-stick orbit camera for the field, toggled with a pad button. Only active while the player has free movement.
//
// How it works (from the disassembly; not run in the game):
//   * The game reads the right stick in _read_pad and converts it with _pad_ana_to_right(ref bits, byte x, byte y) (0x637B50); 0x80 is centre,
//     below 0x4C = left/up, above 0xB4 = right/down. A prefix on that function captures the two bytes.
//   * main_loop_back builds the camera with yk_make_world_view_matrix (call at 0x5FDE9D) from view.at / view.eye / view.up
//     (VIEW_WORK +0x28 / +0x30 / +0x38; view = [[[[game+0x2010]+0xC0]+0x10]+0x20]). A prefix there, run before the MapCamInterp prefix,
//     overwrites view.eye with  at + orbit(yaw, elevation, distance). view.at is left alone, so the camera still looks at the spot the game
//     follows (the player). The game's own overworld camera result for eye is simply replaced each tick.
//   * S_ViewWorkGetRotLen runs after the matrix build and derives camera_rot / camera_len from view.at / eye, so movement directions follow the
//     new camera without further work.
//   * "Free movement" = MainGame._get_pad_stop() is false, no map-in camera is running (WK+0x2D0 == 0) and we are not in battle.
//
// Toggle: rising edge of FreeCamToggleMask in pad_data[0] (WK+0x1F0 -> int[]; data at +0x20). The default 0x400 is R3 in the PS2-style layout
// the game uses (the right-stick direction bits are 0x10000..0x80000); if it is wrong, set FreeCamLog=true, press buttons, and read the mask
// from the "pad bits" lines.
// On toggle-on the current game camera's distance, elevation and yaw are captured, so the camera does not jump. The distance stays fixed.
// If the camera turns the wrong way, flip FreeCamInvertX / FreeCamInvertY.
//
// Settings (category SaGa60Anim): FreeCam, FreeCamToggleMask, FreeCamSpeed (radians per second), FreeCamInvertX, FreeCamInvertY, FreeCamLog.

using System;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes;
using MelonLoader;

namespace SaGa60Anim
{
    internal static class FreeCam
    {
        static MelonPreferences_Entry<bool> Enable, InvX, InvY, Log;
        static MelonPreferences_Entry<int> Mask;
        static MelonPreferences_Entry<float> Speed;
        static bool prefsReady;

        static bool on, captured;
        static float yaw, elev, dist, upSign = 1f;
        static int sx = 128, sy = 128;
        static float startElev = 0.0f;
        static int onDelay = 0;

        static MethodInfo padStop; static bool probed;

        static void EnsurePrefs()
        {
            if (prefsReady) return; prefsReady = true;
            var cat = MelonPreferences.CreateCategory("SaGa60Anim");
            Enable = cat.CreateEntry("FreeCam", true, "Allow the right-stick orbit camera (toggled with FreeCamToggleMask) while the player has free movement");
            Mask = cat.CreateEntry("FreeCamToggleMask", 0x400, "Pad button mask in pad_data[0] that toggles the free camera (0x400 = R3 in the PS2-style layout; see FreeCamLog)");
            Speed = cat.CreateEntry("FreeCamSpeed", 2.0f, "Orbit speed at full stick deflection, radians per second");
            InvX = cat.CreateEntry("FreeCamInvertX", false, "Reverse horizontal orbit direction");
            InvY = cat.CreateEntry("FreeCamInvertY", false, "Reverse vertical orbit direction");
            Log = cat.CreateEntry("FreeCamLog", false, "Log toggles and changes of the pad bits (to find a button mask)");
        }

        internal static bool Active { get { EnsurePrefs(); return SaGa60Mod.Enabled.Value && Enable.Value; } }

        static bool Free(MainGame g)
        {
            if (g.IsInBattle()) return false;
            if (g.GWK.now_map_in_camera != 0) return false;            // map-in camera running
            if (!probed) { probed = true; padStop = AccessTools.Method(typeof(MainGame), "_get_pad_stop"); }
            if (padStop == null) return false;
            try { return !Convert.ToBoolean(padStop.Invoke(g, null)); } catch { return false; }
        }

        static IntPtr ViewField(IntPtr game, int off)
        {
            IntPtr wk = Marshal.ReadIntPtr(game, 0x2010); if (wk == IntPtr.Zero) return IntPtr.Zero;
            IntPtr mw = Marshal.ReadIntPtr(wk, 0xC0); if (mw == IntPtr.Zero) return IntPtr.Zero;
            IntPtr arr = Marshal.ReadIntPtr(mw, 0x10); if (arr == IntPtr.Zero) return IntPtr.Zero;
            IntPtr view = Marshal.ReadIntPtr(arr, 0x20); return view == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(view, off);
        }

        static IntPtr Data(IntPtr fvec)
        {
            if (fvec == IntPtr.Zero) return IntPtr.Zero;
            IntPtr a = Marshal.ReadIntPtr(fvec, 0x10);
            return (a == IntPtr.Zero || Marshal.ReadInt32(a, 0x18) < 3) ? IntPtr.Zero : a + 0x20;
        }
        static float F(IntPtr d, int i) { return BitConverter.Int32BitsToSingle(Marshal.ReadInt32(d, i * 4)); }
        static void SetF(IntPtr d, int i, float v) { Marshal.WriteInt32(d, i * 4, BitConverter.SingleToInt32Bits(v)); }
        static float Axis(int v)
        {
            int d = v - 128; if (Math.Abs(d) < 24) return 0f;
            return Math.Max(-1f, Math.Min(1f, d / 127f));
        }

        internal static void Apply(MainGame g, object[] args)
        {
            EnsurePrefs();
            IntPtr atV = MapCamInterp.Vec(g.Pointer, 0), eyeV = MapCamInterp.Vec(g.Pointer, 1);
            if (atV == IntPtr.Zero || eyeV == IntPtr.Zero || args == null) return;
            bool mine = false;                                  // only the call that builds the field camera
            foreach (var a in args) { var o = a as Il2CppObjectBase; if (o != null && (o.Pointer == atV || o.Pointer == eyeV)) { mine = true; break; } }
            if (!mine) return;

            bool free = Free(g);

            sx = g.GWK.rdata[0x4];
            sy = g.GWK.rdata[0x5];

            on = Math.Abs(Axis(sx)) + Math.Abs(Axis(sy)) > 0.3f;
            if(!on && onDelay > 0)
            {
                on = true;
                onDelay--;
            }
            else if(on)
            {
                onDelay = 100;
            }

            if (on && free)
            {
                float dt = 1f / 60f, sp = Speed.Value;
                yaw += (InvX.Value ? -1f : 1f) * Axis(sx) * sp * dt;
                elev += (InvY.Value ? 1f : -1f) * Axis(sy) * sp * dt;    // stick up (small byte) raises the camera by default
            }

            if (!(on && free))
            {
                captured = false;
                return;
            }

            IntPtr at = Data(atV), eye = Data(eyeV), up = Data(ViewField(g.Pointer, 0x38));
            if (at == IntPtr.Zero || eye == IntPtr.Zero) return;
            if (!captured)
            {
                float ox = F(eye, 0) - F(at, 0), oy = F(eye, 1) - F(at, 1), oz = F(eye, 2) - F(at, 2);
                dist = (float)Math.Sqrt(ox * ox + oy * oy + oz * oz);
                if (dist < 1f) { on = false; return; }
                upSign = oy < 0f ? -1f : 1f;     // world up is -Y in a Y-down space
                yaw = (float)Math.Atan2(ox, oz);
                elev = (float)Math.Asin(Math.Max(-1f, Math.Min(1f, upSign * oy / dist)));
                startElev = elev;
                captured = true;
            }
            const float lim = 1.35f;                                        // about 77 degrees
            float lo = Math.Min(0.05f, startElev), hi = Math.Max(lim, startElev);
            if (elev > hi) elev = hi; if (elev < lo) elev = lo;
            float h = dist * (float)Math.Cos(elev);
            SetF(eye, 0, F(at, 0) + h * (float)Math.Sin(yaw));
            SetF(eye, 1, F(at, 1) + upSign * dist * (float)Math.Sin(elev));
            SetF(eye, 2, F(at, 2) + h * (float)Math.Cos(yaw));
        }
    }

    [HarmonyPatch]
    internal static class FreeCamViewPatch
    {
        static bool Prepare() { return AccessTools.Method(typeof(MainGame), "yk_make_world_view_matrix") != null; }
        static MethodBase TargetMethod() { return AccessTools.Method(typeof(MainGame), "yk_make_world_view_matrix"); }
        [HarmonyPriority(Priority.First)]
        static void Prefix(MainGame __instance, object[] __args) { FreeCam.Apply(__instance, __args); }
    }
}
