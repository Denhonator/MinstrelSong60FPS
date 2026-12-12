// AnimInterpMod.cs  -  MelonLoader (Il2Cpp) mod: converts baked 30 FPS animation data to a 60 FPS
// time base when the game loads it. Needs AnimBlockConverter.cs next to it.
//
// Hooks (all feed the same idempotent converter; each logs once when it first fires):
//   1. MainGame.arcRead_v2(chrRenderCtrl, StrReader, StrReader, ref int, CChrIdRep)      [RVA 0x701830]  PRIMARY loader
//        (reached via chrIF_createObjMem / chrIF_readABAbasicMem / _set_battle_player / _set_battle_monster0 ...)
//   2. MainGame.arcReadExtAnim(chrRenderCtrl, StrReader, ref int, uint[], int, uint, CChrIdRep) [RVA 0x7067D0]
//        only reachable through chrIF_readABAstaticMem / pppLoadChrAnimComplete, may never fire
//   3. MainGame.chrRenderAnim_attachGObj(chrRenderCtrl, ...)                              [RVA 0x6FA460]  catch-all, prefix
//        converts anything still unconverted right before the engine looks the animation up
// After a hook runs, every AnimTop in ctrl.animdata (whole array; animdata_cnt stays 0) that has not been converted yet gets its
// 'animSub' StrReader replaced by one over a rewritten byte[].
//
// IMPORTANT: converted data is in half-frame units. The animation player must therefore advance ONE unit
// per 60 Hz tick (remove any "halve animspeed / step" hook), see README.md.
//
// MelonLoader 0.6+ puts the game's global-namespace types in the "Il2Cpp" namespace. On older versions
// delete the "using Il2Cpp;" line.

using HarmonyLib;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MelonLoader;
using MinstrelSong;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEngine;
using static Il2Cpp.MainGame;

[assembly: MelonInfo(typeof(MSMod), "Minstrel Song Mod", "1.0", "Denhonator")]
[assembly: MelonGame(null, null)]

namespace MinstrelSong
{
    public class MSMod : MelonMod
    {
        internal static MelonLogger.Instance Log;
        internal static MelonPreferences_Entry<bool> Enabled;
        internal static MelonPreferences_Entry<bool> Verbose;
        internal static MelonPreferences_Entry<bool> Interpolate;
        internal static MelonPreferences_Entry<int> QuatLJump;
        // ---- bisect / diagnostics (for tracking down hangs) ----
        internal static MelonPreferences_Entry<bool> Identity;      // wrap blocks in a new reader but leave the bytes untouched
        internal static MelonPreferences_Entry<int> MaxBlocks;      // convert only the first N blocks seen (-1 = all)
        internal static MelonPreferences_Entry<string> SkipTypes;   // comma list of animtypes left untouched, e.g. "14,15"
        internal static MelonPreferences_Entry<string> SkipAnimIds; // comma list of animids left untouched (decimal)
        internal static MelonPreferences_Entry<bool> LogBlocks;     // one log line per converted block (chrid/animid/subs)
        internal static HashSet<int> SkipTypeSet = new HashSet<int>();
        internal static HashSet<uint> SkipAnimIdSet = new HashSet<uint>();

        static void ParseLists()
        {
            SkipTypeSet.Clear(); SkipAnimIdSet.Clear();
            foreach (var t in (SkipTypes.Value ?? "").Split(',')) { int v; if (int.TryParse(t.Trim(), out v)) SkipTypeSet.Add(v); }
            foreach (var t in (SkipAnimIds.Value ?? "").Split(',')) { uint v; if (uint.TryParse(t.Trim(), out v)) SkipAnimIdSet.Add(v); }
        }

        static bool prefsReady;
        internal static MelonPreferences_Entry<bool> UseAttachHook;
        internal static MelonPreferences_Entry<bool> DryRun;

