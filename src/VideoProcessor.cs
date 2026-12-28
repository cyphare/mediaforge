using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

namespace MediaForge
{
    public sealed class VideoProbeInfo
    {
        public double DurationSeconds { get; set; }
        public string VideoCodec { get; set; }
        public string PixelFormat { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public double Fps { get; set; }
        public bool HasAudio { get; set; }
        public string AudioCodec { get; set; }
        public int RotationDegrees { get; set; }
        public bool IsValid { get; set; }

        public VideoProbeInfo()
        {
            VideoCodec = string.Empty;
            PixelFormat = string.Empty;
            AudioCodec = string.Empty;
            Fps = 30.0;
        }
    }

    public static class VideoProcessor
    {
        private static readonly HashSet<string> VideoExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp4", ".mkv", ".mov", ".avi", ".webm", ".wmv", ".flv", ".ts",
            ".mts", ".m2ts", ".m4v", ".3gp", ".mpg", ".mpeg", ".ogv", ".vob"
        };

        private static readonly Regex RxDuration = new Regex(@"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)", RegexOptions.Compiled);
        private static readonly Regex RxVideoStream = new Regex(@"Stream\s+#\d+:\d+.*Video:\s*([a-zA-Z0-9_]+)(.*)", RegexOptions.Compiled);
        private static readonly Regex RxAudioStream = new Regex(@"Stream\s+#\d+:\d+.*Audio:\s*([a-zA-Z0-9_]+)", RegexOptions.Compiled);
        private static readonly Regex RxDims = new Regex(@",\s*(\d{2,5})x(\d{2,5})(?:[\s,\[])", RegexOptions.Compiled);
        private static readonly Regex RxFps = new Regex(@"(\d+(?:\.\d+)?)\s*(?:fps|tbr)", RegexOptions.Compiled);
        private static readonly Regex RxTime = new Regex(@"time=(\d+):(\d+):(\d+(?:\.\d+)?)", RegexOptions.Compiled);
        private static readonly Regex RxRotation = new Regex(@"rotation of\s+(-?\d+(?:\.\d+)?)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static bool IsVideoExtension(string ext)
        {
            return !string.IsNullOrEmpty(ext) && VideoExts.Contains(ext);
        }

        public static VideoProbeInfo ProbeVideo(string path, CancellationToken ct)
        {
            VideoProbeInfo info = new VideoProbeInfo();
            string args = string.Format("-hide_banner -i \"{0}\"", path);
            FfmpegRunResult run = FfmpegRuntime.RunFfmpeg(args, null, ct, 15000);
            string stderr = run.StderrText ?? string.Empty;

            Match md = RxDuration.Match(stderr);
            if (md.Success)
            {
                double h, m, s;
                if (double.TryParse(md.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out h)
                    && double.TryParse(md.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out m)
                    && double.TryParse(md.Groups[3].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out s))
                {
                    info.DurationSeconds = h * 3600.0 + m * 60.0 + s;
                }
            }

            Match mv = RxVideoStream.Match(stderr);
            if (mv.Success)
            {
                info.VideoCodec = mv.Groups[1].Value.ToLowerInvariant();
                string rest = mv.Groups[2].Value;
                Match mDim = RxDims.Match(rest);
                if (mDim.Success)
                {
                    int w, h;
                    if (int.TryParse(mDim.Groups[1].Value, out w) && int.TryParse(mDim.Groups[2].Value, out h))
                    {
                        info.Width = w;
                        info.Height = h;
                    }
                }
                Match mFps = RxFps.Match(rest);
                if (mFps.Success)
                {
                    double fps;
                    if (double.TryParse(mFps.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out fps) && fps > 1.0 && fps < 240.0)
                    {
                        info.Fps = fps;
                    }
                }
                if (rest.IndexOf("yuv420p10", StringComparison.OrdinalIgnoreCase) >= 0 || rest.IndexOf("p010", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    info.PixelFormat = "yuv420p10le";
                }
                else if (rest.IndexOf("yuv420p", StringComparison.OrdinalIgnoreCase) >= 0 || rest.IndexOf("yuvj420p", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    info.PixelFormat = "yuv420p";
                }
                else
                {
                    info.PixelFormat = "other";
                }
                info.IsValid = (info.Width > 0 && info.Height > 0);
            }

            Match ma = RxAudioStream.Match(stderr);
            if (ma.Success)
            {
                info.HasAudio = true;
                info.AudioCodec = ma.Groups[1].Value.ToLowerInvariant();
            }

            Match mr = RxRotation.Match(stderr);
            if (mr.Success)
            {
                double deg;
                if (double.TryParse(mr.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out deg))
                {
                    info.RotationDegrees = ((int)Math.Round(deg) % 360 + 360) % 360;
                }
            }

            return info;
        }

        public static ProcessResult ProcessVideo(
            string sourcePath,
            string resolvedOutputDir,
            string baseFileNameNoExt,
            long targetBytes,
            BatchSettings settings,
            bool isSamplePreview,
            Action<double> onProgress,
            CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();

            FileInfo srcInfo = new FileInfo(sourcePath);
            long origBytes = srcInfo.Length;
            string srcExt = Path.GetExtension(sourcePath) ?? string.Empty;
            VideoProbeInfo probe = ProbeVideo(sourcePath, ct);

            if (!probe.IsValid)
            {
                throw new InvalidDataException("Could not probe video stream in \"" + Path.GetFileName(sourcePath) + "\".");
            }

            // Displayed dimensions (swap for 90/270 rotation metadata)
            int dispW = (probe.RotationDegrees == 90 || probe.RotationDegrees == 270) ? probe.Height : probe.Width;
            int dispH = (probe.RotationDegrees == 90 || probe.RotationDegrees == 270) ? probe.Width : probe.Height;

            string finalDestPath = BatchCoordinator.ResolveFinalOutputPath(
                sourcePath, resolvedOutputDir, baseFileNameNoExt, ".mp4", settings, isSamplePreview);

            bool wantHevc = settings.UseHevc;
            bool is10Bit = string.Equals(probe.PixelFormat, "yuv420p10le", StringComparison.OrdinalIgnoreCase);
            bool codecCompatible = wantHevc
                ? (probe.VideoCodec == "hevc" || probe.VideoCodec == "h264")
                : (probe.VideoCodec == "h264" && !is10Bit && probe.PixelFormat == "yuv420p");

            bool fitsResolutionCap = FitsVideoResolutionCap(dispW, dispH, settings.MaxVideoHeightPx);
            bool isAlreadyMp4 = string.Equals(srcExt, ".mp4", StringComparison.OrdinalIgnoreCase);

            // Never allow compression to inflate a video beyond its original byte size!
            long maxAllowedBytes = (targetBytes > 0) ? Math.Min(targetBytes, origBytes) : origBytes;

            string destDir = Path.GetDirectoryName(finalDestPath);
            if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
            {
                Directory.CreateDirectory(destDir);
            }

            string tmpOut = Path.Combine(
                destDir ?? Path.GetTempPath(),
                "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".mediaforge.mp4");

            bool replaceOrig = (!isSamplePreview && settings.OutputMode == OutputMode.ReplaceOriginals);

            // 1. Skip or lossless metadata strip if already MP4, compatible codec, fits resolution cap, and under target size
            bool underTargetSize = (targetBytes > 0 && origBytes <= targetBytes);
            if (isAlreadyMp4 && codecCompatible && fitsResolutionCap && settings.SkipIfAlreadyUnderTarget
                && (settings.Mode == CompressionMode.PerFileMaxSize || settings.Mode == CompressionMode.TotalBatchBudget)
                && underTargetSize)
            {
                try
                {
                    if (settings.StripMetadata && TryLosslessMp4MetadataStrip(sourcePath, tmpOut, ct))
                    {
                        long strippedLen = new FileInfo(tmpOut).Length;
                        if (strippedLen > 0 && strippedLen <= origBytes)
                        {
                            if (onProgress != null) onProgress(1.0);
                            BatchCoordinator.CommitTempFile(tmpOut, finalDestPath, sourcePath, settings, replaceOrig);

                            ProcessResult strippedRes = new ProcessResult();
                            strippedRes.Success = true;
                            strippedRes.UsedLosslessRemux = true;
                            strippedRes.SourcePath = sourcePath;
                            strippedRes.OutputPath = finalDestPath;
                            strippedRes.OriginalBytes = origBytes;
                            strippedRes.OutputBytes = strippedLen;
                            strippedRes.OriginalWidth = dispW;
                            strippedRes.OriginalHeight = dispH;
                            strippedRes.OutputWidth = dispW;
                            strippedRes.OutputHeight = dispH;
                            strippedRes.OutputExtension = ".mp4";
                            strippedRes.FormatSummary = "MP4 (Lossless Metadata Strip)";
                            return strippedRes;
                        }
                        if (File.Exists(tmpOut)) { try { File.Delete(tmpOut); } catch { } }
                    }
                }
                finally
                {
                    if (File.Exists(tmpOut)) { try { File.Delete(tmpOut); } catch { } }
                }

                if (onProgress != null) onProgress(1.0);
                if (!isSamplePreview && settings.OutputMode == OutputMode.SeparateFolder)
                {
                    CopyFileAtomicAndTimestamps(sourcePath, finalDestPath, settings, false);
                }
                else if (isSamplePreview)
                {
                    CopyFileAtomicAndTimestamps(sourcePath, finalDestPath, settings, false);
                }

                ProcessResult skipped = new ProcessResult();
                skipped.Success = true;
                skipped.Skipped = true;
                skipped.SkipReason = "Already MP4 & under target";
                skipped.SourcePath = sourcePath;
                skipped.OutputPath = (settings.OutputMode == OutputMode.SeparateFolder || isSamplePreview) ? finalDestPath : sourcePath;
                skipped.OriginalBytes = origBytes;
                skipped.OutputBytes = origBytes;
                skipped.OriginalWidth = dispW;
                skipped.OriginalHeight = dispH;
                skipped.OutputWidth = dispW;
                skipped.OutputHeight = dispH;
                skipped.OutputExtension = ".mp4";
                skipped.FormatSummary = "MP4 (Skipped — Already Optimal)";
                return skipped;
            }

            try
            {
                // 2. Instant Lossless Remux when non-MP4 container already has compatible H.264/HEVC stream & meets target
                bool eligibleForRemux = settings.AllowLosslessRemux
                    && !isAlreadyMp4
                    && codecCompatible
                    && fitsResolutionCap
                    && (settings.Mode == CompressionMode.SmartQuality || underTargetSize);

                if (eligibleForRemux)
                {
                    string audioArgs = BuildRemuxAudioArgs(probe);
                    string metaFlag = settings.StripMetadata ? "-map_metadata -1 " : string.Empty;
                    string tagFlag = (probe.VideoCodec == "hevc") ? "-tag:v hvc1 " : string.Empty;
                    string remuxArgs = string.Format(
                        "-y -hide_banner -i \"{0}\" -map 0:v:0 -map 0:a:0? -c:v copy {1}{2}{3}-movflags +faststart \"{4}\"",
                        sourcePath, tagFlag, audioArgs, metaFlag, tmpOut);

                    FfmpegRunResult remuxRes = FfmpegRuntime.RunFfmpeg(remuxArgs, MakeProgressCallback(probe.DurationSeconds, onProgress), ct, 0);
                    if (remuxRes.WasCancelled) ct.ThrowIfCancellationRequested();

                    if (remuxRes.ExitCode == 0 && File.Exists(tmpOut))
                    {
                        long remuxLen = new FileInfo(tmpOut).Length;
                        long remuxMax = Math.Max(origBytes + 8192L, (long)(origBytes * 1.015));
                        long remuxCeiling = (targetBytes > 0) ? Math.Min(targetBytes, remuxMax) : remuxMax;
                        if (remuxLen > 0 && remuxLen <= remuxCeiling)
                        {
                            if (onProgress != null) onProgress(1.0);
                            BatchCoordinator.CommitTempFile(tmpOut, finalDestPath, sourcePath, settings, replaceOrig);

                            ProcessResult rRes = new ProcessResult();
                            rRes.Success = true;
                            rRes.UsedLosslessRemux = true;
                            rRes.SourcePath = sourcePath;
                            rRes.OutputPath = finalDestPath;
                            rRes.OriginalBytes = origBytes;
                            rRes.OutputBytes = remuxLen;
                            rRes.OriginalWidth = dispW;
                            rRes.OriginalHeight = dispH;
                            rRes.OutputWidth = dispW;
                            rRes.OutputHeight = dispH;
                            rRes.OutputExtension = ".mp4";
                            rRes.FormatSummary = "MP4 (Lossless Remux)";
                            return rRes;
                        }
                    }
                    // Fall through to full transcode if remux failed or overshot
                    if (File.Exists(tmpOut)) { try { File.Delete(tmpOut); } catch { } }
                }

                // 3. Calculate target dimensions & bitrates for full transcode
                int outW, outH;
                ComputeCappedDimensions(dispW, dispH, settings.MaxVideoHeightPx, out outW, out outH);

                double safeDur = Math.Max(0.25, probe.DurationSeconds > 0.1 ? probe.DurationSeconds : 1.0);
                long capTotalBps = (long)((maxAllowedBytes * 8.0 * 0.93) / safeDur);
                long capAudioBps = ComputeSmartAudioBps(probe.HasAudio, capTotalBps);
                long capVideoBps = Math.Max(50000L, capTotalBps - capAudioBps);

                long videoBps = capVideoBps;
                long audioBps = probe.HasAudio ? Math.Min(160000L, capAudioBps) : 0L;
                bool useTargetBitrate = (settings.Mode != CompressionMode.SmartQuality && targetBytes > 0 && probe.DurationSeconds > 0.1);

                if (useTargetBitrate)
                {
                    audioBps = capAudioBps;
                    videoBps = capVideoBps;

                    // Anti-inflation ceiling: never bloat low-motion or already-small clips just to fill a generous max cap
                    double safeFps = Math.Max(15.0, Math.Min(60.0, probe.Fps));
                    long perceptualCeiling = Math.Max(800000L, (long)(outW * (double)outH * safeFps * (wantHevc ? 0.095 : 0.145)));
                    if (videoBps > perceptualCeiling)
                    {
                        videoBps = perceptualCeiling;
                    }

                    bool isModernCompressed = (probe.VideoCodec == "h264" || probe.VideoCodec == "hevc" || probe.VideoCodec == "vp9" || probe.VideoCodec == "av1");
                    if (isModernCompressed)
                    {
                        long origTotalBps = (long)((origBytes * 8.0) / safeDur);
                        long maxAllowedBps = Math.Max(60000L, (long)(origTotalBps * 0.95) - audioBps);
                        if (videoBps > maxAllowedBps && origBytes <= targetBytes)
                        {
                            videoBps = maxAllowedBps;
                        }
                    }

                    // Content-Adaptive BPP Downscale: prevents blocky artifacts at tight bitrates
                    double bpp = videoBps / (outW * (double)outH * safeFps);
                    double minBpp = wantHevc ? 0.026 : 0.040;
                    if (bpp < minBpp && Math.Max(outW, outH) > 320)
                    {
                        double scaleFactor = Math.Sqrt(bpp / minBpp);
                        int scaledW = MakeEven(Math.Max(160, (int)Math.Round(outW * scaleFactor)));
                        int scaledH = MakeEven(Math.Max(160, (int)Math.Round(outH * scaleFactor)));
                        if (Math.Max(scaledW, scaledH) >= 320)
                        {
                            outW = scaledW;
                            outH = scaledH;
                        }
                    }
                }

                outW = MakeEven(outW);
                outH = MakeEven(outH);

                // 4. Select Hardware GPU Encoder or CPU Encoder (with automatic fallback)
                GpuCapabilities caps = FfmpegRuntime.ProbeCapabilities();
                string primaryEncoder = SelectPrimaryEncoder(settings, caps);
                string cpuFallback = wantHevc ? "libx265" : "libx264";

                string usedEncoder = primaryEncoder;
                bool encodedOk = TryEncodeVideo(
                    sourcePath, tmpOut, primaryEncoder, wantHevc,
                    outW, outH, dispW, dispH,
                    useTargetBitrate, videoBps, audioBps, probe.HasAudio,
                    settings, probe.DurationSeconds, onProgress, ct);

                if (!encodedOk && !string.Equals(primaryEncoder, cpuFallback, StringComparison.OrdinalIgnoreCase))
                {
                    ct.ThrowIfCancellationRequested();
                    if (File.Exists(tmpOut)) { try { File.Delete(tmpOut); } catch { } }
                    usedEncoder = cpuFallback;
                    encodedOk = TryEncodeVideo(
                        sourcePath, tmpOut, cpuFallback, wantHevc,
                        outW, outH, dispW, dispH,
                        useTargetBitrate, videoBps, audioBps, probe.HasAudio,
                        settings, probe.DurationSeconds, onProgress, ct);
                }

                if (!encodedOk || !File.Exists(tmpOut) || new FileInfo(tmpOut).Length == 0)
                {
                    throw new InvalidOperationException("FFmpeg failed to encode video \"" + Path.GetFileName(sourcePath) + "\".");
                }

                // 5. Anti-inflation check FIRST for already-compatible MP4 sources (including lossless metadata strip!)
                long actualLen = new FileInfo(tmpOut).Length;
                if (isAlreadyMp4 && codecCompatible && fitsResolutionCap
                    && actualLen >= origBytes && (targetBytes <= 0 || origBytes <= targetBytes))
                {
                    if (File.Exists(tmpOut)) { try { File.Delete(tmpOut); } catch { } }

                    if (settings.StripMetadata && TryLosslessMp4MetadataStrip(sourcePath, tmpOut, ct))
                    {
                        long strippedLen = new FileInfo(tmpOut).Length;
                        if (strippedLen > 0 && strippedLen <= origBytes)
                        {
                            if (onProgress != null) onProgress(1.0);
                            BatchCoordinator.CommitTempFile(tmpOut, finalDestPath, sourcePath, settings, replaceOrig);

                            ProcessResult strippedKeep = new ProcessResult();
                            strippedKeep.Success = true;
                            strippedKeep.UsedLosslessRemux = true;
                            strippedKeep.SourcePath = sourcePath;
                            strippedKeep.OutputPath = finalDestPath;
                            strippedKeep.OriginalBytes = origBytes;
                            strippedKeep.OutputBytes = strippedLen;
                            strippedKeep.OriginalWidth = dispW;
                            strippedKeep.OriginalHeight = dispH;
                            strippedKeep.OutputWidth = dispW;
                            strippedKeep.OutputHeight = dispH;
                            strippedKeep.OutputExtension = ".mp4";
                            strippedKeep.FormatSummary = "MP4 (Lossless Metadata Strip)";
                            return strippedKeep;
                        }
                        if (File.Exists(tmpOut)) { try { File.Delete(tmpOut); } catch { } }
                    }

                    if (onProgress != null) onProgress(1.0);
                    if (!isSamplePreview && settings.OutputMode == OutputMode.SeparateFolder)
                    {
                        CopyFileAtomicAndTimestamps(sourcePath, finalDestPath, settings, false);
                    }
                    else if (isSamplePreview)
                    {
                        CopyFileAtomicAndTimestamps(sourcePath, finalDestPath, settings, false);
                    }

                    ProcessResult kept = new ProcessResult();
                    kept.Success = true;
                    kept.Skipped = true;
                    kept.SkipReason = "Original MP4 was already smaller";
                    kept.SourcePath = sourcePath;
                    kept.OutputPath = (settings.OutputMode == OutputMode.SeparateFolder || isSamplePreview) ? finalDestPath : sourcePath;
                    kept.OriginalBytes = origBytes;
                    kept.OutputBytes = origBytes;
                    kept.OriginalWidth = dispW;
                    kept.OriginalHeight = dispH;
                    kept.OutputWidth = dispW;
                    kept.OutputHeight = dispH;
                    kept.OutputExtension = ".mp4";
                    kept.FormatSummary = "MP4 (Kept Compact Original)";
                    return kept;
                }

                // 6. Universal overshoot / zero-inflation safeguard (applies to ALL modes including SmartQuality & cross-format!)
                double[] safetyFactors = new double[] { 0.88, 0.74, 0.58 };
                for (int fixPass = 0; fixPass < safetyFactors.Length && actualLen > maxAllowedBytes; fixPass++)
                {
                    ct.ThrowIfCancellationRequested();
                    long desiredBytes = (long)(maxAllowedBytes * safetyFactors[fixPass]);
                    long desiredTotalBps = Math.Max(40000L, (long)((desiredBytes * 8.0) / safeDur));
                    long fixAudioBps = probe.HasAudio
                        ? (fixPass == 0 ? ComputeSmartAudioBps(true, desiredTotalBps) : Math.Min(48000L, Math.Max(32000L, desiredTotalBps / 4)))
                        : 0L;
                    long fixVideoBps = Math.Max(32000L, desiredTotalBps - fixAudioBps);

                    // Scale by measured overshoot ratio if even tighter than estimated bitrate
                    long ratioBasedBps = Math.Max(32000L, (long)(Math.Min(videoBps, desiredTotalBps) * ((double)desiredBytes / Math.Max(1L, actualLen))));
                    if (ratioBasedBps < fixVideoBps) fixVideoBps = ratioBasedBps;

                    int fixW = outW;
                    int fixH = outH;
                    if (fixPass > 0 && Math.Max(fixW, fixH) > 480)
                    {
                        fixW = MakeEven(Math.Max(240, (int)Math.Round(fixW * 0.75)));
                        fixH = MakeEven(Math.Max(240, (int)Math.Round(fixH * 0.75)));
                    }

                    string tmpFix = tmpOut + ".fix" + fixPass + ".mp4";
                    try
                    {
                        bool fixOk = TryEncodeVideo(
                            sourcePath, tmpFix, cpuFallback, wantHevc,
                            fixW, fixH, dispW, dispH,
                            true, fixVideoBps, fixAudioBps, probe.HasAudio,
                            settings, probe.DurationSeconds, onProgress, ct);

                        if (fixOk && File.Exists(tmpFix) && new FileInfo(tmpFix).Length > 0 && new FileInfo(tmpFix).Length < actualLen)
                        {
                            File.Delete(tmpOut);
                            File.Move(tmpFix, tmpOut);
                            actualLen = new FileInfo(tmpOut).Length;
                            videoBps = fixVideoBps;
                            outW = fixW;
                            outH = fixH;
                            usedEncoder = cpuFallback;
                        }
                    }
                    finally
                    {
                        if (File.Exists(tmpFix)) { try { File.Delete(tmpFix); } catch { } }
                    }
                }

                if (onProgress != null) onProgress(1.0);
                BatchCoordinator.CommitTempFile(tmpOut, finalDestPath, sourcePath, settings, replaceOrig);

                ProcessResult result = new ProcessResult();
                result.Success = true;
                result.SourcePath = sourcePath;
                result.OutputPath = finalDestPath;
                result.OriginalBytes = origBytes;
                result.OutputBytes = actualLen;
                result.OriginalWidth = dispW;
                result.OriginalHeight = dispH;
                result.OutputWidth = outW;
                result.OutputHeight = outH;
                result.OutputExtension = ".mp4";
                result.FormatSummary = string.Format("MP4 ({0}, {1}×{2})", ShortEncoderLabel(usedEncoder), outW, outH);
                return result;
            }
            finally
            {
                if (File.Exists(tmpOut))
                {
                    try { File.Delete(tmpOut); } catch { }
                }
            }
        }

        private static long ComputeSmartAudioBps(bool hasAudio, long totalBps)
        {
            if (!hasAudio) return 0L;
            if (totalBps >= 1200000L) return 160000L;
            if (totalBps >= 650000L) return 128000L;
            if (totalBps >= 340000L) return 96000L;
            if (totalBps >= 180000L) return 64000L;
            return Math.Max(32000L, totalBps / 4);
        }

        private static bool TryLosslessMp4MetadataStrip(string sourcePath, string tmpOut, CancellationToken ct)
        {
            string args = string.Format(
                "-y -hide_banner -loglevel error -i \"{0}\" -map 0:v:0 -map 0:a:0? -c copy -map_metadata -1 -movflags +faststart \"{1}\"",
                sourcePath, tmpOut);
            FfmpegRunResult r = FfmpegRuntime.RunFfmpeg(args, null, ct, 0);
            if (r.WasCancelled) ct.ThrowIfCancellationRequested();
            return r.ExitCode == 0 && File.Exists(tmpOut) && new FileInfo(tmpOut).Length > 0;
        }

        public static string ExtractPreviewFramePng(string videoPath, string outPngPath, double durationSeconds, CancellationToken ct)
        {
            double seekSec = durationSeconds > 1.0 ? Math.Min(durationSeconds * 0.35, 10.0) : 0.0;
            string args = string.Format(
                CultureInfo.InvariantCulture,
                "-y -hide_banner -loglevel error -ss {0:0.##} -i \"{1}\" -frames:v 1 -vf \"scale='min(960,iw)':-2\" \"{2}\"",
                seekSec, videoPath, outPngPath);
            FfmpegRunResult r = FfmpegRuntime.RunFfmpeg(args, null, ct, 15000);
            if (r.ExitCode == 0 && File.Exists(outPngPath) && new FileInfo(outPngPath).Length > 0)
            {
                return outPngPath;
            }
            return null;
        }

        private static bool TryEncodeVideo(
            string sourcePath,
            string tmpOut,
            string encoder,
            bool wantHevc,
            int outW,
            int outH,
            int dispW,
            int dispH,
            bool useTargetBitrate,
            long videoBps,
            long audioBps,
            bool hasAudio,
            BatchSettings settings,
            double durationSeconds,
            Action<double> onProgress,
            CancellationToken ct)
        {
            string vfArg = (outW != dispW || outH != dispH)
                ? string.Format("-vf \"scale={0}:{1}:flags=lanczos\"", outW, outH)
                : "-vf \"scale=trunc(iw/2)*2:trunc(ih/2)*2\"";

            string encArgs = BuildEncoderFlags(encoder, wantHevc, useTargetBitrate, videoBps, settings.QualityPreset);
            string audioArgs = hasAudio
                ? string.Format("-c:a aac -b:a {0}k -ac 2", Math.Max(32, audioBps / 1000))
                : "-an";
            string metaFlag = settings.StripMetadata ? "-map_metadata -1 " : string.Empty;
            string tagFlag = wantHevc ? "-tag:v hvc1 " : string.Empty;

            string args = string.Format(
                "-y -hide_banner -i \"{0}\" -map 0:v:0 -map 0:a:0? {1} -pix_fmt yuv420p {2} {3}{4} {5}-movflags +faststart \"{6}\"",
                sourcePath, vfArg, encArgs, tagFlag, audioArgs, metaFlag, tmpOut);

            FfmpegRunResult run = FfmpegRuntime.RunFfmpeg(args, MakeProgressCallback(durationSeconds, onProgress), ct, 0);
            if (run.WasCancelled) ct.ThrowIfCancellationRequested();
            return run.ExitCode == 0 && File.Exists(tmpOut) && new FileInfo(tmpOut).Length > 0;
        }

        private static string BuildEncoderFlags(string encoder, bool wantHevc, bool useTargetBitrate, long videoBps, QualityPreset preset)
        {
            int qCrf = wantHevc
                ? (preset == QualityPreset.VisuallyLossless ? 23 : preset == QualityPreset.Balanced ? 26 : 30)
                : (preset == QualityPreset.VisuallyLossless ? 20 : preset == QualityPreset.Balanced ? 23 : 27);

            long kbps = Math.Max(50, videoBps / 1000);
            long maxKbps = Math.Max(kbps + 20, (long)(kbps * 1.08));
            long bufKbps = Math.Max(kbps * 2, 128);

            if (encoder == "h264_qsv" || encoder == "hevc_qsv")
            {
                if (useTargetBitrate)
                {
                    return string.Format("-c:v {0} -preset medium -b:v {1}k -maxrate {2}k -bufsize {3}k", encoder, kbps, maxKbps, bufKbps);
                }
                return string.Format("-c:v {0} -preset medium -global_quality {1}", encoder, qCrf + 1);
            }
            if (encoder == "h264_nvenc" || encoder == "hevc_nvenc")
            {
                if (useTargetBitrate)
                {
                    return string.Format("-c:v {0} -preset p4 -rc vbr -b:v {1}k -maxrate {2}k -bufsize {3}k", encoder, kbps, maxKbps, bufKbps);
                }
                return string.Format("-c:v {0} -preset p4 -rc vbr -cq {1} -b:v 0", encoder, qCrf + 1);
            }
            if (encoder == "h264_amf" || encoder == "hevc_amf")
            {
                if (useTargetBitrate)
                {
                    return string.Format("-c:v {0} -quality balanced -b:v {1}k -maxrate {2}k -bufsize {3}k", encoder, kbps, maxKbps, bufKbps);
                }
                return string.Format("-c:v {0} -quality balanced -rc cqp -qp_i {1} -qp_p {1}", encoder, qCrf + 1);
            }
            if (encoder == "h264_mf")
            {
                long mfRate = useTargetBitrate ? kbps : (preset == QualityPreset.VisuallyLossless ? 6000 : preset == QualityPreset.Balanced ? 3500 : 1800);
                return string.Format("-c:v h264_mf -b:v {0}k", mfRate);
            }

            // CPU libx264 / libx265
            if (useTargetBitrate)
            {
                return string.Format("-c:v {0} -preset fast -b:v {1}k -maxrate {2}k -bufsize {3}k", encoder, kbps, maxKbps, bufKbps);
            }
            return string.Format("-c:v {0} -preset fast -crf {1}", encoder, qCrf);
        }

        private static string SelectPrimaryEncoder(BatchSettings settings, GpuCapabilities caps)
        {
            if (settings.UseHevc)
            {
                if (settings.PreferGpu && !string.IsNullOrEmpty(caps.BestHevcHwEncoder))
                {
                    return caps.BestHevcHwEncoder;
                }
                return "libx265";
            }
            else
            {
                if (settings.PreferGpu && !string.IsNullOrEmpty(caps.BestH264HwEncoder))
                {
                    return caps.BestH264HwEncoder;
                }
                return "libx264";
            }
        }

        private static string ShortEncoderLabel(string enc)
        {
            if (enc == "h264_qsv") return "H.264 QSV GPU";
            if (enc == "hevc_qsv") return "HEVC QSV GPU";
            if (enc == "h264_nvenc") return "H.264 NVENC GPU";
            if (enc == "hevc_nvenc") return "HEVC NVENC GPU";
            if (enc == "h264_amf") return "H.264 AMF GPU";
            if (enc == "hevc_amf") return "HEVC AMF GPU";
            if (enc == "h264_mf") return "H.264 MF GPU";
            if (enc == "libx265") return "HEVC x265";
            return "H.264 x264";
        }

        private static string BuildRemuxAudioArgs(VideoProbeInfo probe)
        {
            if (!probe.HasAudio) return "-an ";
            if (probe.AudioCodec == "aac" || probe.AudioCodec == "mp3") return "-c:a copy ";
            return "-c:a aac -b:a 160k ";
        }

        private static bool FitsVideoResolutionCap(int w, int h, int maxShortEdge)
        {
            if (maxShortEdge <= 0) return true;
            int shortEdge = Math.Min(w, h);
            int longEdge = Math.Max(w, h);
            int maxLongEdge = (int)Math.Round(maxShortEdge * 16.0 / 9.0) + 16;
            return shortEdge <= maxShortEdge && longEdge <= maxLongEdge;
        }

        private static void ComputeCappedDimensions(int w, int h, int maxShortEdge, out int outW, out int outH)
        {
            outW = w;
            outH = h;
            if (maxShortEdge <= 0) return;

            int shortEdge = Math.Min(w, h);
            int longEdge = Math.Max(w, h);
            int maxLongEdge = (int)Math.Round(maxShortEdge * 16.0 / 9.0);

            double scaleShort = shortEdge > maxShortEdge ? (double)maxShortEdge / shortEdge : 1.0;
            double scaleLong = longEdge > maxLongEdge ? (double)maxLongEdge / longEdge : 1.0;
            double scale = Math.Min(scaleShort, scaleLong);

            if (scale < 0.999)
            {
                outW = MakeEven(Math.Max(2, (int)Math.Round(w * scale)));
                outH = MakeEven(Math.Max(2, (int)Math.Round(h * scale)));
            }
        }

        private static int MakeEven(int v)
        {
            int e = (v / 2) * 2;
            return e < 2 ? 2 : e;
        }

        private static Action<string> MakeProgressCallback(double totalSeconds, Action<double> onProgress)
        {
            if (onProgress == null || totalSeconds <= 0.1) return null;
            return delegate(string line)
            {
                Match m = RxTime.Match(line);
                if (!m.Success) return;
                double h, min, s;
                if (double.TryParse(m.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out h)
                    && double.TryParse(m.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out min)
                    && double.TryParse(m.Groups[3].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out s))
                {
                    double cur = h * 3600.0 + min * 60.0 + s;
                    double pct = cur / totalSeconds;
                    if (pct < 0.0) pct = 0.0;
                    if (pct > 0.99) pct = 0.99;
                    onProgress(pct);
                }
            };
        }

        private static void CopyFileAtomicAndTimestamps(string sourcePath, string destPath, BatchSettings settings, bool replaceOrig)
        {
            string dir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string tmp = destPath + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".mediaforge.tmp";
            try
            {
                File.Copy(sourcePath, tmp, true);
                BatchCoordinator.CommitTempFile(tmp, destPath, sourcePath, settings, replaceOrig);
            }
            finally
            {
                if (File.Exists(tmp)) { try { File.Delete(tmp); } catch { } }
            }
        }
    }
}
