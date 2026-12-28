using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace MediaForge
{
    public static class PngQuantEncoder
    {
        private static readonly uint[] CrcTable = BuildCrcTable();

        private struct RgbaColor
        {
            public byte R;
            public byte G;
            public byte B;
            public byte A;

            public RgbaColor(byte r, byte g, byte b, byte a)
            {
                R = r;
                G = g;
                B = b;
                A = a;
            }
        }

        private sealed class ColorBox
        {
            public List<RgbaColor> Samples;
            public int MinR, MaxR, MinG, MaxG, MinB, MaxB, MinA, MaxA;

            public ColorBox(List<RgbaColor> samples)
            {
                Samples = samples;
                RecomputeBounds();
            }

            public void RecomputeBounds()
            {
                MinR = 255; MaxR = 0;
                MinG = 255; MaxG = 0;
                MinB = 255; MaxB = 0;
                MinA = 255; MaxA = 0;

                for (int i = 0; i < Samples.Count; i++)
                {
                    RgbaColor c = Samples[i];
                    if (c.R < MinR) MinR = c.R;
                    if (c.R > MaxR) MaxR = c.R;
                    if (c.G < MinG) MinG = c.G;
                    if (c.G > MaxG) MaxG = c.G;
                    if (c.B < MinB) MinB = c.B;
                    if (c.B > MaxB) MaxB = c.B;
                    if (c.A < MinA) MinA = c.A;
                    if (c.A > MaxA) MaxA = c.A;
                }
            }

            public int WeightedSpreadScore()
            {
                if (Samples.Count <= 1) return 0;
                int dr = MaxR - MinR;
                int dg = MaxG - MinG;
                int db = MaxB - MinB;
                int da = (int)((MaxA - MinA) * 1.6);
                int maxRange = dr;
                if (dg > maxRange) maxRange = dg;
                if (db > maxRange) maxRange = db;
                if (da > maxRange) maxRange = da;
                if (maxRange <= 0) return 0;
                // Weight by log-ish population so populous boxes split preferentially without ignoring small alpha accents
                return maxRange * (int)Math.Sqrt(Samples.Count);
            }

            public int DominantChannel()
            {
                int dr = MaxR - MinR;
                int dg = MaxG - MinG;
                int db = MaxB - MinB;
                int da = (int)((MaxA - MinA) * 1.6);
                if (da >= dr && da >= dg && da >= db) return 3;
                if (dg >= dr && dg >= db) return 1;
                if (dr >= db) return 0;
                return 2;
            }

            public RgbaColor ComputeCentroid()
            {
                if (Samples.Count == 0) return new RgbaColor(0, 0, 0, 0);
                long sumR = 0, sumG = 0, sumB = 0, sumA = 0;
                long weightRgb = 0;
                for (int i = 0; i < Samples.Count; i++)
                {
                    RgbaColor c = Samples[i];
                    int w = c.A + 1;
                    sumR += (long)c.R * w;
                    sumG += (long)c.G * w;
                    sumB += (long)c.B * w;
                    weightRgb += w;
                    sumA += c.A;
                }
                byte r = (byte)Math.Min(255, Math.Max(0, (int)((sumR + weightRgb / 2) / weightRgb)));
                byte g = (byte)Math.Min(255, Math.Max(0, (int)((sumG + weightRgb / 2) / weightRgb)));
                byte b = (byte)Math.Min(255, Math.Max(0, (int)((sumB + weightRgb / 2) / weightRgb)));
                byte a = (byte)Math.Min(255, Math.Max(0, (int)((sumA + Samples.Count / 2) / Samples.Count)));
                return new RgbaColor(r, g, b, a);
            }
        }

        public static byte[] EncodeQuantizedRgbaPng(Bitmap srcArgb, int maxColors, bool applyDither)
        {
            if (maxColors < 2) maxColors = 2;
            if (maxColors > 256) maxColors = 256;

            int width = srcArgb.Width;
            int height = srcArgb.Height;
            int pixelCount = width * height;
            byte[] bgra = ExtractBgraBytes(srcArgb);

            bool hasZeroAlpha = false;
            int step = Math.Max(1, pixelCount / 65536);

            // First check if image already has <= maxColors unique RGBA values (lossless palette!)
            Dictionary<uint, int> uniqueMap = new Dictionary<uint, int>();
            bool exceededUnique = false;
            for (int i = 0; i < pixelCount; i++)
            {
                int off = i * 4;
                byte b = bgra[off];
                byte g = bgra[off + 1];
                byte r = bgra[off + 2];
                byte a = bgra[off + 3];
                if (a == 0)
                {
                    hasZeroAlpha = true;
                    r = 0; g = 0; b = 0;
                }
                if (!exceededUnique)
                {
                    uint key = ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
                    if (!uniqueMap.ContainsKey(key))
                    {
                        uniqueMap[key] = uniqueMap.Count;
                        if (uniqueMap.Count > maxColors)
                        {
                            exceededUnique = true;
                        }
                    }
                }
            }

            RgbaColor[] palette;
            byte[] indices = new byte[pixelCount];

            if (!exceededUnique && uniqueMap.Count > 0)
            {
                palette = new RgbaColor[uniqueMap.Count];
                foreach (KeyValuePair<uint, int> kv in uniqueMap)
                {
                    uint k = kv.Key;
                    palette[kv.Value] = new RgbaColor(
                        (byte)((k >> 16) & 0xFF),
                        (byte)((k >> 8) & 0xFF),
                        (byte)(k & 0xFF),
                        (byte)((k >> 24) & 0xFF));
                }
                for (int i = 0; i < pixelCount; i++)
                {
                    int off = i * 4;
                    byte b = bgra[off];
                    byte g = bgra[off + 1];
                    byte r = bgra[off + 2];
                    byte a = bgra[off + 3];
                    if (a == 0) { r = 0; g = 0; b = 0; }
                    uint key = ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
                    indices[i] = (byte)uniqueMap[key];
                }
            }
            else
            {
                List<RgbaColor> samples = new List<RgbaColor>(Math.Min(pixelCount, 70000));
                for (int i = 0; i < pixelCount; i += step)
                {
                    int off = i * 4;
                    byte a = bgra[off + 3];
                    if (a == 0)
                    {
                        hasZeroAlpha = true;
                        continue;
                    }
                    samples.Add(new RgbaColor(bgra[off + 2], bgra[off + 1], bgra[off], a));
                }

                // If image was very sparse on non-zero pixels, scan all pixels
                if (samples.Count < 256 && step > 1)
                {
                    samples.Clear();
                    for (int i = 0; i < pixelCount; i++)
                    {
                        int off = i * 4;
                        byte a = bgra[off + 3];
                        if (a == 0) continue;
                        samples.Add(new RgbaColor(bgra[off + 2], bgra[off + 1], bgra[off], a));
                        if (samples.Count >= 65536) break;
                    }
                }

                List<RgbaColor> palList = new List<RgbaColor>(maxColors);
                if (hasZeroAlpha)
                {
                    palList.Add(new RgbaColor(0, 0, 0, 0));
                }

                int remainingSlots = maxColors - palList.Count;
                if (samples.Count > 0 && remainingSlots > 0)
                {
                    List<ColorBox> boxes = new List<ColorBox>();
                    boxes.Add(new ColorBox(samples));

                    while (boxes.Count < remainingSlots)
                    {
                        int bestIdx = -1;
                        int bestScore = 0;
                        for (int bIdx = 0; bIdx < boxes.Count; bIdx++)
                        {
                            int sc = boxes[bIdx].WeightedSpreadScore();
                            if (sc > bestScore)
                            {
                                bestScore = sc;
                                bestIdx = bIdx;
                            }
                        }
                        if (bestIdx < 0 || bestScore <= 0) break;

                        ColorBox target = boxes[bestIdx];
                        int ch = target.DominantChannel();
                        target.Samples.Sort(delegate(RgbaColor x, RgbaColor y)
                        {
                            if (ch == 0) return x.R.CompareTo(y.R);
                            if (ch == 1) return x.G.CompareTo(y.G);
                            if (ch == 2) return x.B.CompareTo(y.B);
                            return x.A.CompareTo(y.A);
                        });

                        int mid = target.Samples.Count / 2;
                        if (mid <= 0 || mid >= target.Samples.Count) break;

                        List<RgbaColor> left = target.Samples.GetRange(0, mid);
                        List<RgbaColor> right = target.Samples.GetRange(mid, target.Samples.Count - mid);
                        boxes[bestIdx] = new ColorBox(left);
                        boxes.Add(new ColorBox(right));
                    }

                    for (int i = 0; i < boxes.Count; i++)
                    {
                        palList.Add(boxes[i].ComputeCentroid());
                    }
                }
                else if (palList.Count == 0)
                {
                    palList.Add(new RgbaColor(0, 0, 0, 255));
                }

                palette = palList.ToArray();
                MapPixelsToPalette(bgra, width, height, palette, hasZeroAlpha, applyDither, indices);
            }

            using (MemoryStream ms = new MemoryStream())
            {
                WriteIndexedPng(ms, indices, width, height, palette);
                return ms.ToArray();
            }
        }

        private static void MapPixelsToPalette(
            byte[] bgra, int width, int height,
            RgbaColor[] palette, bool hasZeroAlpha, bool applyDither, byte[] indices)
        {
            int palLen = palette.Length;
            int startNonZero = hasZeroAlpha ? 1 : 0;

            // 5-bit R, 5-bit G, 5-bit B, 4-bit A cache (524,288 slots, 512 KB) for O(1) lookup
            // Value = (paletteIndex + 1), 0 = cache miss
            byte[] cache = new byte[1 << 19];

            if (!applyDither)
            {
                int total = width * height;
                for (int i = 0; i < total; i++)
                {
                    int off = i * 4;
                    byte a = bgra[off + 3];
                    if (a == 0 && hasZeroAlpha)
                    {
                        indices[i] = 0;
                        continue;
                    }
                    indices[i] = FindNearestCached(bgra[off + 2], bgra[off + 1], bgra[off], a, palette, startNonZero, palLen, cache);
                }
                return;
            }

            // Gentle Sierra-Lite error diffusion (clamped so fully transparent stays 0 and opaque stays 255)
            float[] errCurr = new float[(width + 2) * 4];
            float[] errNext = new float[(width + 2) * 4];

            for (int y = 0; y < height; y++)
            {
                Array.Clear(errNext, 0, errNext.Length);
                int rowBase = y * width;
                for (int x = 0; x < width; x++)
                {
                    int idx = rowBase + x;
                    int off = idx * 4;
                    byte origB = bgra[off];
                    byte origG = bgra[off + 1];
                    byte origR = bgra[off + 2];
                    byte origA = bgra[off + 3];

                    if (origA == 0 && hasZeroAlpha)
                    {
                        indices[idx] = 0;
                        continue;
                    }

                    int eOff = (x + 1) * 4;
                    int r = ClampByte((int)(origR + errCurr[eOff]));
                    int g = ClampByte((int)(origG + errCurr[eOff + 1]));
                    int b = ClampByte((int)(origB + errCurr[eOff + 2]));
                    int a = origA == 255 ? 255 : ClampByte((int)(origA + errCurr[eOff + 3]));

                    byte palIdx = FindNearestCached((byte)r, (byte)g, (byte)b, (byte)a, palette, startNonZero, palLen, cache);
                    indices[idx] = palIdx;

                    RgbaColor chosen = palette[palIdx];
                    // Attenuate error slightly (0.72f) for clean, noise-free UI/graphics compression
                    float dr = (r - chosen.R) * 0.72f;
                    float dg = (g - chosen.G) * 0.72f;
                    float db = (b - chosen.B) * 0.72f;
                    float da = (origA == 255) ? 0f : (a - chosen.A) * 0.65f;

                    int rightOff = (x + 2) * 4;
                    errCurr[rightOff] += dr * 0.50f;
                    errCurr[rightOff + 1] += dg * 0.50f;
                    errCurr[rightOff + 2] += db * 0.50f;
                    errCurr[rightOff + 3] += da * 0.50f;

                    int downLeftOff = x * 4;
                    errNext[downLeftOff] += dr * 0.25f;
                    errNext[downLeftOff + 1] += dg * 0.25f;
                    errNext[downLeftOff + 2] += db * 0.25f;
                    errNext[downLeftOff + 3] += da * 0.25f;

                    int downOff = (x + 1) * 4;
                    errNext[downOff] += dr * 0.25f;
                    errNext[downOff + 1] += dg * 0.25f;
                    errNext[downOff + 2] += db * 0.25f;
                    errNext[downOff + 3] += da * 0.25f;
                }

                float[] swap = errCurr;
                errCurr = errNext;
                errNext = swap;
            }
        }

        private static byte FindNearestCached(
            byte r, byte g, byte b, byte a,
            RgbaColor[] palette, int startIdx, int palLen, byte[] cache)
        {
            int key = ((r >> 3) << 14) | ((g >> 3) << 9) | ((b >> 3) << 4) | (a >> 4);
            byte cached = cache[key];
            if (cached != 0)
            {
                return (byte)(cached - 1);
            }

            int bestIdx = startIdx < palLen ? startIdx : 0;
            long bestDist = long.MaxValue;
            for (int i = startIdx; i < palLen; i++)
            {
                RgbaColor p = palette[i];
                int dr = r - p.R;
                int dg = g - p.G;
                int db = b - p.B;
                int da = a - p.A;
                // Perceptual RGB + strong alpha weighting
                long dist = (long)(dr * dr) * 2 + (long)(dg * dg) * 4 + (long)(db * db) * 2 + (long)(da * da) * 9;
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestIdx = i;
                    if (dist == 0) break;
                }
            }

            if (bestIdx < 255)
            {
                cache[key] = (byte)(bestIdx + 1);
            }
            return (byte)bestIdx;
        }

        private static void WriteIndexedPng(Stream outStream, byte[] indices, int width, int height, RgbaColor[] palette)
        {
            // PNG Signature
            byte[] sig = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 };
            outStream.Write(sig, 0, sig.Length);

            // IHDR
            byte[] ihdr = new byte[13];
            WriteBE32(ihdr, 0, (uint)width);
            WriteBE32(ihdr, 4, (uint)height);
            ihdr[8] = 8; // bit depth
            ihdr[9] = 3; // indexed color
            ihdr[10] = 0; // deflate
            ihdr[11] = 0; // adaptive filter
            ihdr[12] = 0; // no interlace
            WriteChunk(outStream, "IHDR", ihdr);

            // PLTE
            byte[] plte = new byte[palette.Length * 3];
            int lastNonOpaque = -1;
            for (int i = 0; i < palette.Length; i++)
            {
                plte[i * 3] = palette[i].R;
                plte[i * 3 + 1] = palette[i].G;
                plte[i * 3 + 2] = palette[i].B;
                if (palette[i].A < 255)
                {
                    lastNonOpaque = i;
                }
            }
            WriteChunk(outStream, "PLTE", plte);

            // tRNS (full 8-bit alpha per palette entry up to last non-opaque entry)
            if (lastNonOpaque >= 0)
            {
                byte[] trns = new byte[lastNonOpaque + 1];
                for (int i = 0; i <= lastNonOpaque; i++)
                {
                    trns[i] = palette[i].A;
                }
                WriteChunk(outStream, "tRNS", trns);
            }

            // Build adaptive filtered scanlines (None vs Sub vs Up per row)
            int stride = width + 1;
            byte[] filtered = new byte[stride * height];
            byte[] candSub = new byte[width];
            byte[] candUp = new byte[width];

            for (int y = 0; y < height; y++)
            {
                int srcRow = y * width;
                int dstRow = y * stride;

                int scoreNone = 0;
                int scoreSub = 0;
                int scoreUp = 0;

                for (int x = 0; x < width; x++)
                {
                    byte cur = indices[srcRow + x];
                    byte left = x > 0 ? indices[srcRow + x - 1] : (byte)0;
                    byte up = y > 0 ? indices[srcRow - width + x] : (byte)0;

                    byte fSub = (byte)(cur - left);
                    byte fUp = (byte)(cur - up);
                    candSub[x] = fSub;
                    candUp[x] = fUp;

                    scoreNone += Math.Abs((int)(sbyte)cur);
                    scoreSub += Math.Abs((int)(sbyte)fSub);
                    scoreUp += Math.Abs((int)(sbyte)fUp);
                }

                if (scoreNone <= scoreSub && scoreNone <= scoreUp)
                {
                    filtered[dstRow] = 0;
                    Buffer.BlockCopy(indices, srcRow, filtered, dstRow + 1, width);
                }
                else if (scoreSub <= scoreUp)
                {
                    filtered[dstRow] = 1;
                    Buffer.BlockCopy(candSub, 0, filtered, dstRow + 1, width);
                }
                else
                {
                    filtered[dstRow] = 2;
                    Buffer.BlockCopy(candUp, 0, filtered, dstRow + 1, width);
                }
            }

            // RFC 1950 Zlib stream: 2-byte header + DeflateStream(Optimal) + 4-byte BE Adler32
            byte[] idatPayload;
            using (MemoryStream zms = new MemoryStream())
            {
                zms.WriteByte(0x78);
                zms.WriteByte(0xDA);
                using (DeflateStream ds = new DeflateStream(zms, CompressionLevel.Optimal, true))
                {
                    ds.Write(filtered, 0, filtered.Length);
                }
                uint adler = ComputeAdler32(filtered);
                byte[] adlerBytes = new byte[4];
                WriteBE32(adlerBytes, 0, adler);
                zms.Write(adlerBytes, 0, 4);
                idatPayload = zms.ToArray();
            }

            WriteChunk(outStream, "IDAT", idatPayload);
            WriteChunk(outStream, "IEND", new byte[0]);
        }

        private static void WriteChunk(Stream s, string type, byte[] data)
        {
            byte[] lenBytes = new byte[4];
            WriteBE32(lenBytes, 0, (uint)data.Length);
            s.Write(lenBytes, 0, 4);

            byte[] typeBytes = new byte[] { (byte)type[0], (byte)type[1], (byte)type[2], (byte)type[3] };
            s.Write(typeBytes, 0, 4);

            if (data.Length > 0)
            {
                s.Write(data, 0, data.Length);
            }

            uint crc = 0xFFFFFFFFu;
            crc = UpdateCrc(crc, typeBytes, 0, 4);
            crc = UpdateCrc(crc, data, 0, data.Length);
            crc ^= 0xFFFFFFFFu;

            byte[] crcBytes = new byte[4];
            WriteBE32(crcBytes, 0, crc);
            s.Write(crcBytes, 0, 4);
        }

        private static void WriteBE32(byte[] buf, int offset, uint val)
        {
            buf[offset] = (byte)((val >> 24) & 0xFF);
            buf[offset + 1] = (byte)((val >> 16) & 0xFF);
            buf[offset + 2] = (byte)((val >> 8) & 0xFF);
            buf[offset + 3] = (byte)(val & 0xFF);
        }

        private static uint ComputeAdler32(byte[] data)
        {
            const uint Mod = 65521u;
            uint s1 = 1u;
            uint s2 = 0u;
            int i = 0;
            int len = data.Length;
            while (i < len)
            {
                int chunkEnd = i + 5552;
                if (chunkEnd > len) chunkEnd = len;
                while (i < chunkEnd)
                {
                    s1 += data[i++];
                    s2 += s1;
                }
                s1 %= Mod;
                s2 %= Mod;
            }
            return (s2 << 16) | s1;
        }

        private static uint[] BuildCrcTable()
        {
            uint[] table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                {
                    if ((c & 1u) != 0) c = 0xEDB88320u ^ (c >> 1);
                    else c >>= 1;
                }
                table[n] = c;
            }
            return table;
        }

        private static uint UpdateCrc(uint crc, byte[] buf, int offset, int count)
        {
            for (int i = 0; i < count; i++)
            {
                crc = CrcTable[(crc ^ buf[offset + i]) & 0xFF] ^ (crc >> 8);
            }
            return crc;
        }

        private static int ClampByte(int v)
        {
            if (v < 0) return 0;
            if (v > 255) return 255;
            return v;
        }

        public static byte[] ExtractBgraBytes(Bitmap src)
        {
            int w = src.Width;
            int h = src.Height;
            byte[] result = new byte[w * h * 4];
            Rectangle rect = new Rectangle(0, 0, w, h);

            Bitmap source32 = src;
            bool ownsCopy = false;
            if (src.PixelFormat != PixelFormat.Format32bppArgb)
            {
                source32 = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(source32))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImage(src, 0, 0, w, h);
                }
                ownsCopy = true;
            }

            try
            {
                BitmapData bd = source32.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    int rowBytes = w * 4;
                    if (bd.Stride == rowBytes)
                    {
                        Marshal.Copy(bd.Scan0, result, 0, result.Length);
                    }
                    else
                    {
                        for (int y = 0; y < h; y++)
                        {
                            IntPtr rowPtr = IntPtr.Add(bd.Scan0, y * bd.Stride);
                            Marshal.Copy(rowPtr, result, y * rowBytes, rowBytes);
                        }
                    }
                }
                finally
                {
                    source32.UnlockBits(bd);
                }
            }
            finally
            {
                if (ownsCopy) source32.Dispose();
            }
            return result;
        }

        public static Bitmap ResizeRgbaPremultiplied(Bitmap srcArgb, int newW, int newH)
        {
            if (newW < 1) newW = 1;
            if (newH < 1) newH = 1;

            int oldW = srcArgb.Width;
            int oldH = srcArgb.Height;
            byte[] srcBytes = ExtractBgraBytes(srcArgb);

            // Premultiply alpha explicitly into Format32bppPArgb to eliminate dark fringe halos
            using (Bitmap pSrc = new Bitmap(oldW, oldH, PixelFormat.Format32bppPArgb))
            {
                byte[] premul = new byte[srcBytes.Length];
                for (int i = 0; i < srcBytes.Length; i += 4)
                {
                    int a = srcBytes[i + 3];
                    if (a == 255)
                    {
                        premul[i] = srcBytes[i];
                        premul[i + 1] = srcBytes[i + 1];
                        premul[i + 2] = srcBytes[i + 2];
                        premul[i + 3] = 255;
                    }
                    else if (a > 0)
                    {
                        premul[i] = (byte)((srcBytes[i] * a + 127) / 255);
                        premul[i + 1] = (byte)((srcBytes[i + 1] * a + 127) / 255);
                        premul[i + 2] = (byte)((srcBytes[i + 2] * a + 127) / 255);
                        premul[i + 3] = (byte)a;
                    }
                }

                Rectangle oldRect = new Rectangle(0, 0, oldW, oldH);
                BitmapData pData = pSrc.LockBits(oldRect, ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    int rowBytes = oldW * 4;
                    for (int y = 0; y < oldH; y++)
                    {
                        Marshal.Copy(premul, y * rowBytes, IntPtr.Add(pData.Scan0, y * pData.Stride), rowBytes);
                    }
                }
                finally
                {
                    pSrc.UnlockBits(pData);
                }

                using (Bitmap pDst = new Bitmap(newW, newH, PixelFormat.Format32bppPArgb))
                {
                    using (Graphics g = Graphics.FromImage(pDst))
                    {
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.CompositingQuality = CompositingQuality.HighQuality;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.SmoothingMode = SmoothingMode.HighQuality;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        using (ImageAttributes ia = new ImageAttributes())
                        {
                            ia.SetWrapMode(WrapMode.TileFlipXY);
                            g.DrawImage(pSrc, new Rectangle(0, 0, newW, newH), 0, 0, oldW, oldH, GraphicsUnit.Pixel, ia);
                        }
                    }

                    // Unpremultiply cleanly back into straight Format32bppArgb
                    byte[] pDstBytes = new byte[newW * newH * 4];
                    Rectangle newRect = new Rectangle(0, 0, newW, newH);
                    BitmapData dData = pDst.LockBits(newRect, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                    try
                    {
                        int rowBytes = newW * 4;
                        for (int y = 0; y < newH; y++)
                        {
                            Marshal.Copy(IntPtr.Add(dData.Scan0, y * dData.Stride), pDstBytes, y * rowBytes, rowBytes);
                        }
                    }
                    finally
                    {
                        pDst.UnlockBits(dData);
                    }

                    for (int i = 0; i < pDstBytes.Length; i += 4)
                    {
                        int a = pDstBytes[i + 3];
                        if (a > 0 && a < 255)
                        {
                            pDstBytes[i] = (byte)Math.Min(255, (pDstBytes[i] * 255 + a / 2) / a);
                            pDstBytes[i + 1] = (byte)Math.Min(255, (pDstBytes[i + 1] * 255 + a / 2) / a);
                            pDstBytes[i + 2] = (byte)Math.Min(255, (pDstBytes[i + 2] * 255 + a / 2) / a);
                        }
                        else if (a == 0)
                        {
                            pDstBytes[i] = 0;
                            pDstBytes[i + 1] = 0;
                            pDstBytes[i + 2] = 0;
                        }
                    }

                    Bitmap dstArgb = new Bitmap(newW, newH, PixelFormat.Format32bppArgb);
                    BitmapData outData = dstArgb.LockBits(newRect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        int rowBytes = newW * 4;
                        for (int y = 0; y < newH; y++)
                        {
                            Marshal.Copy(pDstBytes, y * rowBytes, IntPtr.Add(outData.Scan0, y * outData.Stride), rowBytes);
                        }
                    }
                    finally
                    {
                        dstArgb.UnlockBits(outData);
                    }
                    return dstArgb;
                }
            }
        }
    }
}
