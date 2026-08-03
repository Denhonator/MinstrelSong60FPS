using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppInterop.Runtime.Runtime;
using MelonLoader;
using MinstrelSong;
using System.Reflection;
using System.Runtime.Serialization.Formatters.Binary;
using UnityEngine;
using static MelonLoader.MelonLogger;

//[HarmonyLib.HarmonyPatch(typeof(MainGame), "LoadAssetBundle")]
//class ab
//{
//    static void Postfix(string aName, AssetBundle __result)
//    {
//        //Msg("LoadAssetBundle: " + aName);
//        foreach (var asset in __result.LoadAllAssets())
//        {
//            Msg(aName + "_" + asset.name);
//            try
//            {
//                TextAsset textAsset = asset.Cast<TextAsset>();
//                File.WriteAllText(aName + "_" + asset.name, textAsset.text);
//            }
//            catch
//            {
//                // Not a text asset
//            }
//        }
//    }
//}

//[HarmonyLib.HarmonyPatch(typeof(MainGame), "LoadAssetBundleAsync")]
//class ab2
//{
//    static void Prefix(string aName, PacFile.AsyncRequest __result)
//    {
//        Msg("LoadAssetBundleAsync: " + aName);
//        //foreach (string s in __result.assetBundle.GetAllAssetNames())
//        //{
//        //    Msg("  " + s);
//        //}
//    }
//}

//[HarmonyLib.HarmonyPatch(typeof(AssetPackManager), "LoadAssetBundle")]
//class ab5
//{
//    public static void Postfix(AssetPackManager.Pack pack, string name)
//    {
//        if (name != null)
//            Msg("AssetPackManager LoadAssetBundle: "+name);
//    }
//}

//[HarmonyLib.HarmonyPatch(typeof(AssetPackManager), "LoadAssetBundleAsync")]
//class ab6
//{
//    public static void Postfix(AssetPackManager.Pack pack, string name)
//    {
//        if (name != null)
//            Msg("AssetPackManager LoadAssetBundleAsync: " + name);
//    }
//}

//[HarmonyLib.HarmonyPatch(typeof(PacFile), "Read", new Type[] {typeof(string),typeof(string)})]
//class ab3
//{
//    public static void Postfix(string name, string externalPath, PacFile __instance, Il2CppStructArray<byte> __result)
//    {
//        PacFile.Info pac = __instance.GetInfo(name);
//        Directory.CreateDirectory(name.Substring(0, name.LastIndexOf("/")));
//        //Msg("PacFile: " + name + " - " + __result.Length);
//        File.WriteAllBytes(name, __result);
//    }
//}

//[HarmonyLib.HarmonyPatch(typeof(PacFile), "decode")]
//class ab4
//{
//    public static void Postfix(PacFile.EncodeType type, uint key2, byte[] bytes)
//    {
//        //Msg(key2);
//    }
//}

//[HarmonyLib.HarmonyPatch(typeof(MainGame), "proc_tono_front", new Type[] { typeof(bool), typeof(bool) })]
//class FPSMod2
//{
//    static bool flip = false;
//    public static void Prefix(MainGame __instance, MethodBase __originalMethod, bool bSwap, bool bBaisoku)
//    {
//        flip = !flip;
//        if (flip)
//        {
//            __originalMethod.Invoke(__instance, new Il2CppSystem.Object[] { bSwap, bBaisoku });
//        }
//    }
//}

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
        speed = (FPSMod4.moved > 0 || (MSMod.main.IsInBattle() && FPSModBattleState.effects <= 0)) ? (uint)2 : 1;
        FPSModBattleState2.end--;

        if (speed > 1)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            repeat = false;
            for (int i = 0; i < MainGame.GetTimeSpeed()*2-1; i++)
                __originalMethod.Invoke(__instance, null);
            repeat = true;
            FPSMod4.moved--;
        }
        else if (MainGame.GetTimeSpeed() > 1)
        {
            repeat = false;
            for (int i = 0; i < MainGame.GetTimeSpeed()-1; i++)
                __originalMethod.Invoke(__instance, null);
            repeat = true;
            FPSModBattleState.effects--;
            QualitySettings.vSyncCount = 1;
        }
        else
            QualitySettings.vSyncCount = 1;
    }
}