        /// <summary>Creates the preferences once. Called from Prepare() of the patches too, because Harmony may run it before OnInitializeMelon.</summary>
        internal static void EnsurePrefs()
        {
            if (prefsReady) return;
            prefsReady = true;
            var cat = MelonPreferences.CreateCategory("SaGa60Anim");
            Enabled = cat.CreateEntry("Enabled", true, "false = the mod installs NO hooks at all (needs a game restart)");
            Interpolate = cat.CreateEntry("Interpolate", true, "false = only double key lengths (same timing, still 30 FPS poses)");
            Verbose = cat.CreateEntry("Verbose", false, "Log per-load statistics, unhandled animtypes and warnings");
            QuatLJump = cat.CreateEntry("QuatLJumpThreshold", 96, "RLQuatL: max per-component byte delta that is still interpolated");
            UseAttachHook = cat.CreateEntry("UseAttachHook", false, "Also hook chrRenderAnim_attachGObj as a catch-all (hot path, normally not needed)");
            DryRun = cat.CreateEntry("DryRun", false, "DIAGNOSTIC: hooks run and log what they would convert, but NO game data is touched");
            Identity = cat.CreateEntry("Identity", false, "DIAGNOSTIC: replace animSub with an unchanged copy (tests whether swapping the reader alone breaks the game)");
            MaxBlocks = cat.CreateEntry("MaxBlocks", -1, "DIAGNOSTIC: only convert the first N blocks (binary-search a bad block); -1 = all");
            SkipTypes = cat.CreateEntry("SkipTypes", "", "DIAGNOSTIC: comma separated animtypes (decimal) to leave untouched");
            SkipAnimIds = cat.CreateEntry("SkipAnimIds", "", "DIAGNOSTIC: comma separated animids (decimal) whose blocks are left untouched");
            LogBlocks = cat.CreateEntry("LogBlocks", false, "Log one line per converted block: index, chrid, animid, subs (type/keynum/keysize/maxlen)");
            ParseLists(); SkipTypes.OnEntryValueChanged.Subscribe((x, y) => ParseLists()); SkipAnimIds.OnEntryValueChanged.Subscribe((x, y) => ParseLists());
            AnimBlockConverter.QuatLJumpThreshold = QuatLJump.Value;
            QuatLJump.OnEntryValueChanged.Subscribe((x, y) => AnimBlockConverter.QuatLJumpThreshold = y);
        }

        public override void OnInitializeMelon()
        {
            Log = LoggerInstance;
            EnsurePrefs();
            Log.Msg("ready (Enabled=" + Enabled.Value + ", Interpolate=" + Interpolate.Value + ", Identity=" + Identity.Value
                + ", DryRun=" + DryRun.Value + ", UseAttachHook=" + UseAttachHook.Value + ", MaxBlocks=" + MaxBlocks.Value + ")");
        }

        static MainProg prog = null;
        public static MainGame main = null;
        public static MainGame.GLOBAL_WORK gwk = null;

        public override void OnUpdate()
        {
            if (prog == null)
            {
                prog = GameObject.FindObjectsOfType<MainProg>()[0];
                MelonLogger.Msg("Found MainProg");
            }
            if (main == null && prog != null)
            {
                main = HarmonyLib.Traverse.Create(prog).Property("g").GetValue<MainGame>();
                if (main != null)
                {
                    MelonLogger.Msg("Found MainGame");
                }
            }
            if (main != null)
            {
                gwk = HarmonyLib.Traverse.Create(main).Property("gwk").GetValue<MainGame.GLOBAL_WORK>();
            }
        }
    }

    // (ParseLists lives on AnimInterpMod)
    // Hooked methods are not public in the interop assembly, so they are looked up by name.
    internal static class HookUtil
    {
        public static bool Has(string method)
        {
            MSMod.EnsurePrefs();
            if (!MSMod.Enabled.Value) return false;
            bool found = AccessTools.Method(typeof(MainGame), method) != null;
            if (!found) MelonLogger.Error("[SaGa60Anim] MainGame." + method + " not found - this hook is disabled");
            return found;
        }
    }

    [HarmonyPatch]
    internal static class ArcReadV2Patch                       // primary
    {
        static bool Prepare() { return HookUtil.Has("arcRead_v2"); }
        static MethodBase TargetMethod() { return AccessTools.Method(typeof(MainGame), "arcRead_v2"); }
        static void Postfix(chrRenderCtrl __0) { AnimLoader.ConvertAll(__0, "arcRead_v2", false); }
    }

