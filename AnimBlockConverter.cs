// AnimBlockConverter.cs
// Pure managed code (no Il2Cpp / MelonLoader dependency) that rewrites one baked 30 FPS animation
// block (AnimTopH + sub-blocks) into a 60 FPS time base: every key length is doubled and, for
// "hold" (RL) pose tracks, a midpoint key is inserted between consecutive keys.
//
// Block layout (as read by chrRenderAnim_attachGObj / calckey / calcintpol in GameAssembly.dll):
//   AnimTopH : 12 bytes  { u32 chrid, u32 animid, u16 subnum, u16 allocID }
//   sub[subnum]:
//     header : 12 bytes  { u8 animtype, u8 keysize, u16 keynum, u8 ext[8] }
//     keys   : keynum * keysize bytes, every key starts with a u16 "length" (in frames)
//   sub size = 12 + keysize*keynum  (just 12 if keysize==0 or keynum==0)

using System;
using System.Collections.Generic;
using System.IO;

namespace MinstrelSong
{
    public sealed class ConvertStats
    {
        public int Blocks, Subs, KeysIn, KeysOut;
        public readonly Dictionary<int, int> SubsByType = new Dictionary<int, int>();
        public readonly HashSet<int> UnhandledTypes = new HashSet<int>();
        public readonly List<string> Warnings = new List<string>();
    }

    public static class AnimType
    {
        public const int TransL = 0x09;   // RL  : u16 len, i16[3] trans   (/1024)
        public const int QuatL = 0x0A;    // RL  : u16 len, u8[4]  quat    (base + key*range, range = LAST key)
        public const int ScaleL = 0x0B;   // RL  : u16 len, i16[3] scale   (/1024)
        public const int TagA = 0x0E;     // RL  : tag track (hold)
        public const int TagB = 0x0F;     // RL  : tag / texswap track (hold)
        public const int QuatM = 0x12;    // RL  : u16 len, i16[4] quat    (/16384)
        public const int HITransL = 0x19; // Hermite : u16 len, i16[3], u8 slope[]   (tangents are per segment)
        public const int HIScaleL = 0x1B; // Hermite
        public const int HIMQuatM = 0x22; // Hermite
        public const int DefaultPose = 0x38; // not time keyed, copied verbatim
    }

    public static class AnimBlockConverter
    {
        public const int TopHeaderSize = 12;
        public const int SubHeaderSize = 12;

        /// <summary>RLQuatL: max per-component byte delta between two keys that is still interpolated.
        /// Larger jumps (sign flips, cuts) are held instead. Set before converting.</summary>
        public static int QuatLJumpThreshold = 96;

        public static int SubBlockSize(int keysize, int keynum)
        {
            return (keysize != 0 && keynum != 0) ? keysize * keynum + SubHeaderSize : SubHeaderSize;
        }

        /// <summary>Size in bytes of the block starting at 'start', or -1 if it is malformed / runs past 'limit'.
        /// readByte takes an absolute position.</summary>
        public static int Measure(Func<int, int> readByte, int start, int limit)
        {
            if (start < 0 || start + TopHeaderSize > limit) return -1;
            int subnum = readByte(start + 8) | (readByte(start + 9) << 8);
            int pos = start + TopHeaderSize;
            for (int s = 0; s < subnum; s++)
            {
                if (pos + SubHeaderSize > limit) return -1;
                int keysize = readByte(pos + 1);
                int keynum = readByte(pos + 2) | (readByte(pos + 3) << 8);
                pos += SubBlockSize(keysize, keynum);
                if (pos > limit) return -1;
            }
            return pos - start;
        }

        public static int Measure(byte[] data, int start)
        {
            return Measure(i => data[i], start, data.Length);
        }

        /// <summary>Convert one block (src.Length must equal Measure()). Returns false (result=null) on any problem;
        /// the caller should then leave the block alone.</summary>
        public static bool TryConvert(byte[] src, ConvertStats st, out byte[] result)
        {
            return TryConvert(src, st, true, out result);
        }

