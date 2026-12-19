using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace SuperClip.Sync
{
    // Minimal QR Code generator (byte mode, versions 1..10, ECC L/M/Q/H).
    // Algorithm follows the ISO/IEC 18004 model: data codewords -> Reed-Solomon ECC ->
    // interleave -> matrix -> 8 masks with penalty scoring -> format/version bits.
    internal static class QrCode
    {
        public const int EccLow = 0;
        public const int EccMedium = 1;
        public const int EccQuartile = 2;
        public const int EccHigh = 3;

        private const int MaxVersion = 10;
        private static readonly int[] EccFormatBits = { 1, 0, 3, 2 };

        // [ecc, version 1..10]
        private static readonly int[,] EccPerBlock = new int[,] {
            { 0,  7, 10, 15, 20, 26, 18, 20, 24, 30, 18 },
            { 0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26 },
            { 0, 13, 22, 18, 26, 18, 24, 18, 22, 20, 24 },
            { 0, 17, 28, 22, 16, 22, 28, 26, 26, 24, 28 }
        };

        private static readonly int[,] NumBlocks = new int[,] {
            { 0, 1, 1, 1, 1, 1, 2, 2, 2, 2, 4 },
            { 0, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5 },
            { 0, 1, 1, 2, 2, 4, 4, 6, 6, 8, 8 },
            { 0, 1, 1, 2, 4, 4, 4, 5, 6, 8, 8 }
        };

        public static bool[,] Encode(string text, int ecl)
        {
            return Encode(text, ecl, 1, MaxVersion);
        }

        public static bool[,] Encode(string text, int ecl, int minVersion, int maxVersion)
        {
            int mask;
            return Encode(text, ecl, minVersion, maxVersion, out mask);
        }

        public static bool[,] Encode(string text, int ecl, int minVersion, int maxVersion, out int chosenMask)
        {
            return Encode(text, ecl, minVersion, maxVersion, -1, out chosenMask);
        }

        // forcedMask < 0: pick the lowest-penalty mask; otherwise use the given mask (tests only).
        public static bool[,] Encode(string text, int ecl, int minVersion, int maxVersion, int forcedMask, out int chosenMask)
        {
            if (ecl < 0 || ecl > 3) throw new ArgumentOutOfRangeException("ecl");
            byte[] data = Encoding.UTF8.GetBytes(text);

            int version = 0;
            for (int v = Math.Max(1, minVersion); v <= Math.Min(MaxVersion, maxVersion); v++)
            {
                int capBits = DataCodewords(v, ecl) * 8;
                int need = 4 + (v <= 9 ? 8 : 16) + data.Length * 8;
                if (need <= capBits) { version = v; break; }
            }
            if (version == 0) throw new ArgumentException("text too long for QR versions 1.." + MaxVersion);

            int dataCodewords = DataCodewords(version, ecl);
            List<bool> bb = new List<bool>();
            AppendBits(bb, 4, 4);                                       // mode: byte
            AppendBits(bb, data.Length, version <= 9 ? 8 : 16);         // character count
            for (int i = 0; i < data.Length; i++) AppendBits(bb, data[i], 8);

            int capBitsTotal = dataCodewords * 8;
            for (int i = 0; i < 4 && bb.Count < capBitsTotal; i++) bb.Add(false);   // terminator
            while (bb.Count % 8 != 0) bb.Add(false);
            for (int pad = 0xEC; bb.Count < capBitsTotal; pad ^= 0xEC ^ 0x11) AppendBits(bb, pad, 8);

            byte[] dataBytes = new byte[dataCodewords];
            for (int i = 0; i < capBitsTotal; i++)
                if (bb[i]) dataBytes[i >> 3] |= (byte)(1 << (7 - (i & 7)));

            int[] codewords = AddEccAndInterleave(dataBytes, version, ecl);

            int size = version * 4 + 17;
            bool[,] modules = new bool[size, size];
            bool[,] isFunc = new bool[size, size];
            DrawFunctionPatterns(modules, isFunc, version, ecl);
            DrawCodewords(modules, isFunc, codewords);

            int bestMask = 0;
            if (forcedMask >= 0 && forcedMask <= 7)
            {
                bestMask = forcedMask;
            }
            else
            {
                int minPenalty = int.MaxValue;
                for (int mask = 0; mask < 8; mask++)
                {
                    ApplyMask(modules, isFunc, mask);
                    DrawFormatBits(modules, isFunc, size, ecl, mask);
                    int penalty = GetPenalty(modules, size);
                    if (penalty < minPenalty) { minPenalty = penalty; bestMask = mask; }
                    ApplyMask(modules, isFunc, mask);
                }
            }
            ApplyMask(modules, isFunc, bestMask);
            DrawFormatBits(modules, isFunc, size, ecl, bestMask);
            chosenMask = bestMask;
            return modules;
        }

        private static int DataCodewords(int version, int ecl)
        {
            return GetNumRawDataModules(version) / 8 - EccPerBlock[ecl, version] * NumBlocks[ecl, version];
        }

        private static int GetNumRawDataModules(int ver)
        {
            int result = (16 * ver + 128) * ver + 64;
            if (ver >= 2)
            {
                int numAlign = ver / 7 + 2;
                result -= (25 * numAlign - 10) * numAlign - 55;
                if (ver >= 7) result -= 36;
            }
            return result;
        }

        private static void AppendBits(List<bool> bb, int value, int len)
        {
            for (int i = len - 1; i >= 0; i--) bb.Add(((value >> i) & 1) != 0);
        }

        // ---------- Reed-Solomon ----------

        private static int[] ReedSolomonComputeDivisor(int degree)
        {
            int[] result = new int[degree];
            result[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < result.Length; j++)
                {
                    result[j] = ReedSolomonMultiply(result[j], root);
                    if (j + 1 < result.Length) result[j] ^= result[j + 1];
                }
                root = ReedSolomonMultiply(root, 0x02);
            }
            return result;
        }

        private static int[] ReedSolomonComputeRemainder(byte[] data, int[] divisor)
        {
            int[] result = new int[divisor.Length];
            for (int i = 0; i < data.Length; i++)
            {
                int factor = data[i] ^ result[0];
                Array.Copy(result, 1, result, 0, result.Length - 1);
                result[result.Length - 1] = 0;
                for (int j = 0; j < result.Length; j++)
                    result[j] ^= ReedSolomonMultiply(divisor[j], factor);
            }
            return result;
        }

        private static int ReedSolomonMultiply(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return z;
        }

        private static int[] AddEccAndInterleave(byte[] data, int version, int ecl)
        {
            int numBlocks = NumBlocks[ecl, version];
            int blockEccLen = EccPerBlock[ecl, version];
            int rawCodewords = GetNumRawDataModules(version) / 8;
            int numShortBlocks = numBlocks - rawCodewords % numBlocks;
            int shortBlockLen = rawCodewords / numBlocks;

            int[][] blocks = new int[numBlocks][];
            int[] rsDiv = ReedSolomonComputeDivisor(blockEccLen);
            int k = 0;
            for (int i = 0; i < numBlocks; i++)
            {
                int datLen = shortBlockLen - blockEccLen + (i < numShortBlocks ? 0 : 1);
                byte[] dat = new byte[datLen];
                Array.Copy(data, k, dat, 0, datLen);
                k += datLen;
                int[] block = new int[shortBlockLen + 1];
                for (int j = 0; j < datLen; j++) block[j] = dat[j];
                int[] ecc = ReedSolomonComputeRemainder(dat, rsDiv);
                Array.Copy(ecc, 0, block, block.Length - blockEccLen, blockEccLen);
                blocks[i] = block;
            }

            int[] result = new int[rawCodewords];
            int idx = 0;
            for (int i = 0; i < blocks[0].Length; i++)
            {
                for (int j = 0; j < numBlocks; j++)
                {
                    // The padding slot between data and ECC in short blocks is skipped.
                    if (i != shortBlockLen - blockEccLen || j >= numShortBlocks)
                    {
                        result[idx++] = blocks[j][i];
                    }
                }
            }
            return result;
        }

        // ---------- function patterns ----------

        private static int[] GetAlignmentPatternPositions(int ver)
        {
            if (ver == 1) return new int[0];
            int numAlign = ver / 7 + 2;
            int step = (ver * 4 + numAlign * 2 + 1) / (numAlign * 2 - 2) * 2;
            int[] result = new int[numAlign];
            result[0] = 6;
            for (int i = numAlign - 1, pos = ver * 4 + 10; i >= 1; i--, pos -= step) result[i] = pos;
            return result;
        }

        private static void DrawFunctionPatterns(bool[,] modules, bool[,] isFunc, int version, int ecl)
        {
            int size = modules.GetLength(0);
            for (int i = 0; i < size; i++)
            {
                SetFunc(modules, isFunc, 6, i, i % 2 == 0);
                SetFunc(modules, isFunc, i, 6, i % 2 == 0);
            }
            DrawFinderPattern(modules, isFunc, 3, 3);
            DrawFinderPattern(modules, isFunc, size - 4, 3);
            DrawFinderPattern(modules, isFunc, 3, size - 4);

            int[] pos = GetAlignmentPatternPositions(version);
            int n = pos.Length;
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++)
                {
                    if ((i == 0 && j == 0) || (i == 0 && j == n - 1) || (i == n - 1 && j == 0)) continue;
                    DrawAlignmentPattern(modules, isFunc, pos[i], pos[j]);
                }
            }
            DrawFormatBits(modules, isFunc, size, ecl, 0);
            DrawVersionBits(modules, isFunc, version, size);
        }

        private static void SetFunc(bool[,] modules, bool[,] isFunc, int x, int y, bool dark)
        {
            modules[y, x] = dark;
            isFunc[y, x] = true;
        }

        private static void DrawFinderPattern(bool[,] modules, bool[,] isFunc, int x, int y)
        {
            int size = modules.GetLength(0);
            for (int dy = -4; dy <= 4; dy++)
            {
                for (int dx = -4; dx <= 4; dx++)
                {
                    int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    int xx = x + dx, yy = y + dy;
                    if (xx < 0 || xx >= size || yy < 0 || yy >= size) continue;
                    SetFunc(modules, isFunc, xx, yy, dist != 2 && dist != 4);
                }
            }
        }

        private static void DrawAlignmentPattern(bool[,] modules, bool[,] isFunc, int x, int y)
        {
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    SetFunc(modules, isFunc, x + dx, y + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
        }

        private static bool GetBit(long x, int i)
        {
            return ((x >> i) & 1) != 0;
        }

        private static void DrawFormatBits(bool[,] modules, bool[,] isFunc, int size, int ecl, int mask)
        {
            int data = EccFormatBits[ecl] << 3 | mask;
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = (data << 10 | rem) ^ 0x5412;

            for (int i = 0; i <= 5; i++) SetFunc(modules, isFunc, 8, i, GetBit(bits, i));
            SetFunc(modules, isFunc, 8, 7, GetBit(bits, 6));
            SetFunc(modules, isFunc, 8, 8, GetBit(bits, 7));
            SetFunc(modules, isFunc, 7, 8, GetBit(bits, 8));
            for (int i = 9; i < 15; i++) SetFunc(modules, isFunc, 14 - i, 8, GetBit(bits, i));

            for (int i = 0; i < 8; i++) SetFunc(modules, isFunc, size - 1 - i, 8, GetBit(bits, i));
            for (int i = 8; i < 15; i++) SetFunc(modules, isFunc, 8, size - 15 + i, GetBit(bits, i));
            SetFunc(modules, isFunc, 8, size - 8, true);
        }

        private static void DrawVersionBits(bool[,] modules, bool[,] isFunc, int version, int size)
        {
            if (version < 7) return;
            int rem = version;
            for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            long bits = ((long)version << 12) | (long)(uint)rem;
            for (int i = 0; i < 18; i++)
            {
                bool bit = GetBit(bits, i);
                int a = size - 11 + i % 3;
                int b = i / 3;
                SetFunc(modules, isFunc, a, b, bit);
                SetFunc(modules, isFunc, b, a, bit);
            }
        }

        private static void DrawCodewords(bool[,] modules, bool[,] isFunc, int[] codewords)
        {
            int size = modules.GetLength(0);
            int i = 0;
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < size; vert++)
                {
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool upward = ((right + 1) & 2) == 0;
                        int y = upward ? size - 1 - vert : vert;
                        if (!isFunc[y, x] && i < codewords.Length * 8)
                        {
                            modules[y, x] = GetBit(codewords[i >> 3], 7 - (i & 7));
                            i++;
                        }
                    }
                }
            }
        }

        private static void ApplyMask(bool[,] modules, bool[,] isFunc, int mask)
        {
            int size = modules.GetLength(0);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    if (isFunc[y, x]) continue;
                    bool invert;
                    switch (mask)
                    {
                        case 0: invert = (x + y) % 2 == 0; break;
                        case 1: invert = y % 2 == 0; break;
                        case 2: invert = x % 3 == 0; break;
                        case 3: invert = (x + y) % 3 == 0; break;
                        case 4: invert = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: invert = x * y % 2 + x * y % 3 == 0; break;
                        case 6: invert = (x * y % 2 + x * y % 3) % 2 == 0; break;
                        default: invert = ((x + y) % 2 + x * y % 3) % 2 == 0; break;
                    }
                    if (invert) modules[y, x] = !modules[y, x];
                }
            }
        }

        // ---------- penalty scoring ----------

        private static int GetPenalty(bool[,] modules, int size)
        {
            int result = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                bool horizontal = pass == 0;
                for (int a = 0; a < size; a++)
                {
                    bool runColor = false;
                    int runLen = 0;
                    int[] runHistory = new int[7];
                    for (int b = 0; b < size; b++)
                    {
                        bool m = horizontal ? modules[a, b] : modules[b, a];
                        if (m == runColor)
                        {
                            runLen++;
                            if (runLen == 5) result += 3;
                            else if (runLen > 5) result++;
                        }
                        else
                        {
                            FinderPenaltyAddHistory(runLen, runHistory, size);
                            if (!runColor) result += FinderPenaltyCountPatterns(runHistory) * 40;
                            runColor = m;
                            runLen = 1;
                        }
                    }
                    result += FinderPenaltyTerminateAndCount(runColor, runLen, runHistory, size) * 40;
                }
            }

            for (int y = 0; y < size - 1; y++)
            {
                for (int x = 0; x < size - 1; x++)
                {
                    bool c = modules[y, x];
                    if (c == modules[y, x + 1] && c == modules[y + 1, x] && c == modules[y + 1, x + 1]) result += 3;
                }
            }

            int dark = 0;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    if (modules[y, x]) dark++;
            int total = size * size;
            int k = (Math.Abs(dark * 20 - total * 10) + total - 1) / total - 1;
            result += k * 10;
            return result;
        }

        private static int FinderPenaltyCountPatterns(int[] h)
        {
            int n = h[1];
            bool core = n > 0 && h[2] == n && h[3] == n * 3 && h[4] == n && h[5] == n;
            return (core && h[0] >= n * 4 && h[6] >= n ? 1 : 0)
                 + (core && h[6] >= n * 4 && h[0] >= n ? 1 : 0);
        }

        private static void FinderPenaltyAddHistory(int currentRunLength, int[] h, int size)
        {
            if (h[0] == 0) currentRunLength += size;
            Array.Copy(h, 0, h, 1, h.Length - 1);
            h[0] = currentRunLength;
        }

        private static int FinderPenaltyTerminateAndCount(bool currentRunColor, int currentRunLength, int[] h, int size)
        {
            if (currentRunColor)
            {
                FinderPenaltyAddHistory(currentRunLength, h, size);
                currentRunLength = 0;
            }
            currentRunLength += size;
            FinderPenaltyAddHistory(currentRunLength, h, size);
            return FinderPenaltyCountPatterns(h);
        }

        // Debug helper (tests): final interleaved codeword stream for the smallest fitting version.
        public static int[] DebugCodewords(string text, int ecl)
        {
            byte[] data = Encoding.UTF8.GetBytes(text);
            int version = 0;
            for (int v = 1; v <= MaxVersion; v++)
            {
                if (4 + (v <= 9 ? 8 : 16) + data.Length * 8 <= DataCodewords(v, ecl) * 8) { version = v; break; }
            }
            int dc = DataCodewords(version, ecl);
            List<bool> bb = new List<bool>();
            AppendBits(bb, 4, 4);
            AppendBits(bb, data.Length, version <= 9 ? 8 : 16);
            for (int i = 0; i < data.Length; i++) AppendBits(bb, data[i], 8);
            for (int i = 0; i < 4 && bb.Count < dc * 8; i++) bb.Add(false);
            while (bb.Count % 8 != 0) bb.Add(false);
            for (int pad = 0xEC; bb.Count < dc * 8; pad ^= 0xEC ^ 0x11) AppendBits(bb, pad, 8);
            byte[] db = new byte[dc];
            for (int i = 0; i < dc * 8; i++) if (bb[i]) db[i >> 3] |= (byte)(1 << (7 - (i & 7)));
            return AddEccAndInterleave(db, version, ecl);
        }

        // ---------- rendering ----------

        public static Bitmap Render(string text, int moduleSize, int quietZone)
        {
            bool[,] m = Encode(text, EccMedium);
            return RenderMatrix(m, moduleSize, quietZone);
        }

        public static Bitmap RenderMatrix(bool[,] m, int moduleSize, int quietZone)
        {
            int n = m.GetLength(0);
            int px = (n + quietZone * 2) * moduleSize;
            Bitmap bmp = new Bitmap(px, px);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                using (SolidBrush b = new SolidBrush(Color.Black))
                {
                    for (int y = 0; y < n; y++)
                        for (int x = 0; x < n; x++)
                            if (m[y, x]) g.FillRectangle(b, (x + quietZone) * moduleSize, (y + quietZone) * moduleSize, moduleSize, moduleSize);
                }
            }
            return bmp;
        }

        // 0/1 rows, no quiet zone - used by tests to compare against reference encoders
        public static string DumpMatrix(bool[,] m)
        {
            StringBuilder sb = new StringBuilder();
            int n = m.GetLength(0);
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++) sb.Append(m[y, x] ? '1' : '0');
                sb.Append('\n');
            }
            return sb.ToString();
        }
    }
}