    [HarmonyPatch]
    internal static class ArcReadExtAnimPatch                  // secondary (rarely / never used)
    {
        static bool Prepare() { return HookUtil.Has("arcReadExtAnim"); }
        static MethodBase TargetMethod() { return AccessTools.Method(typeof(MainGame), "arcReadExtAnim"); }
        static void Postfix(chrRenderCtrl __0) { AnimLoader.ConvertAll(__0, "arcReadExtAnim", false); }
    }

    [HarmonyPatch]
    internal static class AttachGObjPatch                      // catch-all, runs before the animation lookup
    {
        static bool Prepare() { MSMod.EnsurePrefs(); return MSMod.UseAttachHook.Value && HookUtil.Has("chrRenderAnim_attachGObj"); }
        static MethodBase TargetMethod() { return AccessTools.Method(typeof(MainGame), "chrRenderAnim_attachGObj"); }
        static void Prefix(chrRenderCtrl __0) { AnimLoader.ConvertAll(__0, "chrRenderAnim_attachGObj", true); }
    }

    internal static class AnimLoader
    {
        const int Il2CppArrayDataOffset = 0x20;   // byte[] data starts 0x20 after the object pointer (x64)

        static readonly HashSet<IntPtr> failed = new HashSet<IntPtr>();
        static readonly HashSet<int> reportedTypes = new HashSet<int>();
        static readonly HashSet<string> firedHooks = new HashSet<string>();
        // ctrls whose animdata shape was already logged
        static readonly HashSet<IntPtr> scanned = new HashSet<IntPtr>();   // ctrls already described in the Verbose log

        /// <param name="incremental">true for the hot catch-all hook (currently same scan; already-converted entries are skipped cheaply).</param>
        public static void ConvertAll(chrRenderCtrl ctrl, string hook, bool incremental)
        {
            if (ctrl == null || !MSMod.Enabled.Value) return;
            try
            {
                if (firedHooks.Add(hook)) MSMod.Log.Msg("hook active: " + hook);
                var arr = ctrl.animdata;
                if (arr == null) return;
                // animdata_cnt (+0x90) is NOT reliable: arcRead_v2 fills the table by index and it stays 0.
                // Scan the whole array; empty slots are null or have no animSub and are skipped.
                int cnt = arr.Length;
                IntPtr key = ctrl.Pointer;
                int first = 0;
                if (MSMod.Verbose.Value && scanned.Add(key))
                {
                    int nonNull = 0, withSub = 0;
                    for (int i = 0; i < cnt; i++)
                    {
                        AnimTop t = arr[i];
                        if (t == null) continue;
                        nonNull++;
                        if (t.animSub != null && t.animSub.Buff != null) withSub++;
                    }
                    MSMod.Log.Msg("[" + hook + "] ctrl animdata: Length=" + arr.Length + " cnt=" + ctrl.animdata_cnt
                        + " max=" + ctrl.animdata_max + " nonNull=" + nonNull + " withAnimSub=" + withSub);
                }
                var st = new ConvertStats();
                int fallback = 0, errors = 0;
                var items = new List<Item>();
                for (int i = first; i < cnt; i++)
                {
                    AnimTop top = arr[i];
                    if (top == null) continue;
                    Item it = Prepare(top);
                    if (it != null) items.Add(it);
                }
                if (MSMod.DryRun.Value)
                {
                    foreach (Item it in items)
                        if (dryRunSeen.Add(it.Top.Pointer))
                            MSMod.Log.Msg("[DryRun] would convert " + Describe(it.Block));
                    return;
                }
                foreach (Item it in items)
                {
                    int r = Commit(it, st, ref fallback);
                    if (r < 0) errors++;
                }
                if (st.Blocks > 0 || errors > 0)
                {
                    MSMod.Log.Msg("[" + hook + "] converted " + st.Blocks + " anim blocks (" + st.KeysIn + " -> " + st.KeysOut + " keys)"
                        + (fallback > 0 ? ", " + fallback + " with lengths-only fallback" : "")
                        + (errors > 0 ? ", " + errors + " LEFT AT 30 FPS (will play too fast)" : ""));
                    if (MSMod.Verbose.Value)
                    {
                        foreach (var kv in st.SubsByType) MSMod.Log.Msg("  animtype 0x" + kv.Key.ToString("X") + ": " + kv.Value + " subs");
                        foreach (int t in st.UnhandledTypes)
                            if (reportedTypes.Add(t)) MSMod.Log.Msg("  animtype 0x" + t.ToString("X") + " copied verbatim (not time keyed / not used by the player)");
                        foreach (string w in st.Warnings) MSMod.Log.Warning("  " + w);
                    }
                }
            }
            catch (Exception e)
            {
                MSMod.Log.Error("ConvertAll failed: " + e);
            }
        }