        /// <param name="interpolate">false = only double key lengths (no midpoint keys): same timing, 30 FPS pose changes.
        /// Used as a fallback when a block can't be interpolated, so its playback speed still matches the rest.</param>
        public static bool TryConvert(byte[] src, ConvertStats st, bool interpolate, out byte[] result)
        {
            result = null;
            if (st == null) st = new ConvertStats();
            if (Measure(src, 0) != src.Length) return Fail(st, "block size mismatch");

            int subnum = U16(src, 8);
            var o = new MemoryStream(src.Length * 2 + 16);
            o.Write(src, 0, TopHeaderSize);

            int pos = TopHeaderSize;
            int keysIn = 0, keysOut = 0;
            for (int s = 0; s < subnum; s++)
            {
                int type = src[pos], keysize = src[pos + 1], keynum = U16(src, pos + 2);
                int size = SubBlockSize(keysize, keynum);
                int keysStart = pos + SubHeaderSize;

                byte[] keys = null;
                int newKeynum = keynum;
                if (keysize != 0 && keynum != 0)
                {
                    if (!ConvertKeys(type, src, keysStart, keysize, keynum, interpolate, st, out keys, out newKeynum))
                        return false;
                    if (newKeynum > 0xFFFF) return Fail(st, "keynum overflow in sub " + s);
                }

                byte[] hdr = new byte[SubHeaderSize];
                Buffer.BlockCopy(src, pos, hdr, 0, SubHeaderSize);
                hdr[2] = (byte)(newKeynum & 0xFF);
                hdr[3] = (byte)(newKeynum >> 8);
                o.Write(hdr, 0, SubHeaderSize);
                if (keys != null) o.Write(keys, 0, keys.Length);

                keysIn += (keysize != 0) ? keynum : 0;
                keysOut += (keysize != 0) ? newKeynum : 0;
                int c;
                st.SubsByType.TryGetValue(type, out c);
                st.SubsByType[type] = c + 1;
                st.Subs++;
                pos += size;
            }
            st.Blocks++;
            st.KeysIn += keysIn;
            st.KeysOut += keysOut;
            result = o.ToArray();
            return true;
        }

        // ------------------------------------------------------------------------------------------

        delegate void MidFn(byte[] src, int a, int b, byte[] dst, int d);

        static bool ConvertKeys(int type, byte[] src, int ks, int keysize, int keynum, bool interpolate,
                                ConvertStats st, out byte[] keys, out int newKeynum)
        {
            keys = null; newKeynum = keynum;
            if (!interpolate && (type == AnimType.TransL || type == AnimType.ScaleL || type == AnimType.QuatM || type == AnimType.QuatL))
                return DoubleOnly(type, src, ks, keysize, keynum, st, null, out keys);
            switch (type)
            {
                case AnimType.TransL:
                case AnimType.ScaleL:
                    if (keysize == 8) return ExpandRL(src, ks, keysize, keynum, keynum, MidI16x3, st, out keys, out newKeynum);
                    return DoubleOnly(type, src, ks, keysize, keynum, st, "unexpected keysize", out keys);
                case AnimType.QuatM:
                    if (keysize == 10) return ExpandRL(src, ks, keysize, keynum, keynum, MidQuatM, st, out keys, out newKeynum);
                    return DoubleOnly(type, src, ks, keysize, keynum, st, "unexpected keysize", out keys);
                case AnimType.QuatL:
                    // last key is the per-component range record, never interpolate into/out of it
                    if (keysize == 6 && keynum >= 3) return ExpandRL(src, ks, keysize, keynum, keynum - 1, MidQuatL, st, out keys, out newKeynum);
                    return DoubleOnly(type, src, ks, keysize, keynum, st, null, out keys);
                case AnimType.TagA:
                case AnimType.TagB:
                case AnimType.HITransL:
                case AnimType.HIScaleL:
                case AnimType.HIMQuatM:
                    return DoubleOnly(type, src, ks, keysize, keynum, st, null, out keys);
                default:
                    // Not consumed by the engine's key player (or not time keyed): copy verbatim.
                    st.UnhandledTypes.Add(type);
                    keys = new byte[keysize * keynum];
                    Buffer.BlockCopy(src, ks, keys, 0, keys.Length);
                    return true;
            }
        }

        /// <summary>Copy keys, doubling only the length field (Hermite / tag / unknown-layout RL tracks).</summary>
        static bool DoubleOnly(int type, byte[] src, int ks, int keysize, int keynum, ConvertStats st, string why, out byte[] keys)
        {
            keys = null;
            if (keysize < 2) return Fail(st, "type 0x" + type.ToString("X") + " keysize<2");
            if (why != null) st.Warnings.Add("type 0x" + type.ToString("X") + ": " + why + " (" + keysize + "), lengths doubled only");
            keys = new byte[keysize * keynum];
            Buffer.BlockCopy(src, ks, keys, 0, keys.Length);
            for (int k = 0; k < keynum; k++)
            {
                int p = k * keysize;
                int len = keys[p] | (keys[p + 1] << 8);
                if (len * 2 > 0xFFFF) return Fail(st, "length overflow");
                PutU16(keys, p, len * 2);
            }
            return true;
        }

