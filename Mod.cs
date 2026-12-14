// Mod.cs - entry point and shared settings of the SaGa 60 FPS helper mod (MelonLoader, Il2Cpp).
// Contains no animation-data conversion. Independent of the earlier AnimInterpMod / AnimBlockConverter files.
//
// Features (each has its own switch in category "SaGa60Anim" of UserData/MelonPreferences.cfg):
//   BattleFxPhase.cs   battle/effect system runs on every other tick, parts keep their state in between
//   ObjInterp.cs       field objects (NPCs) are drawn at 60 FPS although their logic moves them at 30 FPS
//   SkeletonInterp.cs  character poses are blended between 30 FPS animation updates
// MelonLoader 0.6+ puts the game's global-namespace types in the "Il2Cpp" namespace. On older versions delete "using Il2Cpp;".

using HarmonyLib;
using MelonLoader;

[assembly: MelonInfo(typeof(SaGa60Anim.SaGa60Mod), "SaGa 60FPS Helper", "1.0.0", "you")]
[assembly: MelonGame(null, null)]

namespace SaGa60Anim
{
    public class SaGa60Mod : MelonMod
    {
        internal static MelonLogger.Instance Log;
        internal static MelonPreferences_Entry<bool> Enabled;
        static bool prefsReady;

        /// <summary>Idempotent; Harmony's Prepare() of the patches may run before OnInitializeMelon.</summary>
        internal static void EnsurePrefs()
        {
            if (prefsReady) return;
            prefsReady = true;
            var cat = MelonPreferences.CreateCategory("SaGa60Anim");
            Enabled = cat.CreateEntry("Enabled", true, "false = the mod installs no hooks at all (needs a game restart)");
        }

        public override void OnInitializeMelon()
        {
            Log = LoggerInstance;
            EnsurePrefs();
            WorldMapSpeed.Apply();
            //InputLatch.Install(HarmonyInstance);
            Log.Msg("ready (Enabled=" + Enabled.Value + ")");
        }
    }
}