        // AnimTop pointer -> pointer of the byte[] we installed. A top counts as converted only while its animSub
        // still uses exactly that array (so a recycled AnimTop address is not mistaken for a converted one).
        static readonly Dictionary<IntPtr, IntPtr> installed = new Dictionary<IntPtr, IntPtr>();

        sealed class Item { public AnimTop Top; public StrReader Sub; public Il2CppStructArray<byte> Buff; public int Off, Size, Len; public byte[] Block; }

        /// <summary>Reads and validates one AnimTop; null if nothing to do.</summary>
        static Item Prepare(AnimTop top)
        {
            StrReader sub = top.animSub;
            if (sub == null) return null;
            Il2CppStructArray<byte> buff = sub.Buff;
            if (buff == null) return null;
            IntPtr have;
            if (installed.TryGetValue(top.Pointer, out have) && have == buff.Pointer) return null;   // already converted by us
            if (failed.Contains(top.Pointer)) return null;
            IntPtr data = IntPtr.Add(buff.Pointer, Il2CppArrayDataOffset);
            int len = buff.Length;
            int off = sub.Offset;
            int size = AnimBlockConverter.Measure(i => Marshal.ReadByte(data, i), off, len);
            if (size < 0)
            {
                MSMod.Log.Warning("malformed anim block at offset " + off + " (buffer " + len + ")");
                failed.Add(top.Pointer);
                return null;
            }
            byte[] block = new byte[size];
            Marshal.Copy(IntPtr.Add(data, off), block, 0, size);
            return new Item { Top = top, Sub = sub, Buff = buff, Off = off, Size = size, Len = len, Block = block };
        }