[HarmonyLib.HarmonyPatch(typeof(MainGame), "main_loop_mid")]
class FPSMod3
{
    public static bool flip = false;
    static bool flip2 = false;
    public static bool Prefix(MainGame __instance)
    {
        flip = !flip;
        if(__instance.mGameSpeed > 1)
        {
            flip2 = !flip2;
            if (flip2)
                flip = !flip;
        }
        bool r = flip || FPSMod.speed != 2;

        if (!r && FPSModEventChk.event_chk != null)
        {
            FPSModEventChk.event_chk.Invoke(__instance, new object[] { 1 });
        }
        //if (!r)
        //{
        //    if (MSMod.move_obj_hero != null && FPSMod4.moved)
        //    {
        //        MSMod.move_obj_hero.Invoke(__instance, null);
        //        FPSMod4.moved = false;
        //    }
        //}
        return r;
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

[HarmonyLib.HarmonyPatch(typeof(MainGame), "battle_loop_mid")]
class FPSModBattle
{
    static int speedupCounter = 0;
    public static bool Prefix(MainGame __instance)
    {
        FPSMod3.flip = !FPSMod3.flip;
        if(FPSMod3.flip)
            speedupCounter = (speedupCounter + 1) % MainGame.GetTimeSpeed();
        bool r = ((FPSMod3.flip || FPSMod.speed != 2) && speedupCounter == 0) || FPSModBattleState2.end > 0;
        return r;
    }
}

[HarmonyLib.HarmonyPatch(typeof(MainGame), "move_obj_hero")]
class FPSMod4
{
    public static int moved = 0;
    public static void Prefix(MainGame __instance, MethodBase __originalMethod)
    {
        moved = 4;
        MSMod.move_obj_hero = __originalMethod;
    }
}

[HarmonyLib.HarmonyPatch(typeof(MainGame), "BTL_PHASE_effect_loop")]
class FPSModBattleState
{
    public static int effects = 0;
    public static void Prefix()
    {
        effects = 4;
    }
}

[HarmonyLib.HarmonyPatch(typeof(MainGame), "BTL_PHASE_botton_wait")]
class FPSModBattleState2
{
    public static int end = 0;
    public static void Prefix()
    {
        end = 4;
    }
}

//[HarmonyLib.HarmonyPatch(typeof(MainGame), "main_loop_back")]
//class FPSMod5
//{
//    public static bool Prefix(MainGame __instance)
//    {
//        return FPSMod3.flip || FPSMod.speed != 2;
//    }
//}

//[HarmonyLib.HarmonyPatch(typeof(MainGame), "bg_camera_manager")]
//class CameraMove
//{
//    public static bool allow = false;
//    public static bool Prefix(MainGame __instance, MainGame.FVECTOR pos, MainGame.FVECTOR old_pos, MainGame.VIEW_WORK vw, MethodBase __originalMethod)
//    {
//        if (!allow)
//        {
//            MSMod.bg_camera_manager = __originalMethod;
//            MSMod.pos = pos;
//            MSMod.old_pos = old_pos;
//            MSMod.updateCam = true;
//            return false;
//        }
//        return true;
//    }
//}

//[HarmonyLib.HarmonyPatch(typeof(MainGame), "yk_make_world_view_matrix")]
//class CameraRotate
//{
//    public static bool allow = false;
//    public static bool Prefix(MainGame __instance, MainGame.FMATRIX m, MainGame.FVECTOR eye, MainGame.FVECTOR at, MainGame.FVECTOR up, MainGame.FVECTOR offset, MethodBase __originalMethod)
//    {
//        if (!allow)
//        {
//            MSMod.yk_make_world_view_matrix = __originalMethod;
//            MSMod.m = m;
//            MSMod.eye = eye;
//            MSMod.at = at;
//            MSMod.up = up;
//            MSMod.offset = offset;
//            MSMod.updateCam = true;
//            return false;
//        }
//        return true;
//    }
//}

[HarmonyLib.HarmonyPatch]
class FPSModChrAnim
{
    public static IEnumerable<MethodBase> TargetMethods()
    {
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "anim_obj");
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "draw_obj");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppCalcBattle");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppStartPart");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "_pppCalcPart");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppVertexAp", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppVertexApLc", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppParMatrix", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppAngMove", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppMatrixScl", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppMatrixLoc", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppSoundMonster", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppDrawShapeX", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppSclAccele", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppSclMove", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppDrawMdlTs3", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppScale", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppColor", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppMatrixXYZ", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppChrSizeHMatrix", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppParMatrixKage", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppColAccele", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppColMove", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppPoint", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppAngle", new Type[] { typeof(MainGame.pppPObject), typeof(MainGame.pppCtrlData), typeof(MainGame.pppCtrlTable) });
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppPartDead");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppPartCalc");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppCalcBattleAfter");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppCalcEndChrLight");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppCalcEndCamera");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppSetMapColor2System");
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "pppCalcParMatrix");
    }

    public static bool Prefix()
    {
        return FPSMod3.flip || FPSMod.speed != 2;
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
        //yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "move_obj_motion_batle_speed");
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "_get_obj_speed_ana");
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "move_obj_motion_hero_speed");
        yield return HarmonyLib.AccessTools.Method(typeof(MainGame), "move_obj_hero_chk");
    }

    public static void Prefix(ref float speed)
    {
        speed /= FPSMod.speed;
    }
}

