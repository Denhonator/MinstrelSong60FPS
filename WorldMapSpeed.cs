// WorldMapSpeed.cs - slows the world map route line (the line that shows the player travelling) to the original speed at 60 calls per second.
//
// Finding: inside worldmap_main (RVA 0x758270) the route progress is advanced by a float step once per call:
//     0x75CA5F  movss xmm7, [rip+...]   -> constant 0.015f at RVA 0x2A175FC (.rdata)
//     progress += xmm7                    (1x normally; the cancel/speed-up button path adds two more steps = 3x)
// That constant is referenced by exactly this one instruction in the whole GameAssembly.dll, so changing it affects nothing else.
// Called 60 times per second the line moves twice as fast; writing 0.0075f restores the original speed with full 60 FPS smoothness, and the
// button speed-up keeps working (it multiplies the same step).
//
// Setting (category SaGa60Anim): WorldMapLineSpeed = factor applied to the original 0.015 step (default 0.5; 1.0 = unchanged).
// The original value is verified before writing; if it is not 0.015 (different game version) nothing is changed.
// Not run in the game.

using Il2Cpp;
using Il2CppInterop.Runtime;
using MelonLoader;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using static Il2Cpp.MainGame;

namespace SaGa60Anim
{
    internal static class WorldMapSpeed
    {
        const long StepRva = 0x2A175FC;
        const long StepRva2 = 0x2A17618;
        const float Original = 0.015f;

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool VirtualProtect(IntPtr addr, UIntPtr size, uint newProtect, out uint oldProtect);

        internal static void Apply()
        {
            SaGa60Mod.EnsurePrefs();
            var cat = MelonPreferences.CreateCategory("SaGa60Anim");
            var factor = cat.CreateEntry("WorldMapLineSpeed", 0.5f, "World map route line speed factor (0.5 = half speed, correct for a 60 Hz loop; 1 = unchanged). Applied at startup");
            if (!SaGa60Mod.Enabled.Value) return;
            try
            {
                IntPtr baseAddr = IntPtr.Zero;
                foreach (ProcessModule m in Process.GetCurrentProcess().Modules)
                    if (string.Equals(m.ModuleName, "GameAssembly.dll", StringComparison.OrdinalIgnoreCase)) { baseAddr = m.BaseAddress; break; }
                if (baseAddr == IntPtr.Zero) { SaGa60Mod.Log.Error("WorldMapSpeed: GameAssembly.dll not found"); return; }

                IntPtr p = IntPtr.Add(baseAddr, (int)StepRva);
                IntPtr p2 = IntPtr.Add(baseAddr, (int)StepRva2);
                float cur = ReadFloat(p);
                if (Math.Abs(cur - Original) > 1e-6f && Math.Abs(cur - Original * factor.Value) > 1e-6f)
                {
                    SaGa60Mod.Log.Warning("WorldMapSpeed: unexpected value " + cur + " at the step constant (different game version?) - not patched");
                    return;
                }
                float want = Original * factor.Value;
                uint old;
                if (!VirtualProtect(p, (UIntPtr)4, 0x04 /*PAGE_READWRITE*/, out old)) { SaGa60Mod.Log.Error("WorldMapSpeed: VirtualProtect failed"); return; }
                Marshal.Copy(BitConverter.GetBytes(want), 0, p, 4);
                uint dummy; VirtualProtect(p, (UIntPtr)4, old, out dummy);
                if (!VirtualProtect(p2, (UIntPtr)4, 0x04 /*PAGE_READWRITE*/, out old)) { SaGa60Mod.Log.Error("WorldMapSpeed: VirtualProtect failed"); return; }
                Marshal.Copy(BitConverter.GetBytes(want), 0, p2, 4);
                VirtualProtect(p2, (UIntPtr)4, old, out dummy);
                SaGa60Mod.Log.Msg("WorldMapSpeed: route line step " + cur + " -> " + want);
            }
            catch (Exception e) { SaGa60Mod.Log.Error("WorldMapSpeed failed: " + e.Message); }
        }

        static float ReadFloat(IntPtr p) { var b = new byte[4]; Marshal.Copy(p, b, 0, 4); return BitConverter.ToSingle(b, 0); }
    }
}
