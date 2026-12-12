using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppInterop.Runtime.Runtime;
using MelonLoader;
using MinstrelSong;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization.Formatters.Binary;
using UnityEngine;
using static Il2Cpp.MainGame;
using static MelonLoader.MelonLogger;


[HarmonyLib.HarmonyPatch(typeof(BattleHUDText), "SetText")]
class FPSMod2
{
    public static void Prefix(BattleHelp __instance, MethodBase __originalMethod, ref string text)
    {
        // Could be used to modify battle text
    }
}

[HarmonyLib.HarmonyPatch(typeof(MainGame), "OnUpdate")]
class FPSMod
{
    public static bool repeat = true;
    public static uint speed = 1;
    public static void Prefix(MainGame __instance, MethodBase __originalMethod)
    {
        if (!repeat) return;

        __instance.mGameSpeed = 1;
        HarmonyLib.Traverse.Create(__instance).Property("mGameBtlSpeed").SetValue(__instance.mGameSpeed);
        //HarmonyLib.Traverse.Create(__instance).Field("mGameBtlSpeedSave").SetValue(__instance.mGameSpeed);
        speed = MSMod.main != null && MSMod.main.IsInBattle() ? (uint)1 : 2;

        if (speed > 1)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            repeat = false;
            for (int i = 0; i < MainGame.GetTimeSpeed()*2-1; i++)
                __originalMethod.Invoke(__instance, null);
            repeat = true;
        }
        else if (MainGame.GetTimeSpeed() > 1)
        {
            repeat = false;
            for (int i = 0; i < MainGame.GetTimeSpeed()-1; i++)
                __originalMethod.Invoke(__instance, null);
            repeat = true;
            QualitySettings.vSyncCount = 1;
        }
        else
            QualitySettings.vSyncCount = 1;
    }
}

[HarmonyLib.HarmonyPatch]
class SplashSkip
{
    public static IEnumerable<MethodBase> TargetMethods()
    {
        yield return HarmonyLib.AccessTools.Method(typeof(TitleSplashLogoController), "PlayLogoAnimation");
    }

    public static bool Prefix()
    {
        return false;
    }
}

[HarmonyLib.HarmonyPatch]
public static class FPSFixSpeed
{
    public static IEnumerable<MethodBase> TargetMethods()
    {
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "move_obj");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "move_obj_warp");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "move_obj_walk");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "move_obj_walk2");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "move_obj_target");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "move_obj_rot2");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "move_obj_rot");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "move_obj_rot3");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "chrIF_setGObjAnimSpeed");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppSetChrMotion");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppSetChrTexAnim");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "_set_battle_obj_motion_frame_speed", new Type[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(float), typeof(int) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "_set_battle_obj_motion_frame_speed", new Type[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(int), typeof(float), typeof(int) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "_set_battle_obj_motion_frame_speed", new Type[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(bool), typeof(int), typeof(float), typeof(int) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "main_chrIF_playTexAnimCAIDopmodeSPD", new Type[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(float), typeof(int), typeof(int) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "main_chrIF_playTexAnimCAIDopmodeSPD", new Type[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(float), typeof(int), typeof(uint) });
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "move_obj_motion_batle_speed");
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "_get_obj_speed_ana");
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "move_obj_motion_hero_speed");
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "move_obj_hero_chk");
    }

    public static void Prefix(ref float speed, MainGame __instance)
    {
        speed /= FPSMod.speed;
    }
}

[HarmonyLib.HarmonyPatch]
public static class FPSFixSpeed2
{
    public static IEnumerable<MethodBase> TargetMethods()
    {
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "npc_move_makeup_space");
    }

    public static void Prefix(M_NPC_MOVE_WORK npc)
    {
        npc.spd /= FPSMod.speed;
    }
}