//[HarmonyLib.HarmonyPatch(typeof(MainGame), "IsGameSyncFrame")]
//class SyncFrame
//{
//    public static void Postfix(MainGame __instance, ref bool __result)
//    {
//        __result = true;
//    }
//}

namespace MinstrelSong
{
    public class MSMod : MelonMod
    {
        public static string latestPath = "";
        public static int filenum = 0;
        static MainProg prog = null;
        public static MainGame main = null;
        public static MainGame.GLOBAL_WORK gwk = null;
        static float lastSpeed = 0;
        public static bool updateCam = false;
        public static MethodBase main_loop_back = null;
        public static MethodBase bg_camera_manager = null;
        public static MethodBase yk_make_world_view_matrix = null;
        public static MethodBase move_obj_hero = null;
        public static MainGame.FVECTOR pos = null;
        public static MainGame.FVECTOR old_pos = null;
        public static MainGame.FMATRIX m = null;
        public static MainGame.FVECTOR eye = null;
        public static MainGame.FVECTOR at = null;
        public static MainGame.FVECTOR up = null;
        public static MainGame.FVECTOR offset = null;

        public override void OnUpdate()
        {
            //if(TitleMenu.Instance != null)
            //{
            //    TitleSplashLogoController logoController = HarmonyLib.Traverse.Create(TitleMenu.Instance).Property("splashLogoController").GetValue<TitleSplashLogoController>();
            //    if (logoController != null)
            //    {
            //        logoController.animator.speed = 2f;
            //    }
            //}
            if (prog == null)
            {
                prog = GameObject.FindObjectsOfType<MainProg>()[0];
                Msg("Found MainProg");
            }
            if(main == null && prog != null)
            {
                main = HarmonyLib.Traverse.Create(prog).Property("g").GetValue<MainGame>();
                if (main != null)
                {
                    Msg("Found MainGame");
                }
            }
            if (main != null)
            {
                gwk = HarmonyLib.Traverse.Create(main).Property("gwk").GetValue<MainGame.GLOBAL_WORK>();
                if (gwk.hero_speed != lastSpeed)
                {
                    lastSpeed = gwk.hero_speed;
                }

                //if (updateCam && pos != null && old_pos != null && main.MAPWK != null)
                //{
                //    CameraMove.allow = true;
                //    CameraRotate.allow = CameraMove.allow;

                //    MainGame.VIEW_WORK vw = main.MAPWK.view;
                //    bg_camera_manager.Invoke(main, new object[] { pos, old_pos, vw });

                //    yk_make_world_view_matrix.Invoke(main, new object[] { m, eye, at, up, offset });

                //    CameraMove.allow = false;
                //    CameraRotate.allow = CameraMove.allow;
                //}

                //if (main != null && main_loop_back != null)
                //{
                //    CameraMove.allow = true;
                //    CameraRotate.allow = CameraMove.allow;

                //    MainLoop.allow = true;
                //    main_loop_back.Invoke(main, null);
                //    MainLoop.allow = false;
                //}
            }
        }
    }
}