        /// <summary>
        /// Exactly how the game does it: arcRead_v2 gives every AnimTop its OWN byte[] (a CreateCopy of the block) and
        /// points BOTH animTop (+0x18) and animSub (+0x20) at it. We build a new byte[] of the same shape
        /// (prefix + converted block + whatever followed the block) and repoint BOTH readers in place.
        /// Returns 1 = converted, 0 = skipped, -1 = failed.
        /// </summary>
        static int Commit(Item it, ConvertStats st, ref int fallback)
        {
            int idx = blockCounter++;
            uint chrid = it.Size >= 12 ? BitConverter.ToUInt32(it.Block, 0) : 0;
            uint animid = it.Size >= 12 ? BitConverter.ToUInt32(it.Block, 4) : 0;
            int tailLen = it.Len - (it.Off + it.Size);
            if (MSMod.LogBlocks.Value)
                MSMod.Log.Msg("block #" + idx + " off=" + it.Off + " tail=" + tailLen + " " + Describe(it.Block));

            bool skip = (MSMod.MaxBlocks.Value >= 0 && idx >= MSMod.MaxBlocks.Value)
                        || MSMod.SkipAnimIdSet.Contains(animid & 0xFFFFFF) || MSMod.SkipAnimIdSet.Contains(animid);
            if (!skip && MSMod.SkipTypeSet.Count > 0) skip = ContainsType(it.Block, MSMod.SkipTypeSet);
            if (skip) { failed.Add(it.Top.Pointer); return 0; }

            byte[] conv; bool ok;
            if (MSMod.Identity.Value) { conv = it.Block; ok = true; }
            else
            {
                ok = AnimBlockConverter.TryConvert(it.Block, st, MSMod.Interpolate.Value, out conv);
                if (!ok)
                {
                    var st2 = new ConvertStats();
                    ok = AnimBlockConverter.TryConvert(it.Block, st2, false, out conv);
                    foreach (string w in st2.Warnings) st.Warnings.Add(w);
                    if (ok) fallback++;
                }
            }
            if (!ok)
            {
                MSMod.Log.Warning("block #" + idx + " (chrid " + chrid + " animid " + animid + ") could not be converted: "
                    + string.Join("; ", st.Warnings.ToArray()));
                failed.Add(it.Top.Pointer);
                return -1;
            }

            // prefix [0,off) + converted block + tail [off+size, len)
            IntPtr data = IntPtr.Add(it.Buff.Pointer, Il2CppArrayDataOffset);
            int tail = Math.Max(0, tailLen);
            byte[] nb = new byte[it.Off + conv.Length + tail];
            if (it.Off > 0) Marshal.Copy(data, nb, 0, it.Off);
            Buffer.BlockCopy(conv, 0, nb, it.Off, conv.Length);
            if (tail > 0) Marshal.Copy(IntPtr.Add(data, it.Off + it.Size), nb, it.Off + conv.Length, tail);

            var newBuff = new Il2CppStructArray<byte>(nb);
            keepAlive.Add(newBuff);
            // animTop is the reader the loader created for the block; animSub is the one the player uses. Keep them consistent.
            StrReader top2 = it.Top.animTop;
            if (top2 != null && top2.Buff != null && top2.Buff.Pointer == it.Buff.Pointer)
            {
                top2.Buff = newBuff;     // same offset as before (relative to block start)
            }
            it.Sub.Buff = newBuff;
            installed[it.Top.Pointer] = newBuff.Pointer;
            return 1;
        }

        static readonly List<Il2CppStructArray<byte>> keepAlive = new List<Il2CppStructArray<byte>>();

        static readonly HashSet<IntPtr> dryRunSeen = new HashSet<IntPtr>();
        static int blockCounter;

        // header {u32 chrid,u32 animid,u16 subnum,u16 allocID}; subs {u8 type,u8 keysize,u16 keynum,ext[8],keys}
        static string Describe(byte[] b)
        {
            var sb = new System.Text.StringBuilder();
            if (b.Length < 12) return "short";
            int subnum = b[8] | (b[9] << 8);
            sb.Append("chrid=" + BitConverter.ToUInt32(b, 0) + " animid=" + BitConverter.ToUInt32(b, 4) + " subs=" + subnum + " bytes=" + b.Length + " [");
            int pos = 12;
            for (int i = 0; i < subnum && pos + 12 <= b.Length && i < 12; i++)
            {
                int type = b[pos], ksz = b[pos + 1], kn = b[pos + 2] | (b[pos + 3] << 8);
                int maxLen = 0;
                for (int k = 0; k < kn && ksz >= 2; k++)
                {
                    int q = pos + 12 + k * ksz;
                    if (q + 2 > b.Length) break;
                    int l = b[q] | (b[q + 1] << 8);
                    if (l > maxLen) maxLen = l;
                }
                sb.Append(i > 0 ? " " : "").Append("0x" + type.ToString("X") + "/n" + kn + "/k" + ksz + "/max" + maxLen);
                pos += 12 + ((ksz != 0 && kn != 0) ? ksz * kn : 0);
            }
            return sb.Append(subnum > 12 ? " ...]" : "]").ToString();
        }

        static bool ContainsType(byte[] b, HashSet<int> types)
        {
            if (b.Length < 12) return false;
            int subnum = b[8] | (b[9] << 8), pos = 12;
            for (int i = 0; i < subnum && pos + 12 <= b.Length; i++)
            {
                if (types.Contains(b[pos])) return true;
                int ksz = b[pos + 1], kn = b[pos + 2] | (b[pos + 3] << 8);
                pos += 12 + ((ksz != 0 && kn != 0) ? ksz * kn : 0);
            }
            return false;
        }
    }
}
