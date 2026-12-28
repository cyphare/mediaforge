using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;

namespace MediaForge
{
    public static class PhotoProcessor
    {
        private static readonly HashSet<string> PhotoExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif", ".tif", ".tiff",
            ".ico", ".heic", ".heif", ".avif", ".jxl", ".tga", ".psd", ".wdp", ".jxr", ".svg"
        };

        private static readonly HashSet<string> FfmpegFirstExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".webp", ".heic", ".heif", ".avif", ".jxl", ".tga", ".psd", ".svg"
        };

        private static readonly ImageCodecInfo JpegCodec = FindCodec("image/jpeg");

        public static bool IsPhotoExtension(string ext)
        {
            return !string.IsNullOrEmpty(ext) && PhotoExts.Contains(ext);
        }

        public static bool IsAnimatedImageFile(string path)
        {
            string ext = Path.GetExtension(path ?? string.Empty);
            if (!string.Equals(ext, ".gif", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            try
            {
                byte[] bytes = ReadFileBytesShared(path);
                using (MemoryStream ms = new MemoryStream(bytes))
                using (Image img = Image.FromStream(ms, false, false))
                {
                    int frames = img.GetFrameCount(FrameDimension.Time);
                    return frames > 1;
                }
            }
            catch
            {
                return false;
            }
        }

        public static ProcessResult ProcessPhoto(
            string sourcePath,
            string resolvedOutputDir,
            string baseFileNameNoExt,
            long targetBytes,
            BatchSettings settings,
            bool isSamplePreview,
            CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();

            FileInfo srcInfo = new FileInfo(sourcePath);
            long origBytes = srcInfo.Length;
            string srcExt = Path.GetExtension(sourcePath) ?? string.Empty;
            byte[] srcRawBytes = ReadFileBytesShared(sourcePath);

            int exifOrientation = 1;
            List<PropertyItem> preservedProps = null;
            Bitmap decoded = DecodeToArgb32(sourcePath, srcRawBytes, !settings.StripMetadata, ct, out exifOrientation, out preservedProps);

            try
            {
                int origW = decoded.Width;
                int origH = decoded.Height;

                // 1. Pixel-accurate alpha scan
                byte minAlpha = ScanMinAlpha(decoded);
                int alphaThreshold = settings.IgnoreNearOpaqueNoise ? 253 : 255;
                bool hasTransparency = (minAlpha < alphaThreshold);
                string targetExt = hasTransparency ? ".png" : ".jpg";

                string routingLabel;
                if (hasTransparency)
                {
                    routingLabel = "PNG (Alpha)";
                }
                else if (minAlpha < 255)
                {
                    routingLabel = "JPG (Cleaned α≥253)";
                }
                else
                {
                    routingLabel = "JPG (Opaque)";
                }

                // 2. Determine final destination path (collision-safe)
                string finalDestPath = BatchCoordinator.ResolveFinalOutputPath(
                    sourcePath, resolvedOutputDir, baseFileNameNoExt, targetExt, settings, isSamplePreview);

                // 3. Apply Max Photo Dimension Cap (never upscale)
                Bitmap workBmp = decoded;
                bool ownsWorkBmp = false;
                bool didResize = false;
                if (settings.MaxPhotoDimensionPx > 0)
                {
                    int maxEdge = Math.Max(workBmp.Width, workBmp.Height);
                    if (maxEdge > settings.MaxPhotoDimensionPx)
                    {
                        double scale = (double)settings.MaxPhotoDimensionPx / maxEdge;
                        int newW = Math.Max(1, (int)Math.Round(workBmp.Width * scale));
                        int newH = Math.Max(1, (int)Math.Round(workBmp.Height * scale));
                        workBmp = hasTransparency
                            ? PngQuantEncoder.ResizeRgbaPremultiplied(workBmp, newW, newH)
                            : ResizeOpaqueHighQuality(workBmp, newW, newH);
                        ownsWorkBmp = true;
                        didResize = true;
                    }
                }

                try
                {
                    // 4. Skip optimization if already optimal format + already under target
                    bool sourceExtMatchesTarget = hasTransparency
                        ? string.Equals(srcExt, ".png", StringComparison.OrdinalIgnoreCase)
                        : (string.Equals(srcExt, ".jpg", StringComparison.OrdinalIgnoreCase) || string.Equals(srcExt, ".jpeg", StringComparison.OrdinalIgnoreCase));

                    bool canUseLosslessOriginal = sourceExtMatchesTarget && !didResize && exifOrientation <= 1;
                    byte[] losslessOriginal = canUseLosslessOriginal
                        ? PrepareLosslessOriginalBytes(srcRawBytes, hasTransparency, settings.StripMetadata)
                        : null;

                    bool canSkipBySize = settings.SkipIfAlreadyUnderTarget
                        && (settings.Mode == CompressionMode.PerFileMaxSize || settings.Mode == CompressionMode.TotalBatchBudget)
                        && targetBytes > 0
                        && origBytes <= targetBytes;

                    if (canSkipBySize && canUseLosslessOriginal && losslessOriginal != null)
                    {
                        bool strippedAnything = settings.StripMetadata && losslessOriginal.Length < srcRawBytes.Length;
                        bool replaceSkipOrig = (!isSamplePreview && settings.OutputMode == OutputMode.ReplaceOriginals);
                        bool shouldWrite = isSamplePreview
                            || settings.OutputMode == OutputMode.SeparateFolder
                            || strippedAnything;

                        if (shouldWrite)
                        {
                            WriteFileAtomicAndTimestamps(finalDestPath, losslessOriginal, sourcePath, settings, replaceSkipOrig);
                        }

                        ProcessResult skipped = new ProcessResult();
                        skipped.Success = true;
                        skipped.Skipped = !strippedAnything;
                        skipped.SkipReason = strippedAnything ? null : "Already optimal & under target";
                        skipped.SourcePath = sourcePath;
                        skipped.OutputPath = shouldWrite ? finalDestPath : sourcePath;
                        skipped.OriginalBytes = origBytes;
                        skipped.OutputBytes = losslessOriginal.Length;
                        skipped.OriginalWidth = origW;
                        skipped.OriginalHeight = origH;
                        skipped.OutputWidth = origW;
                        skipped.OutputHeight = origH;
                        skipped.OutputExtension = targetExt;
                        skipped.FormatSummary = strippedAnything
                            ? (routingLabel + " • Lossless Metadata Strip")
                            : (routingLabel + " (Copied/Skipped)");
                        return skipped;
                    }

                    // 5. Encode & Compress according to target format and compression mode
                    // Never allow compression to inflate a file beyond its original byte size!
                    long maxAllowedBytes = (targetBytes > 0) ? Math.Min(targetBytes, origBytes) : origBytes;
                    long encodeBudget = (settings.Mode == CompressionMode.SmartQuality) ? 0L : maxAllowedBytes;

                    byte[] encodedBytes;
                    int outW = workBmp.Width;
                    int outH = workBmp.Height;
                    string detailNote;

                    if (!hasTransparency)
                    {
                        encodedBytes = EncodeJpegToTarget(
                            workBmp, encodeBudget, settings, preservedProps,
                            out outW, out outH, out detailNote, ct);

                        if (losslessOriginal != null
                            && losslessOriginal.Length <= maxAllowedBytes
                            && encodedBytes.Length >= losslessOriginal.Length)
                        {
                            encodedBytes = losslessOriginal;
                            outW = origW;
                            outH = origH;
                            detailNote = (losslessOriginal.Length < srcRawBytes.Length)
                                ? "Lossless Metadata Strip"
                                : "Kept compact original JPG";
                        }
                        else if (encodedBytes.Length > maxAllowedBytes)
                        {
                            // Cross-format (e.g. tight WebP -> JPG) or rotated/resized photo exceeded original size -> cap cleanly at <= maxAllowedBytes
                            encodedBytes = EncodeJpegToTarget(
                                workBmp, maxAllowedBytes, settings, preservedProps,
                                out outW, out outH, out detailNote, ct);
                        }
                    }
                    else
                    {
                        encodedBytes = EncodeTransparentPngToTarget(
                            workBmp, encodeBudget, settings,
                            out outW, out outH, out detailNote, ct);

                        if (losslessOriginal != null
                            && losslessOriginal.Length <= maxAllowedBytes
                            && encodedBytes.Length >= losslessOriginal.Length)
                        {
                            encodedBytes = losslessOriginal;
                            outW = origW;
                            outH = origH;
                            detailNote = (losslessOriginal.Length < srcRawBytes.Length)
                                ? "Lossless Metadata Strip"
                                : "Kept compact original PNG";
                        }
                        else if (encodedBytes.Length > maxAllowedBytes)
                        {
                            encodedBytes = EncodeTransparentPngToTarget(
                                workBmp, maxAllowedBytes, settings,
                                out outW, out outH, out detailNote, ct);
                        }
                    }

                    // 6. Commit output atomically (with Recycle Bin support in Replace mode)
                    bool replaceOrig = (!isSamplePreview && settings.OutputMode == OutputMode.ReplaceOriginals);
                    WriteFileAtomicAndTimestamps(finalDestPath, encodedBytes, sourcePath, settings, replaceOrig);

                    ProcessResult res = new ProcessResult();
                    res.Success = true;
                    res.SourcePath = sourcePath;
                    res.OutputPath = finalDestPath;
                    res.OriginalBytes = origBytes;
                    res.OutputBytes = encodedBytes.Length;
                    res.OriginalWidth = origW;
                    res.OriginalHeight = origH;
                    res.OutputWidth = outW;
                    res.OutputHeight = outH;
                    res.OutputExtension = targetExt;
                    res.FormatSummary = string.IsNullOrEmpty(detailNote) ? routingLabel : (routingLabel + " • " + detailNote);
                    return res;
                }
                finally
                {
                    if (ownsWorkBmp && workBmp != null) workBmp.Dispose();
                }
            }
            finally
            {
                if (decoded != null) decoded.Dispose();
            }
        }

        private static byte[] EncodeJpegToTarget(
            Bitmap srcArgb,
            long targetBytes,
            BatchSettings settings,
            List<PropertyItem> preservedProps,
            out int finalW,
            out int finalH,
            out string note,
            CancellationToken ct)
        {
            using (Bitmap rgb24 = CompositeOverWhite24bpp(srcArgb))
            {
                ApplySafeExifProperties(rgb24, preservedProps);
                finalW = rgb24.Width;
                finalH = rgb24.Height;

                if (targetBytes <= 0)
                {
                    int q = settings.QualityPreset == QualityPreset.VisuallyLossless ? 88
                        : (settings.QualityPreset == QualityPreset.Balanced ? 80 : 72);
                    note = "Q" + q;
                    return EncodeJpegBytes(rgb24, q);
                }

                // First test Q=90 — if already <= targetBytes, keep crisp high quality
                byte[] q90 = EncodeJpegBytes(rgb24, 90);
                if (q90.Length <= targetBytes)
                {
                    note = "Q90";
                    return q90;
                }

                // Binary search Q in [48..89]
                int low = 48;
                int high = 89;
                byte[] best = null;
                int bestQ = 48;
                while (low <= high)
                {
                    ct.ThrowIfCancellationRequested();
                    int mid = (low + high) / 2;
                    byte[] cand = EncodeJpegBytes(rgb24, mid);
                    if (cand.Length <= targetBytes)
                    {
                        best = cand;
                        bestQ = mid;
                        low = mid + 1;
                    }
                    else
                    {
                        high = mid - 1;
                    }
                }

                if (best != null)
                {
                    note = "Q" + bestQ;
                    return best;
                }

                // Even at Q=48 full-res exceeds targetBytes -> adaptive downscale keeping sharp quality!
                byte[] currentAtFloor = EncodeJpegBytes(rgb24, 52);
                int curW = rgb24.Width;
                int curH = rgb24.Height;

                for (int step = 0; step < 6; step++)
                {
                    ct.ThrowIfCancellationRequested();
                    double ratio = Math.Sqrt((double)targetBytes / Math.Max(1, currentAtFloor.Length)) * 0.94;
                    if (ratio > 0.92) ratio = 0.88;
                    if (ratio < 0.25) ratio = 0.25;

                    int nextW = Math.Max(64, (int)Math.Round(curW * ratio));
                    int nextH = Math.Max(64, (int)Math.Round(curH * ratio));
                    if (nextW == curW && nextH == curH)
                    {
                        nextW = Math.Max(32, curW * 3 / 4);
                        nextH = Math.Max(32, curH * 3 / 4);
                    }

                    using (Bitmap scaled = ResizeOpaqueHighQuality(srcArgb, nextW, nextH))
                    using (Bitmap scaled24 = CompositeOverWhite24bpp(scaled))
                    {
                        ApplySafeExifProperties(scaled24, preservedProps);

                        // Binary search Q in [52..86] at scaled size
                        int sLow = 52;
                        int sHigh = 86;
                        byte[] sBest = null;
                        int sBestQ = 52;
                        while (sLow <= sHigh)
                        {
                            int sMid = (sLow + sHigh) / 2;
                            byte[] sCand = EncodeJpegBytes(scaled24, sMid);
                            if (sCand.Length <= targetBytes)
                            {
                                sBest = sCand;
                                sBestQ = sMid;
                                sLow = sMid + 1;
                            }
                            else
                            {
                                sHigh = sMid - 1;
                            }
                        }

                        if (sBest != null)
                        {
                            finalW = nextW;
                            finalH = nextH;
                            note = string.Format("Q{0} ({1}×{2})", sBestQ, nextW, nextH);
                            return sBest;
                        }

                        currentAtFloor = EncodeJpegBytes(scaled24, 52);
                        curW = nextW;
                        curH = nextH;

                        if (curW <= 64 && curH <= 64)
                        {
                            byte[] tiny = EncodeJpegBytes(scaled24, 32);
                            finalW = curW;
                            finalH = curH;
                            note = string.Format("Q32 ({0}×{1})", curW, curH);
                            return tiny;
                        }
                    }
                }

                // Final safety pass at lower Q on last scaled size
                using (Bitmap finalScaled = ResizeOpaqueHighQuality(srcArgb, curW, curH))
                using (Bitmap final24 = CompositeOverWhite24bpp(finalScaled))
                {
                    ApplySafeExifProperties(final24, preservedProps);
                    for (int q = 44; q >= 20; q -= 8)
                    {
                        byte[] c = EncodeJpegBytes(final24, q);
                        if (c.Length <= targetBytes || q <= 20)
                        {
                            finalW = curW;
                            finalH = curH;
                            note = string.Format("Q{0} ({1}×{2})", q, curW, curH);
                            return c;
                        }
                    }
                }

                note = "Q48";
                return EncodeJpegBytes(rgb24, 48);
            }
        }

        private static byte[] EncodeTransparentPngToTarget(
            Bitmap srcArgb,
            long targetBytes,
            BatchSettings settings,
            out int finalW,
            out int finalH,
            out string note,
            CancellationToken ct)
        {
            finalW = srcArgb.Width;
            finalH = srcArgb.Height;

            byte[] lossless = EncodeLosslessPngBytes(srcArgb);

            if (targetBytes <= 0)
            {
                if (settings.QualityPreset == QualityPreset.VisuallyLossless)
                {
                    byte[] q256 = PngQuantEncoder.EncodeQuantizedRgbaPng(srcArgb, 256, true);
                    if (q256.Length < lossless.Length * 0.72)
                    {
                        note = "8-bit Alpha (256c)";
                        return q256;
                    }
                    note = "32-bit Lossless";
                    return lossless;
                }
                else
                {
                    int cols = settings.QualityPreset == QualityPreset.Balanced ? 256 : 128;
                    byte[] q = PngQuantEncoder.EncodeQuantizedRgbaPng(srcArgb, cols, true);
                    if (q.Length < lossless.Length)
                    {
                        note = string.Format("8-bit Alpha ({0}c)", cols);
                        return q;
                    }
                    note = "32-bit Lossless";
                    return lossless;
                }
            }

            if (lossless.Length <= targetBytes)
            {
                note = "32-bit Lossless";
                return lossless;
            }

            // Try 8-bit alpha palette quantization at full resolution first (TinyPNG style!)
            int[] colorSteps = new int[] { 256, 128, 64, 32 };
            byte[] smallestFull = lossless;
            int smallestCols = 0;

            for (int i = 0; i < colorSteps.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                byte[] cand = PngQuantEncoder.EncodeQuantizedRgbaPng(srcArgb, colorSteps[i], colorSteps[i] >= 64);
                if (cand.Length < smallestFull.Length)
                {
                    smallestFull = cand;
                    smallestCols = colorSteps[i];
                }
                if (cand.Length <= targetBytes)
                {
                    note = string.Format("8-bit Alpha ({0}c)", colorSteps[i]);
                    return cand;
                }
            }

            // Still over target -> adaptive premultiplied-alpha downscale + 8-bit alpha quantization
            byte[] currentBest = smallestFull;
            int curW = srcArgb.Width;
            int curH = srcArgb.Height;

            for (int step = 0; step < 6; step++)
            {
                ct.ThrowIfCancellationRequested();
                double ratio = Math.Sqrt((double)targetBytes / Math.Max(1, currentBest.Length)) * 0.92;
                if (ratio > 0.90) ratio = 0.85;
                if (ratio < 0.28) ratio = 0.28;

                int nextW = Math.Max(48, (int)Math.Round(curW * ratio));
                int nextH = Math.Max(48, (int)Math.Round(curH * ratio));
                if (nextW == curW && nextH == curH)
                {
                    nextW = Math.Max(32, curW * 3 / 4);
                    nextH = Math.Max(32, curH * 3 / 4);
                }

                using (Bitmap scaled = PngQuantEncoder.ResizeRgbaPremultiplied(srcArgb, nextW, nextH))
                {
                    int[] scaledColorSteps = new int[] { 256, 128, 64, 32 };
                    byte[] stepSmallest = null;
                    for (int cIdx = 0; cIdx < scaledColorSteps.Length; cIdx++)
                    {
                        byte[] cand = PngQuantEncoder.EncodeQuantizedRgbaPng(scaled, scaledColorSteps[cIdx], scaledColorSteps[cIdx] >= 64);
                        if (stepSmallest == null || cand.Length < stepSmallest.Length)
                        {
                            stepSmallest = cand;
                        }
                        if (cand.Length <= targetBytes)
                        {
                            finalW = nextW;
                            finalH = nextH;
                            note = string.Format("8-bit Alpha ({0}c, {1}×{2})", scaledColorSteps[cIdx], nextW, nextH);
                            return cand;
                        }
                    }

                    currentBest = stepSmallest;
                    curW = nextW;
                    curH = nextH;

                    if (curW <= 48 && curH <= 48)
                    {
                        finalW = curW;
                        finalH = curH;
                        note = string.Format("8-bit Alpha (32c, {0}×{1})", curW, curH);
                        return currentBest;
                    }
                }
            }

            finalW = curW;
            finalH = curH;
            note = smallestCols > 0 ? string.Format("8-bit Alpha ({0}c)", smallestCols) : "8-bit Alpha";
            return currentBest;
        }

        public static Bitmap DecodeToArgb32(
            string path,
            byte[] rawBytes,
            bool captureExif,
            CancellationToken ct,
            out int exifOrientation,
            out List<PropertyItem> preservedProps)
        {
            exifOrientation = 1;
            preservedProps = null;
            string ext = Path.GetExtension(path ?? string.Empty);

            if (!FfmpegFirstExts.Contains(ext))
            {
                try
                {
                    using (MemoryStream ms = new MemoryStream(rawBytes))
                    using (Image img = Image.FromStream(ms, false, true))
                    {
                        exifOrientation = ReadExifOrientation(img);
                        if (captureExif)
                        {
                            preservedProps = CaptureSafeExifProperties(img);
                        }

                        Bitmap argb = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
                        using (Graphics g = Graphics.FromImage(argb))
                        {
                            g.CompositingMode = CompositingMode.SourceCopy;
                            g.DrawImage(img, 0, 0, img.Width, img.Height);
                        }

                        ApplyOrientationTransform(argb, exifOrientation);
                        return argb;
                    }
                }
                catch
                {
                    // Fall through cleanly to FFmpeg decoder (handles WebP/AVIF/HEIC/JXL/SVG/broken headers)
                }
            }

            // FFmpeg universal photo decoder -> lossless 32-bit RGBA PNG over stdout pipe (zero temp disk writes)
            string stderrOut;
            string args = string.Format(
                "-hide_banner -loglevel error -i \"{0}\" -frames:v 1 -pix_fmt rgba -f image2pipe -vcodec png -",
                path);
            byte[] pngPipeBytes = FfmpegRuntime.RunFfmpegCaptureStdoutBytes(args, ct, out stderrOut);
            if (pngPipeBytes == null || pngPipeBytes.Length == 0)
            {
                throw new InvalidDataException("Could not decode photo \"" + Path.GetFileName(path) + "\": " + (stderrOut ?? "Unsupported format"));
            }

            using (MemoryStream pms = new MemoryStream(pngPipeBytes))
            using (Image img = Image.FromStream(pms, false, true))
            {
                Bitmap argb = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(argb))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImage(img, 0, 0, img.Width, img.Height);
                }
                return argb;
            }
        }

        public static byte ScanMinAlpha(Bitmap argb)
        {
            byte[] bgra = PngQuantEncoder.ExtractBgraBytes(argb);
            byte minA = 255;
            for (int i = 3; i < bgra.Length; i += 4)
            {
                byte a = bgra[i];
                if (a < minA)
                {
                    minA = a;
                    if (minA == 0) return 0;
                }
            }
            return minA;
        }

        private static Bitmap CompositeOverWhite24bpp(Bitmap srcArgb)
        {
            Bitmap rgb = new Bitmap(srcArgb.Width, srcArgb.Height, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(rgb))
            {
                g.Clear(Color.White);
                g.CompositingMode = CompositingMode.SourceOver;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.DrawImage(srcArgb, 0, 0, srcArgb.Width, srcArgb.Height);
            }
            return rgb;
        }

        private static Bitmap ResizeOpaqueHighQuality(Bitmap src, int newW, int newH)
        {
            Bitmap dst = new Bitmap(newW, newH, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(dst))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (ImageAttributes ia = new ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(src, new Rectangle(0, 0, newW, newH), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
                }
            }
            return dst;
        }

        private static byte[] EncodeJpegBytes(Bitmap bmp, int quality)
        {
            using (MemoryStream ms = new MemoryStream())
            using (EncoderParameters ep = new EncoderParameters(1))
            {
                ep.Param[0] = new EncoderParameter(Encoder.Quality, (long)quality);
                bmp.Save(ms, JpegCodec, ep);
                return ms.ToArray();
            }
        }

        private static byte[] EncodeLosslessPngBytes(Bitmap bmp)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }

        private static int ReadExifOrientation(Image img)
        {
            try
            {
                int[] ids = img.PropertyIdList;
                if (ids == null) return 1;
                for (int i = 0; i < ids.Length; i++)
                {
                    if (ids[i] == 0x0112)
                    {
                        PropertyItem prop = img.GetPropertyItem(0x0112);
                        if (prop != null && prop.Value != null && prop.Value.Length >= 2)
                        {
                            return BitConverter.ToUInt16(prop.Value, 0);
                        }
                    }
                }
            }
            catch { }
            return 1;
        }

        private static List<PropertyItem> CaptureSafeExifProperties(Image img)
        {
            List<PropertyItem> list = new List<PropertyItem>();
            try
            {
                PropertyItem[] items = img.PropertyItems;
                if (items == null) return list;
                for (int i = 0; i < items.Length; i++)
                {
                    PropertyItem pi = items[i];
                    if (pi == null) continue;
                    if (pi.Id == 0x0112)
                    {
                        // Reset orientation to 1 (upright) since we already applied pixel rotation
                        if (pi.Value != null && pi.Value.Length >= 2)
                        {
                            pi.Value[0] = 1;
                            pi.Value[1] = 0;
                        }
                    }
                    list.Add(pi);
                }
            }
            catch { }
            return list;
        }

        private static void ApplySafeExifProperties(Image target, List<PropertyItem> props)
        {
            if (props == null || props.Count == 0) return;
            for (int i = 0; i < props.Count; i++)
            {
                try { target.SetPropertyItem(props[i]); } catch { }
            }
        }

        private static void ApplyOrientationTransform(Bitmap bmp, int orientation)
        {
            switch (orientation)
            {
                case 2: bmp.RotateFlip(RotateFlipType.RotateNoneFlipX); break;
                case 3: bmp.RotateFlip(RotateFlipType.Rotate180FlipNone); break;
                case 4: bmp.RotateFlip(RotateFlipType.Rotate180FlipX); break;
                case 5: bmp.RotateFlip(RotateFlipType.Rotate90FlipX); break;
                case 6: bmp.RotateFlip(RotateFlipType.Rotate90FlipNone); break;
                case 7: bmp.RotateFlip(RotateFlipType.Rotate270FlipX); break;
                case 8: bmp.RotateFlip(RotateFlipType.Rotate270FlipNone); break;
            }
        }

        public static byte[] ReadFileBytesShared(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                long len = fs.Length;
                byte[] buf = new byte[len];
                int offset = 0;
                while (offset < buf.Length)
                {
                    int read = fs.Read(buf, offset, buf.Length - offset);
                    if (read <= 0) break;
                    offset += read;
                }
                return buf;
            }
        }

        public static void WriteFileAtomicAndTimestamps(
            string finalDestPath,
            byte[] data,
            string sourcePath,
            BatchSettings settings,
            bool replaceOriginalViaRecycleBin)
        {
            string destDir = Path.GetDirectoryName(finalDestPath);
            if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
            {
                Directory.CreateDirectory(destDir);
            }

            string tmpPath = finalDestPath + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".mediaforge.tmp";
            try
            {
                using (FileStream fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    fs.Write(data, 0, data.Length);
                    fs.Flush(true);
                }

                BatchCoordinator.CommitTempFile(tmpPath, finalDestPath, sourcePath, settings, replaceOriginalViaRecycleBin);
            }
            finally
            {
                if (File.Exists(tmpPath))
                {
                    try { File.Delete(tmpPath); } catch { }
                }
            }
        }

        private static byte[] PrepareLosslessOriginalBytes(byte[] srcRawBytes, bool hasTransparency, bool stripMetadata)
        {
            if (srcRawBytes == null || srcRawBytes.Length == 0) return null;
            if (!stripMetadata) return srcRawBytes;
            return hasTransparency
                ? StripPngMetadataLossless(srcRawBytes)
                : StripJpegMetadataLossless(srcRawBytes);
        }

        public static byte[] StripJpegMetadataLossless(byte[] jpegBytes)
        {
            if (jpegBytes == null || jpegBytes.Length < 4 || jpegBytes[0] != 0xFF || jpegBytes[1] != 0xD8)
            {
                return null;
            }
            try
            {
                using (MemoryStream ms = new MemoryStream(jpegBytes.Length))
                {
                    ms.WriteByte(0xFF);
                    ms.WriteByte(0xD8);
                    int pos = 2;
                    int len = jpegBytes.Length;

                    while (pos < len)
                    {
                        if (jpegBytes[pos] != 0xFF) return null;
                        int markerStart = pos;
                        while (pos < len && jpegBytes[pos] == 0xFF) pos++;
                        if (pos >= len) return null;

                        byte marker = jpegBytes[pos++];
                        if (marker == 0xD9) // EOI
                        {
                            ms.WriteByte(0xFF);
                            ms.WriteByte(0xD9);
                            return ms.ToArray();
                        }
                        if (marker == 0xDA) // SOS -> copy remainder of entropy-coded image verbatim
                        {
                            ms.Write(jpegBytes, markerStart, len - markerStart);
                            return ms.ToArray();
                        }
                        if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD8))
                        {
                            ms.WriteByte(0xFF);
                            ms.WriteByte(marker);
                            continue;
                        }

                        if (pos + 2 > len) return null;
                        int segLen = (jpegBytes[pos] << 8) | jpegBytes[pos + 1];
                        if (segLen < 2 || pos + segLen > len) return null;

                        // Drop EXIF/GPS/XMP (APP1=0xE1), PictureInfo (APP12=0xEC), IPTC (APP13=0xED), Comment (COM=0xFE)
                        bool drop = (marker == 0xE1 || marker == 0xEC || marker == 0xED || marker == 0xFE);
                        if (!drop)
                        {
                            ms.WriteByte(0xFF);
                            ms.WriteByte(marker);
                            ms.Write(jpegBytes, pos, segLen);
                        }
                        pos += segLen;
                    }
                    return ms.ToArray();
                }
            }
            catch
            {
                return null;
            }
        }

        public static byte[] StripPngMetadataLossless(byte[] pngBytes)
        {
            if (pngBytes == null || pngBytes.Length < 33) return null;
            byte[] sig = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 };
            for (int i = 0; i < 8; i++)
            {
                if (pngBytes[i] != sig[i]) return null;
            }
            try
            {
                using (MemoryStream ms = new MemoryStream(pngBytes.Length))
                {
                    ms.Write(pngBytes, 0, 8);
                    int pos = 8;
                    int len = pngBytes.Length;

                    while (pos + 12 <= len)
                    {
                        uint dataLen = ((uint)pngBytes[pos] << 24)
                            | ((uint)pngBytes[pos + 1] << 16)
                            | ((uint)pngBytes[pos + 2] << 8)
                            | pngBytes[pos + 3];
                        if (dataLen > (uint)(len - pos - 12)) return null;

                        string type = new string(new char[]
                        {
                            (char)pngBytes[pos + 4],
                            (char)pngBytes[pos + 5],
                            (char)pngBytes[pos + 6],
                            (char)pngBytes[pos + 7]
                        });

                        int totalChunk = 12 + (int)dataLen;
                        bool drop = (type == "eXIf" || type == "tEXt" || type == "zTXt" || type == "iTXt" || type == "tIME");
                        if (!drop)
                        {
                            ms.Write(pngBytes, pos, totalChunk);
                        }
                        pos += totalChunk;
                        if (type == "IEND")
                        {
                            return ms.ToArray();
                        }
                    }
                    return null;
                }
            }
            catch
            {
                return null;
            }
        }

        private static ImageCodecInfo FindCodec(string mimeType)
        {
            ImageCodecInfo[] codecs = ImageCodecInfo.GetImageEncoders();
            for (int i = 0; i < codecs.Length; i++)
            {
                if (string.Equals(codecs[i].MimeType, mimeType, StringComparison.OrdinalIgnoreCase))
                {
                    return codecs[i];
                }
            }
            return null;
        }
    }
}