        /// <summary>Hold-track expansion. Keys [0,poseCount) are poses; keys beyond that are copied (length doubled).
        /// (v,L) followed by v'  ->  (v, 2L-1), (mid(v,v'), 1)   which equals linear interpolation sampled at half frames.</summary>
        static bool ExpandRL(byte[] src, int ks, int keysize, int keynum, int poseCount, MidFn mid,
                             ConvertStats st, out byte[] keys, out int newKeynum)
        {
            keys = null; newKeynum = 0;
            var o = new MemoryStream(keysize * keynum * 2 + 16);
            byte[] tmp = new byte[keysize];
            for (int k = 0; k < keynum; k++)
            {
                int p = ks + k * keysize;
                int len = U16(src, p);
                if (len * 2 > 0xFFFF) return Fail(st, "length overflow");
                bool hasNext = (k + 1 < poseCount) && k < poseCount;
                if (hasNext && len >= 1)
                {
                    Buffer.BlockCopy(src, p, tmp, 0, keysize);
                    PutU16(tmp, 0, len * 2 - 1);
                    o.Write(tmp, 0, keysize);
                    PutU16(tmp, 0, 1);
                    mid(src, p + 2, p + keysize + 2, tmp, 2);
                    o.Write(tmp, 0, keysize);
                    newKeynum += 2;
                }
                else
                {
                    Buffer.BlockCopy(src, p, tmp, 0, keysize);
                    PutU16(tmp, 0, len * 2);
                    o.Write(tmp, 0, keysize);
                    newKeynum++;
                }
            }
            keys = o.ToArray();
            return true;
        }

        // ---- midpoint functions: src[a..], src[b..] -> dst[d..] (payload bytes only) ----------------

        static void MidI16x3(byte[] s, int a, int b, byte[] dst, int d)
        {
            for (int c = 0; c < 3; c++)
            {
                int va = (short)(s[a + 2 * c] | (s[a + 2 * c + 1] << 8));
                int vb = (short)(s[b + 2 * c] | (s[b + 2 * c + 1] << 8));
                PutI16(dst, d + 2 * c, (va + vb) >> 1);
            }
        }

        static void MidQuatM(byte[] s, int a, int b, byte[] dst, int d)
        {
            double[] qa = new double[4], qb = new double[4], m = new double[4];
            double dot = 0, la = 0, lb = 0;
            for (int c = 0; c < 4; c++)
            {
                qa[c] = (short)(s[a + 2 * c] | (s[a + 2 * c + 1] << 8));
                qb[c] = (short)(s[b + 2 * c] | (s[b + 2 * c + 1] << 8));
                dot += qa[c] * qb[c]; la += qa[c] * qa[c]; lb += qb[c] * qb[c];
            }
            double sign = dot < 0 ? -1.0 : 1.0;           // shortest path
            double mm = 0;
            for (int c = 0; c < 4; c++) { m[c] = qa[c] + sign * qb[c]; mm += m[c] * m[c]; }
            double target = 0.5 * (Math.Sqrt(la) + Math.Sqrt(lb));
            mm = Math.Sqrt(mm);
            double scale = mm > 1e-6 ? target / mm : 0;
            for (int c = 0; c < 4; c++)
            {
                double v = mm > 1e-6 ? m[c] * scale : qa[c];
                PutI16(dst, d + 2 * c, (int)Math.Round(v));
            }
        }

        static void MidQuatL(byte[] s, int a, int b, byte[] dst, int d)
        {
            int maxDelta = 0;
            for (int c = 0; c < 4; c++) maxDelta = Math.Max(maxDelta, Math.Abs(s[a + c] - s[b + c]));
            for (int c = 0; c < 4; c++)
                dst[d + c] = maxDelta > QuatLJumpThreshold ? s[a + c] : (byte)((s[a + c] + s[b + c] + 1) >> 1);
        }

        // ---- helpers -------------------------------------------------------------------------------

        static bool Fail(ConvertStats st, string msg) { st.Warnings.Add(msg); return false; }
        static int U16(byte[] b, int p) { return b[p] | (b[p + 1] << 8); }
        static void PutU16(byte[] b, int p, int v) { b[p] = (byte)(v & 0xFF); b[p + 1] = (byte)((v >> 8) & 0xFF); }
        static void PutI16(byte[] b, int p, int v)
        {
            if (v > short.MaxValue) v = short.MaxValue; else if (v < short.MinValue) v = short.MinValue;
            PutU16(b, p, v & 0xFFFF);
        }
    }
}
