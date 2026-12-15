using HarmonyLib;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppInterop.Runtime.Runtime;
using Il2CppSystem.Runtime.Remoting;
using MelonLoader;
using MelonLoader.TinyJSON;
using SaGa60Anim;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization.Formatters.Binary;
using System.Security.Cryptography;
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
        speed = __instance.IsInBattle() ? (uint)1 : 2;
        //__instance.GWK.ntsc_pal = 6 * (int)speed;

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

[HarmonyLib.HarmonyPatch(typeof(MainGame), "pppCalcBefore")]
class MainLoop
{
    public static bool flip = false;
    static bool flip2 = false;
    public static long tick = 0;
    public static void Prefix(MainGame __instance)
    {
        //Msg("pppCalcBefore: flip=" + flip + ", flip2=" + flip2 + ", speed=" + FPSMod.speed);
        flip = !flip;
        tick++;
        if (__instance.mGameSpeed > 1)
        {
            flip2 = !flip2;
            if (flip2)
                flip = !flip;
        }
    }
}

[HarmonyLib.HarmonyPatch(typeof(MainGame), "main_loop_mid")]
class FPSMod3
{
    static uint oldkey = 0;
    static uint curkey = 0;
    public static bool Prefix(MainGame __instance)
    {
        bool r = MainLoop.flip || FPSMod.speed != 2;

        if (!r)
        {
            __instance.GWK.pad_data[1] = oldkey;
            __instance.GWK.pad_data[0] = curkey;
        }

        oldkey = __instance.GWK.pad_data[1];
        curkey = __instance.GWK.pad_data[0];

        if (!r && FPSModEventChk.event_chk != null && FPSModMessChk.mess_chk != null)
        {
            FPSModEventChk.event_chk.Invoke(__instance, new object[] { 1 });
            if(FPSModMapInCamera.counter > 0)
                FPSModMessChk.mess_chk.Invoke(__instance, new object[] { });
            FPSModMapInCamera.counter--;
        }

        return r;
    }
}

[HarmonyLib.HarmonyPatch(typeof(MainGame), "main_loop_back")]
class FPSModBack
{
    public static void Prefix(MainGame __instance)
    {
        MapCamInterp.Refresh(__instance);
    }

}

[HarmonyLib.HarmonyPatch]
class FPSMod4
{
    public static IEnumerable<MethodBase> TargetMethods()
    {
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "chrRenderAnim_main");
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "bg_crossfade");
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "update_objwk");
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppCalc");
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "bg_setup_texture_scroll");
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "bg_setup_texture_anime");
    }
    public static bool Prefix(MainGame __instance)
    {
        bool r = MainLoop.flip || FPSMod.speed != 2;

        return r;
    }
}

//[HarmonyLib.HarmonyPatch]
//class FPSModMessCode0b
//{
//    static bool flip = false;
//    static int prevValue = 0;
//    public static int counter = 0;
//    public static IEnumerable<MethodBase> TargetMethods()
//    {
//        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "MESS_code0b");
//    }
//    public static void Prefix(MainGame __instance)
//    {
//        prevValue = __instance.NOWMESS_WAIT;
//    }
//    public static void Postfix(MainGame __instance)
//    {
//        if (__instance.GWK.now_mess != null && __instance.GWK.now_mess.value != null)
//        {
//            if ((FPSMod3.flip || FPSMod.speed != 2) && __instance.NOWMESS_WAIT == prevValue - 1)
//            {
//                __instance.NOWMESS_WAIT = prevValue;
//            }
//        }
//    }
//}

//[HarmonyLib.HarmonyPatch]
//class FPSModMessCode1537
//{
//    static int prevValue = 0;
//    public static IEnumerable<MethodBase> TargetMethods()
//    {
//        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "MESS_code1537");
//    }
//    public static void Prefix(MainGame __instance)
//    {

//        if (__instance.GWK.now_mess != null && __instance.GWK.now_mess.value != null)
//        {
//            prevValue = __instance.NOWOBJ_WAIT;
//        }
//    }
//    public static void Postfix(MainGame __instance)
//    {
//        if (__instance.GWK.now_mess != null && __instance.GWK.now_mess.value != null)
//        {
//            if ((FPSMod3.flip || FPSMod.speed != 2) && __instance.NOWOBJ_WAIT == prevValue - 1)
//            {
//                __instance.NOWOBJ_WAIT = prevValue;
//            }
//        }
//    }
//}

[HarmonyLib.HarmonyPatch]
class FPSModMapInCamera
{
    public static int counter = 0;
    public static IEnumerable<MethodBase> TargetMethods()
    {
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "map_in_camera");
    }
    public static bool Prefix(MainGame __instance, int status)
    {
        bool r = MainLoop.flip || FPSMod.speed != 2 || status != 0;
        counter = 4;

        return r;
    }
}

[HarmonyLib.HarmonyPatch]
class FPSModCam
{
    public static IEnumerable<MethodBase> TargetMethods()
    {
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "bg_camera_set_wave");
    }
    public static void Prefix(ref float cnt)
    {
        cnt /= FPSMod.speed;
    }
}

[HarmonyLib.HarmonyPatch(typeof(MainGame), "event_chk")]
class FPSModEventChk
{
    public static MethodBase event_chk = null;
    public static void Prefix(MainGame __instance, MethodBase __originalMethod, int type)
    {
        event_chk = __originalMethod;
    }
}

[HarmonyLib.HarmonyPatch(typeof(MainGame), "mess_chk")]
class FPSModMessChk
{
    public static MethodBase mess_chk = null;
    public static void Prefix(MainGame __instance, MethodBase __originalMethod)
    {
        mess_chk = __originalMethod;
    }
}

//[HarmonyLib.HarmonyPatch(typeof(MainGame), "mess_code")]
//class FPSModMessCode
//{
//    public static int counter = 0;
//    static void Postfix(MainGame __instance)
//    {
//        if (__instance.GWK.now_mess != null && __instance.GWK.now_mess.seqadr != null)
//        {
//            uint code = __instance.GWK.code;
//            uint full = code < 0x0F ? code : (code << 8) | (new StrReader(__instance.GWK.now_mess.seqadr).ToUInt32(4) & 0xFF);
//            MelonLogger.Msg("code=" + full.ToString("x4"));
//        }
//    }
//}

//[HarmonyLib.HarmonyPatch]
//class FPSModBattle
//{
//    static int speedupCounter = 0;

//    public static IEnumerable<MethodBase> TargetMethods()
//    {
//        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "battle_loop_mid");
//    }

//    public static bool Prefix(MainGame __instance)
//    {
//        FPSMod3.flip = !FPSMod3.flip;
//        if (FPSMod3.flip)
//            speedupCounter = (speedupCounter + 1) % MainGame.GetTimeSpeed();
//        bool r = ((FPSMod3.flip || FPSMod.speed != 2) && speedupCounter == 0);
//        return r;
//    }
//}

//[HarmonyLib.HarmonyPatch]
//class FPSModBattle2
//{
//    static int speedupCounter = 0;

//    public static IEnumerable<MethodBase> TargetMethods()
//    {
//        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppCalcBattle");
//        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppPartDead");
//        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppPartCalc");
//        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppCalcBattleAfter");
//        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppCalcEndCamera");
//        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "_set_act");
//    }

//    public static bool Prefix(MainGame __instance)
//    {
//        if (FPSMod3.flip)
//            speedupCounter = (speedupCounter + 1) % MainGame.GetTimeSpeed();
//        bool r = ((FPSMod3.flip || FPSMod.speed != 2) && speedupCounter == 0);
//        return r;
//    }
//}

//[HarmonyLib.HarmonyPatch(typeof(MainGame), "BTL_PHASE_botton_wait")]
//class FPSModBattleState2
//{
//    public static int end = 0;
//    public static void Prefix()
//    {
//        end = 4;
//    }
//}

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
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "move_obj_warp");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "move_obj");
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
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "move_obj_motion_batle_speed");
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "_get_obj_speed_ana");
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "move_obj_motion_hero_speed");
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "move_obj_hero_chk");
    }

    public static void Prefix(ref float speed, MainGame __instance)
    {
        speed /= FPSMod.speed;
    }
}

//[HarmonyLib.HarmonyPatch]
//public static class FPSFixSpeed2
//{
//    public static IEnumerable<MethodBase> TargetMethods()
//    {
//        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "npc_move_makeup_space");
//    }

//    public static void Prefix(M_NPC_MOVE_WORK npc)
//    {
//        npc.spd /= FPSMod.speed;
//    }
//}

//[HarmonyLib.HarmonyPatch]
//public static class FPSFixSpeed3
//{
//    public static IEnumerable<MethodBase> TargetMethods()
//    {
//        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "chrRenderAnim_calckey");
//        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "chrRenderAnim_calckey_ext");
//    }

//    public static void Prefix(ref uint spd)
//    {
//        if(FPSMod.speed > 1)
//            spd /= FPSMod.speed;
//    }
//}