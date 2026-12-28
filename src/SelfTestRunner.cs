using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Windows;

namespace MediaForge
{
    public static class SelfTestRunner
    {
        public static int Run(string workDir)
        {
            List<string> report = new List<string>();
            if (!Directory.Exists(workDir)) Directory.CreateDirectory(workDir);

            try
            {
                // TEST 1: Offline FFmpeg Self-Extraction & GPU Encoder Probe
                string ffPath = FfmpegRuntime.EnsureFfmpegPath();
                Assert(File.Exists(ffPath) && new FileInfo(ffPath).Length > 1024 * 1024, "Extracted ffmpeg.exe missing or empty");
                GpuCapabilities caps = FfmpegRuntime.ProbeCapabilities();
                Assert(caps.AvailableH264Encoders.Contains("libx264"), "libx264 must be available");
                report.Add(string.Format("PASS [1/8] Offline FFmpeg extraction + GPU probe ({0})", caps.FriendlySummary));

                // TEST 2: Pixel-Level Alpha Routing (Opaque BMP, Opaque WebP, Fake-Alpha PNG, Noise PNG, Real Semi-Transparent PNG & WebP)
                string t2In = Path.Combine(workDir, "t2_in");
                string t2Out = Path.Combine(workDir, "t2_out");
                Directory.CreateDirectory(t2In);
                Directory.CreateDirectory(t2Out);

                string opaqueBmp = Path.Combine(t2In, "opaque.bmp");
                CreateOpaqueGradientImage(opaqueBmp, 480, 320, ImageFormat.Bmp);

                string fakeAlphaPng = Path.Combine(t2In, "fake_alpha.png");
                CreateRgbaPatternPng(fakeAlphaPng, 480, 320, 255, false);

                string tinyNoisePng = Path.Combine(t2In, "tiny_noise.png");
                CreateRgbaPatternPng(tinyNoisePng, 320, 240, 254, false);

                string realAlphaPng = Path.Combine(t2In, "real_alpha.png");
                CreateRgbaPatternPng(realAlphaPng, 420, 420, 0, true);

                // Generate WebP variants via FFmpeg (both opaque WebP and semi-transparent WebP!)
                string opaqueWebp = Path.Combine(t2In, "opaque_from_webp.webp");
                RunTestFfmpeg(string.Format("-y -hide_banner -loglevel error -i \"{0}\" -c:v libwebp -lossless 1 \"{1}\"", opaqueBmp, opaqueWebp));
                Assert(File.Exists(opaqueWebp), "Failed to create test opaque WebP");

                string realAlphaWebp = Path.Combine(t2In, "real_alpha_webp.webp");
                RunTestFfmpeg(string.Format("-y -hide_banner -loglevel error -i \"{0}\" -c:v libwebp -lossless 1 \"{1}\"", realAlphaPng, realAlphaWebp));
                Assert(File.Exists(realAlphaWebp), "Failed to create test transparent WebP");

                BatchSettings s2 = new BatchSettings();
                s2.Mode = CompressionMode.SmartQuality;
                s2.QualityPreset = QualityPreset.Balanced;
                s2.IgnoreNearOpaqueNoise = true;
                s2.OutputMode = OutputMode.SeparateFolder;
                s2.OutputRootFolder = t2Out;
                BatchCoordinator.ResetPathReservations();

                ProcessResult rOpaqueBmp = PhotoProcessor.ProcessPhoto(opaqueBmp, t2Out, "opaque", 0, s2, false, CancellationToken.None);
                Assert(rOpaqueBmp.OutputExtension == ".jpg", "Opaque BMP should convert to .jpg");

                ProcessResult rOpaqueWebp = PhotoProcessor.ProcessPhoto(opaqueWebp, t2Out, "opaque_from_webp", 0, s2, false, CancellationToken.None);
                Assert(rOpaqueWebp.OutputExtension == ".jpg", "Opaque WebP should convert to .jpg");

                ProcessResult rFakeAlpha = PhotoProcessor.ProcessPhoto(fakeAlphaPng, t2Out, "fake_alpha", 0, s2, false, CancellationToken.None);
                Assert(rFakeAlpha.OutputExtension == ".jpg", "RGBA PNG with 100% alpha=255 pixels must convert to .jpg");

                ProcessResult rNoiseTol = PhotoProcessor.ProcessPhoto(tinyNoisePng, t2Out, "tiny_noise_tol", 0, s2, false, CancellationToken.None);
                Assert(rNoiseTol.OutputExtension == ".jpg", "Near-opaque alpha=254 PNG should convert to .jpg when tolerance ON");

                s2.IgnoreNearOpaqueNoise = false;
                ProcessResult rNoiseStrict = PhotoProcessor.ProcessPhoto(tinyNoisePng, t2Out, "tiny_noise_strict", 0, s2, false, CancellationToken.None);
                Assert(rNoiseStrict.OutputExtension == ".png", "Near-opaque alpha=254 PNG must stay .png when strict mode ON");

                s2.IgnoreNearOpaqueNoise = true;
                ProcessResult rRealPng = PhotoProcessor.ProcessPhoto(realAlphaPng, t2Out, "real_alpha", 0, s2, false, CancellationToken.None);
                Assert(rRealPng.OutputExtension == ".png", "Real semi-transparent PNG must stay .png");
                VerifyAlphaDistribution(rRealPng.OutputPath, "real_alpha output");

                ProcessResult rRealWebp = PhotoProcessor.ProcessPhoto(realAlphaWebp, t2Out, "real_alpha_webp", 0, s2, false, CancellationToken.None);
                Assert(rRealWebp.OutputExtension == ".png", "Real semi-transparent WebP must convert to .png");
                VerifyAlphaDistribution(rRealWebp.OutputPath, "real_alpha_webp output");

                report.Add("PASS [2/8] Pixel-level alpha routing verified (BMP/WebP/fake-RGBA -> JPG; strict/tolerance toggle; semi-transparent PNG/WebP -> PNG with 8-bit alpha)");

                // TEST 3: EXIF Orientation Auto-Rotate & Timestamp Preservation
                string t3In = Path.Combine(workDir, "t3_in");
                string t3Out = Path.Combine(workDir, "t3_out");
                Directory.CreateDirectory(t3In);
                Directory.CreateDirectory(t3Out);

                string exifPhoto = Path.Combine(t3In, "rotated_camera.jpg");
                CreateRotatedExifJpeg(exifPhoto, 400, 200, 6); // 400x200 tagged 90 CW -> should become 200x400 portrait!
                DateTime targetUtc = new DateTime(2022, 8, 19, 12, 0, 0, DateTimeKind.Utc);
                File.SetLastWriteTimeUtc(exifPhoto, targetUtc);

                BatchSettings s3 = new BatchSettings();
                s3.Mode = CompressionMode.SmartQuality;
                s3.PreserveTimestamps = true;
                s3.StripMetadata = true;
                s3.OutputMode = OutputMode.SeparateFolder;
                s3.OutputRootFolder = t3Out;
                BatchCoordinator.ResetPathReservations();

                ProcessResult rExif = PhotoProcessor.ProcessPhoto(exifPhoto, t3Out, "rotated_camera", 0, s3, false, CancellationToken.None);
                Assert(rExif.OutputWidth == 200 && rExif.OutputHeight == 400, string.Format("EXIF 6 rotation expected 200x400, got {0}x{1}", rExif.OutputWidth, rExif.OutputHeight));
                DateTime outTimeUtc = File.GetLastWriteTimeUtc(rExif.OutputPath);
                Assert(Math.Abs((outTimeUtc - targetUtc).TotalSeconds) < 2.5, "Original LastWriteTimeUtc was not preserved");
                report.Add("PASS [3/8] EXIF orientation auto-rotation (400x200 -> 200x400 upright) + original timestamp preservation verified");

                // TEST 4: Photo & Transparent PNG Target-Size Compression + GDI+/FFmpeg Round-Trip Validation
                string t4In = Path.Combine(workDir, "t4_in");
                string t4Out = Path.Combine(workDir, "t4_out");
                Directory.CreateDirectory(t4In);
                Directory.CreateDirectory(t4Out);

                string bigPhoto = Path.Combine(t4In, "big_photo.png");
                CreateHighDetailOpaquePng(bigPhoto, 1800, 1350);

                string bigAlphaPng = Path.Combine(t4In, "big_transparent.png");
                CreateHighDetailTransparentPng(bigAlphaPng, 1200, 1200);

                BatchSettings s4 = new BatchSettings();
                s4.Mode = CompressionMode.PerFileMaxSize;
                s4.PhotoMaxBytes = 90L * 1024L;
                s4.OutputMode = OutputMode.SeparateFolder;
                s4.OutputRootFolder = t4Out;
                BatchCoordinator.ResetPathReservations();

                ProcessResult rBigPhoto = PhotoProcessor.ProcessPhoto(bigPhoto, t4Out, "big_photo", 90L * 1024L, s4, false, CancellationToken.None);
                Assert(rBigPhoto.OutputExtension == ".jpg", "Big opaque photo must become .jpg");
                Assert(rBigPhoto.OutputBytes <= 90L * 1024L, string.Format("Big photo exceeded 90 KB target: {0} bytes", rBigPhoto.OutputBytes));

                ProcessResult rBigAlpha = PhotoProcessor.ProcessPhoto(bigAlphaPng, t4Out, "big_transparent", 95L * 1024L, s4, false, CancellationToken.None);
                Assert(rBigAlpha.OutputExtension == ".png", "Big transparent graphic must stay .png");
                Assert(rBigAlpha.OutputBytes <= 95L * 1024L, string.Format("Big transparent PNG exceeded 95 KB target: {0} bytes", rBigAlpha.OutputBytes));
                VerifyAlphaDistribution(rBigAlpha.OutputPath, "quantized big transparent PNG");
                // Validate quantized 8-bit alpha PNG decodes with zero errors in FFmpeg too!
                RunTestFfmpeg(string.Format("-hide_banner -v error -i \"{0}\" -f null -", rBigAlpha.OutputPath));

                report.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "PASS [4/8] Target-size photo compression verified (JPG {0} -> {1}; 8-bit Alpha PNG {2} -> {3}, GDI+ & FFmpeg round-trip OK)",
                    QueueItem.FormatBytes(rBigPhoto.OriginalBytes), QueueItem.FormatBytes(rBigPhoto.OutputBytes),
                    QueueItem.FormatBytes(rBigAlpha.OriginalBytes), QueueItem.FormatBytes(rBigAlpha.OutputBytes)));

                // TEST 5: Video Batch Conversion (Instant Lossless Remux + Target-Size Compression + HEVC)
                string t5In = Path.Combine(workDir, "t5_in");
                string t5Out = Path.Combine(workDir, "t5_out");
                Directory.CreateDirectory(t5In);
                Directory.CreateDirectory(t5Out);

                string clipMkv = Path.Combine(t5In, "clip_remux.mkv");
                RunTestFfmpeg(string.Format(
                    "-y -hide_banner -loglevel error -f lavfi -i \"testsrc2=size=640x360:rate=24:duration=2\" -f lavfi -i \"sine=frequency=440:duration=2\" -pix_fmt yuv420p -c:v libx264 -preset ultrafast -crf 24 -c:a aac -b:a 128k \"{0}\"",
                    clipMkv));
                Assert(File.Exists(clipMkv), "Failed generating clip_remux.mkv");

                string clipAvi = Path.Combine(t5In, "clip_heavy.avi");
                RunTestFfmpeg(string.Format(
                    "-y -hide_banner -loglevel error -f lavfi -i \"testsrc2=size=1280x720:rate=24:duration=3\" -f lavfi -i \"sine=frequency=660:duration=3\" -c:v mpeg4 -q:v 2 -c:a libmp3lame -b:a 192k \"{0}\"",
                    clipAvi));
                Assert(File.Exists(clipAvi), "Failed generating clip_heavy.avi");

                BatchSettings s5Remux = new BatchSettings();
                s5Remux.Mode = CompressionMode.PerFileMaxSize;
                s5Remux.VideoMaxBytes = 5L * 1024L * 1024L;
                s5Remux.AllowLosslessRemux = true;
                s5Remux.OutputMode = OutputMode.SeparateFolder;
                s5Remux.OutputRootFolder = t5Out;
                BatchCoordinator.ResetPathReservations();

                ProcessResult rRemux = VideoProcessor.ProcessVideo(clipMkv, t5Out, "clip_remux", s5Remux.VideoMaxBytes, s5Remux, false, null, CancellationToken.None);
                Assert(rRemux.Success && rRemux.UsedLosslessRemux, "Compatible MKV under target must use instant lossless remux");

                long videoCap = 400L * 1024L;
                BatchSettings s5Comp = new BatchSettings();
                s5Comp.Mode = CompressionMode.PerFileMaxSize;
                s5Comp.VideoMaxBytes = videoCap;
                s5Comp.PreferGpu = true;
                s5Comp.UseHevc = false;
                s5Comp.OutputMode = OutputMode.SeparateFolder;
                s5Comp.OutputRootFolder = t5Out;

                ProcessResult rVidComp = VideoProcessor.ProcessVideo(clipAvi, t5Out, "clip_heavy", videoCap, s5Comp, false, null, CancellationToken.None);
                Assert(rVidComp.Success, "AVI -> MP4 compression failed");
                Assert(rVidComp.OutputBytes <= (long)(videoCap * 1.05), string.Format("Video exceeded 400 KB target: {0} bytes", rVidComp.OutputBytes));
                VideoProbeInfo probedOut = VideoProcessor.ProbeVideo(rVidComp.OutputPath, CancellationToken.None);
                Assert(probedOut.IsValid && probedOut.VideoCodec == "h264" && probedOut.HasAudio && probedOut.AudioCodec == "aac", "Output MP4 probe mismatch");
                Assert(Math.Abs(probedOut.DurationSeconds - 3.0) < 0.6, "Output MP4 duration drifted");

                // Quick HEVC check
                BatchSettings s5Hevc = s5Comp.Clone();
                s5Hevc.UseHevc = true;
                ProcessResult rHevc = VideoProcessor.ProcessVideo(clipAvi, t5Out, "clip_hevc", videoCap, s5Hevc, false, null, CancellationToken.None);
                VideoProbeInfo probedHevc = VideoProcessor.ProbeVideo(rHevc.OutputPath, CancellationToken.None);
                Assert(probedHevc.IsValid && probedHevc.VideoCodec == "hevc", "HEVC MP4 probe mismatch");

                report.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "PASS [5/8] Video engine verified (MKV lossless remux OK; AVI {0} -> MP4 H.264 {1} [{2}]; HEVC MP4 {3} OK)",
                    QueueItem.FormatBytes(rVidComp.OriginalBytes), QueueItem.FormatBytes(rVidComp.OutputBytes),
                    rVidComp.FormatSummary, QueueItem.FormatBytes(rHevc.OutputBytes)));

                // TEST 6: Nested Subfolder Mirroring, Total Batch Budget & Crash-Safe Resume
                string t6In = Path.Combine(workDir, "t6_tree_in");
                string t6Out = Path.Combine(workDir, "t6_tree_out");
                Directory.CreateDirectory(Path.Combine(t6In, "AlbumA", "Sub1"));
                Directory.CreateDirectory(Path.Combine(t6In, "AlbumA", "Sub2"));
                Directory.CreateDirectory(Path.Combine(t6In, "Clips"));

                File.Copy(bigPhoto, Path.Combine(t6In, "AlbumA", "Sub1", "p1.png"), true);
                File.Copy(realAlphaPng, Path.Combine(t6In, "AlbumA", "Sub2", "p2.png"), true);
                File.Copy(clipAvi, Path.Combine(t6In, "Clips", "v1.avi"), true);

                List<QueueItem> treeItems = BatchCoordinator.ScanInputs(new string[] { t6In }, new HashSet<string>(StringComparer.OrdinalIgnoreCase), null, CancellationToken.None);
                Assert(treeItems.Count == 3, "Tree scan expected 3 items, found " + treeItems.Count);

                long totalBudget = 650L * 1024L;
                BatchSettings s6 = new BatchSettings();
                s6.Mode = CompressionMode.TotalBatchBudget;
                s6.TotalBatchBudgetBytes = totalBudget;
                s6.OutputMode = OutputMode.SeparateFolder;
                s6.OutputRootFolder = t6Out;
                s6.EnableCrashSafeResume = true;

                BatchRunSummary sum1 = BatchCoordinator.ExecuteBatch(treeItems, s6, null, CancellationToken.None, null, null);
                Assert(sum1.SucceededCount == 3 && sum1.FailedCount == 0, "Nested batch run failed");
                Assert(File.Exists(Path.Combine(t6Out, "AlbumA", "Sub1", "p1.jpg")), "Mirrored Sub1/p1.jpg missing");
                Assert(File.Exists(Path.Combine(t6Out, "AlbumA", "Sub2", "p2.png")), "Mirrored Sub2/p2.png missing");
                Assert(File.Exists(Path.Combine(t6Out, "Clips", "v1.mp4")), "Mirrored Clips/v1.mp4 missing");
                Assert(sum1.TotalOutputBytes <= (long)(totalBudget * 1.05), string.Format("Total Batch Budget exceeded: {0} > {1}", sum1.TotalOutputBytes, totalBudget));

                // Second run with Crash-Safe Resume enabled: all 3 must skip cleanly!
                List<QueueItem> treeItems2 = BatchCoordinator.ScanInputs(new string[] { t6In }, new HashSet<string>(StringComparer.OrdinalIgnoreCase), null, CancellationToken.None);
                BatchRunSummary sum2 = BatchCoordinator.ExecuteBatch(treeItems2, s6, null, CancellationToken.None, null, null);
                Assert(sum2.SkippedCount == 3 && sum2.SucceededCount == 0, string.Format("Crash-safe resume expected 3 skipped, got skipped={0}, succeeded={1}", sum2.SkippedCount, sum2.SucceededCount));

                report.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "PASS [6/8] Nested subfolder mirroring + Total Batch Budget ({0} -> {1} <= {2}) + Crash-Safe Resume (3/3 skipped) verified",
                    QueueItem.FormatBytes(sum1.TotalOriginalBytes), QueueItem.FormatBytes(sum1.TotalOutputBytes), QueueItem.FormatBytes(totalBudget)));

                // TEST 7: Sample Preview Engine (Photo + Video)
                SamplePreviewReport prevPhoto = BatchCoordinator.RunSamplePreview(treeItems[0], treeItems, s6, CancellationToken.None);
                Assert(prevPhoto != null && prevPhoto.Result.Success && File.Exists(prevPhoto.AfterVisualPath), "Photo Sample Preview failed");
                try { Directory.Delete(prevPhoto.TempDir, true); } catch { }

                QueueItem vidQueueItem = null;
                for (int i = 0; i < treeItems.Count; i++) if (treeItems[i].Kind == MediaKind.Video) vidQueueItem = treeItems[i];
                Assert(vidQueueItem != null, "Video item missing for sample preview test");
                SamplePreviewReport prevVideo = BatchCoordinator.RunSamplePreview(vidQueueItem, treeItems, s6, CancellationToken.None);
                Assert(prevVideo != null && prevVideo.Result.Success && File.Exists(prevVideo.BeforeVisualPath) && File.Exists(prevVideo.AfterVisualPath), "Video Sample Preview frames failed");
                try { Directory.Delete(prevVideo.TempDir, true); } catch { }

                report.Add("PASS [7/8] Sample Before/After Preview engine verified for both photos and videos");

                // TEST 8: Zero File-Size Inflation Guarantee (Photos & Videos across SmartQuality + StripMetadata) & WorkArea Window Bounds
                string t8In = Path.Combine(workDir, "t8_in");
                string t8Out = Path.Combine(workDir, "t8_out");
                Directory.CreateDirectory(t8In);
                Directory.CreateDirectory(t8Out);

                // 8a. Pre-compressed WhatsApp-style Q70 JPEG with EXIF tag tested under SmartQuality High (Q88) + StripMetadata ON
                string waJpg = Path.Combine(t8In, "IMG-20250818-WA0035.jpg");
                CreatePreCompressedExifJpeg(waJpg, 800, 600, 70);

                // 8b. Tightly compressed Q55 WebP converted to JPG under SmartQuality High (Q88)
                string tightWebp = Path.Combine(t8In, "tight_photo.webp");
                RunTestFfmpeg(string.Format("-y -hide_banner -loglevel error -i \"{0}\" -c:v libwebp -quality 55 \"{1}\"", waJpg, tightWebp));
                Assert(File.Exists(tightWebp), "Failed creating tight_photo.webp");

                // 8c. Compact CRF-31 MP4 + compact VP9 WebM tested under SmartQuality High + StripMetadata ON
                string tightMp4 = Path.Combine(t8In, "tight_clip.mp4");
                RunTestFfmpeg(string.Format(
                    "-y -hide_banner -loglevel error -f lavfi -i \"testsrc2=size=640x360:rate=24:duration=2\" -f lavfi -i \"sine=frequency=520:duration=2\" -pix_fmt yuv420p -c:v libx264 -preset fast -crf 31 -c:a aac -b:a 64k \"{0}\"",
                    tightMp4));
                Assert(File.Exists(tightMp4), "Failed creating tight_clip.mp4");

                string tightWebm = Path.Combine(t8In, "tight_clip.webm");
                RunTestFfmpeg(string.Format(
                    "-y -hide_banner -loglevel error -f lavfi -i \"testsrc2=size=640x360:rate=24:duration=2\" -f lavfi -i \"sine=frequency=520:duration=2\" -c:v libvpx -b:v 220k -c:a libopus -b:a 48k \"{0}\"",
                    tightWebm));
                Assert(File.Exists(tightWebm), "Failed creating tight_clip.webm");

                BatchSettings s8 = new BatchSettings();
                s8.Mode = CompressionMode.SmartQuality;
                s8.QualityPreset = QualityPreset.VisuallyLossless; // Q88 / CRF 20 — highest quality preset!
                s8.StripMetadata = true;
                s8.OutputMode = OutputMode.SeparateFolder;
                s8.OutputRootFolder = t8Out;
                BatchCoordinator.ResetPathReservations();

                ProcessResult rWa = PhotoProcessor.ProcessPhoto(waJpg, t8Out, "IMG-20250818-WA0035", 0, s8, false, CancellationToken.None);
                Assert(rWa.Success && rWa.OutputBytes < rWa.OriginalBytes,
                    string.Format("WhatsApp-style JPG inflated or did not strip EXIF under Quality High + StripMetadata: {0} -> {1}", rWa.OriginalBytes, rWa.OutputBytes));
                using (Image verifyWa = Image.FromFile(rWa.OutputPath))
                {
                    Assert(verifyWa.Width == 800 && verifyWa.Height == 600, "Losslessly stripped JPG dimensions invalid");
                    int[] propIds = verifyWa.PropertyIdList;
                    bool stillHasInjectedExif = false;
                    if (propIds != null)
                    {
                        for (int pIdx = 0; pIdx < propIds.Length; pIdx++)
                        {
                            if (propIds[pIdx] == 0x010E) { stillHasInjectedExif = true; break; }
                        }
                    }
                    Assert(!stillHasInjectedExif, "Lossless JPEG metadata strip left injected EXIF 0x010E tag behind");
                }

                ProcessResult rTightWebp = PhotoProcessor.ProcessPhoto(tightWebp, t8Out, "tight_photo", 0, s8, false, CancellationToken.None);
                Assert(rTightWebp.Success && rTightWebp.OutputExtension == ".jpg" && rTightWebp.OutputBytes <= rTightWebp.OriginalBytes,
                    string.Format("Tight WebP -> JPG inflated: {0} -> {1}", rTightWebp.OriginalBytes, rTightWebp.OutputBytes));

                ProcessResult rTightMp4 = VideoProcessor.ProcessVideo(tightMp4, t8Out, "tight_clip_mp4", 0, s8, false, null, CancellationToken.None);
                Assert(rTightMp4.Success && rTightMp4.OutputBytes <= rTightMp4.OriginalBytes,
                    string.Format("Compact MP4 inflated under Quality High + StripMetadata: {0} -> {1}", rTightMp4.OriginalBytes, rTightMp4.OutputBytes));

                ProcessResult rTightWebm = VideoProcessor.ProcessVideo(tightWebm, t8Out, "tight_clip_webm", 0, s8, false, null, CancellationToken.None);
                Assert(rTightWebm.Success && rTightWebm.OutputBytes <= rTightWebm.OriginalBytes,
                    string.Format("Compact WebM -> MP4 inflated under Quality High: {0} -> {1}", rTightWebm.OriginalBytes, rTightWebm.OutputBytes));

                // 8d. Verify WorkArea window sizing never exceeds screen work area so titlebar stays draggable (headless-safe!)
                Rect wa = SystemParameters.WorkArea;
                Rect[] testWorkAreas = new Rect[] { new Rect(0, 0, 1366, 728), new Rect(0, 0, 1024, 560), wa };
                for (int wIdx = 0; wIdx < testWorkAreas.Length; wIdx++)
                {
                    Rect curWa = testWorkAreas[wIdx];
                    if (curWa.Width < 640 || curWa.Height < 460) continue;
                    double fw, fh, fl, ft, fmw, fmh;
                    Theme.ComputeWorkAreaFit(curWa, 1180, 680, 880, 520, out fw, out fh, out fl, out ft, out fmw, out fmh);
                    Assert(fw <= curWa.Width - 16.0 && fh <= curWa.Height - 16.0,
                        string.Format("Window ({0}x{1}) exceeded WorkArea ({2}x{3})", fw, fh, curWa.Width, curWa.Height));
                    Assert(ft >= curWa.Top + 8.0 && fl >= curWa.Left + 8.0,
                        string.Format("Window origin ({0},{1}) started off-screen above WorkArea ({2},{3})", fl, ft, curWa.Left, curWa.Top));
                }

                report.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "PASS [8/8] Zero-inflation guarantee & WorkArea clamp verified (WA JPG {0}->{1}; WebP {2}->{3}; MP4 {4}->{5}; WebM {6}->{7}; WorkArea {8:0}x{9:0})",
                    QueueItem.FormatBytes(rWa.OriginalBytes), QueueItem.FormatBytes(rWa.OutputBytes),
                    QueueItem.FormatBytes(rTightWebp.OriginalBytes), QueueItem.FormatBytes(rTightWebp.OutputBytes),
                    QueueItem.FormatBytes(rTightMp4.OriginalBytes), QueueItem.FormatBytes(rTightMp4.OutputBytes),
                    QueueItem.FormatBytes(rTightWebm.OriginalBytes), QueueItem.FormatBytes(rTightWebm.OutputBytes),
                    wa.Width, wa.Height));

                File.WriteAllLines(Path.Combine(workDir, "selftest-report.txt"), report.ToArray(), Encoding.UTF8);
                return 0;
            }
            catch (Exception ex)
            {
                report.Add("FAIL: " + ex.ToString());
                try { File.WriteAllLines(Path.Combine(workDir, "selftest-report.txt"), report.ToArray(), Encoding.UTF8); } catch { }
                return 1;
            }
            finally
            {
                FfmpegRuntime.KillAllActiveProcesses();
            }
        }

        private static void Assert(bool cond, string message)
        {
            if (!cond) throw new InvalidOperationException("Assertion failed: " + message);
        }

        private static void RunTestFfmpeg(string args)
        {
            FfmpegRunResult r = FfmpegRuntime.RunFfmpeg(args, null, CancellationToken.None, 30000);
            if (r.ExitCode != 0)
            {
                throw new InvalidOperationException("FFmpeg test command failed (" + r.ExitCode + "): " + r.StderrText);
            }
        }

        private static void VerifyAlphaDistribution(string pngPath, string label)
        {
            byte[] raw = PhotoProcessor.ReadFileBytesShared(pngPath);
            using (MemoryStream ms = new MemoryStream(raw))
            using (Bitmap bmp = new Bitmap(ms))
            {
                byte[] bgra = PngQuantEncoder.ExtractBgraBytes(bmp);
                bool hasZero = false;
                bool hasSemi = false;
                bool hasOpaque = false;
                for (int i = 3; i < bgra.Length; i += 4)
                {
                    byte a = bgra[i];
                    if (a == 0) hasZero = true;
                    else if (a == 255) hasOpaque = true;
                    else hasSemi = true;
                }
                Assert(hasZero && hasSemi && hasOpaque, label + " must preserve transparent (0), semi-transparent (1..254), and opaque (255) alpha pixels");
            }
        }

        private static void CreateOpaqueGradientImage(string path, int w, int h, ImageFormat fmt)
        {
            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb))
            {
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        bmp.SetPixel(x, y, Color.FromArgb((x * 255) / w, (y * 255) / h, ((x + y) * 127) / (w + h)));
                    }
                }
                bmp.Save(path, fmt);
            }
        }

        private static void CreateRgbaPatternPng(string path, int w, int h, byte fixedAlpha, bool radialSemiAlpha)
        {
            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                byte[] bytes = new byte[w * h * 4];
                double cx = w * 0.5;
                double cy = h * 0.5;
                double maxR = Math.Min(w, h) * 0.45;

                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        int off = (y * w + x) * 4;
                        byte r = (byte)((x * 255) / w);
                        byte g = (byte)((y * 255) / h);
                        byte b = (byte)(((x ^ y) * 3) & 255);
                        byte a;
                        if (!radialSemiAlpha)
                        {
                            a = (x == 5 && y == 5) ? fixedAlpha : (byte)255;
                        }
                        else
                        {
                            double dx = x - cx;
                            double dy = y - cy;
                            double dist = Math.Sqrt(dx * dx + dy * dy);
                            if (dist < maxR * 0.45) a = 255;
                            else if (dist > maxR) a = 0;
                            else
                            {
                                double t = 1.0 - (dist - maxR * 0.45) / (maxR * 0.55);
                                a = (byte)Math.Max(1, Math.Min(254, (int)(t * 255.0)));
                            }
                        }
                        bytes[off] = b;
                        bytes[off + 1] = g;
                        bytes[off + 2] = r;
                        bytes[off + 3] = a;
                    }
                }

                BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    Marshal.Copy(bytes, 0, bd.Scan0, bytes.Length);
                }
                finally
                {
                    bmp.UnlockBits(bd);
                }
                bmp.Save(path, ImageFormat.Png);
            }
        }

        private static void CreateHighDetailOpaquePng(string path, int w, int h)
        {
            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb))
            {
                Random rng = new Random(42);
                BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                try
                {
                    byte[] row = new byte[bd.Stride];
                    for (int y = 0; y < h; y++)
                    {
                        for (int x = 0; x < w; x++)
                        {
                            int n = rng.Next(-28, 29);
                            int r = Math.Max(0, Math.Min(255, ((x * 255) / w) + n + (int)(Math.Sin(x * 0.07) * 35)));
                            int g = Math.Max(0, Math.Min(255, ((y * 255) / h) + n + (int)(Math.Cos(y * 0.09) * 35)));
                            int b = Math.Max(0, Math.Min(255, (((x + y) * 180) / (w + h)) + n));
                            row[x * 3] = (byte)b;
                            row[x * 3 + 1] = (byte)g;
                            row[x * 3 + 2] = (byte)r;
                        }
                        Marshal.Copy(row, 0, IntPtr.Add(bd.Scan0, y * bd.Stride), row.Length);
                    }
                }
                finally
                {
                    bmp.UnlockBits(bd);
                }
                bmp.Save(path, ImageFormat.Png);
            }
        }

        private static void CreateHighDetailTransparentPng(string path, int w, int h)
        {
            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                Random rng = new Random(1337);
                byte[] bytes = new byte[w * h * 4];
                double cx = w * 0.5;
                double cy = h * 0.5;
                double maxR = Math.Min(w, h) * 0.46;

                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        int off = (y * w + x) * 4;
                        double dx = x - cx;
                        double dy = y - cy;
                        double dist = Math.Sqrt(dx * dx + dy * dy);
                        byte a;
                        if (dist < maxR * 0.55) a = 255;
                        else if (dist > maxR) a = 0;
                        else a = (byte)Math.Max(1, Math.Min(254, (int)((1.0 - (dist - maxR * 0.55) / (maxR * 0.45)) * 255.0)));

                        if (a == 0) continue;
                        int noise = rng.Next(-20, 21);
                        int r = Math.Max(0, Math.Min(255, (int)(128 + Math.Sin(x * 0.04) * 90) + noise));
                        int g = Math.Max(0, Math.Min(255, (int)(128 + Math.Cos(y * 0.05) * 90) + noise));
                        int b = Math.Max(0, Math.Min(255, (int)(128 + Math.Sin((x + y) * 0.03) * 90) + noise));
                        bytes[off] = (byte)b;
                        bytes[off + 1] = (byte)g;
                        bytes[off + 2] = (byte)r;
                        bytes[off + 3] = a;
                    }
                }

                BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try { Marshal.Copy(bytes, 0, bd.Scan0, bytes.Length); }
                finally { bmp.UnlockBits(bd); }
                bmp.Save(path, ImageFormat.Png);
            }
        }

        private static void CreateRotatedExifJpeg(string path, int w, int h, ushort orientationTag)
        {
            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.FromArgb(30, 50, 90));
                    g.FillRectangle(Brushes.Coral, 20, 20, w / 2, h / 2);
                }

                PropertyItem pi = (PropertyItem)FormatterServices.GetUninitializedObject(typeof(PropertyItem));
                pi.Id = 0x0112;
                pi.Type = 3; // UInt16
                pi.Len = 2;
                pi.Value = BitConverter.GetBytes(orientationTag);
                bmp.SetPropertyItem(pi);
                bmp.Save(path, ImageFormat.Jpeg);
            }
        }

        private static void CreatePreCompressedExifJpeg(string path, int w, int h, long jpegQuality)
        {
            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb))
            {
                Random rng = new Random(77);
                BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                try
                {
                    byte[] row = new byte[bd.Stride];
                    for (int y = 0; y < h; y++)
                    {
                        for (int x = 0; x < w; x++)
                        {
                            int n = rng.Next(-22, 23);
                            int r = Math.Max(0, Math.Min(255, ((x * 255) / w) + n + (int)(Math.Sin(x * 0.08) * 30)));
                            int g = Math.Max(0, Math.Min(255, ((y * 255) / h) + n + (int)(Math.Cos(y * 0.07) * 30)));
                            int b = Math.Max(0, Math.Min(255, 110 + n));
                            row[x * 3] = (byte)b;
                            row[x * 3 + 1] = (byte)g;
                            row[x * 3 + 2] = (byte)r;
                        }
                        Marshal.Copy(row, 0, IntPtr.Add(bd.Scan0, y * bd.Stride), row.Length);
                    }
                }
                finally
                {
                    bmp.UnlockBits(bd);
                }

                // Inject an EXIF ImageDescription (0x010E) tag so we also verify lossless APP1 metadata stripping
                PropertyItem desc = (PropertyItem)FormatterServices.GetUninitializedObject(typeof(PropertyItem));
                desc.Id = 0x010E;
                desc.Type = 2; // ASCII
                byte[] txt = Encoding.ASCII.GetBytes("MediaForge EXIF Strip Verification Payload 1234567890\0");
                desc.Len = txt.Length;
                desc.Value = txt;
                bmp.SetPropertyItem(desc);

                ImageCodecInfo jpgCodec = null;
                ImageCodecInfo[] encoders = ImageCodecInfo.GetImageEncoders();
                for (int i = 0; i < encoders.Length; i++)
                {
                    if (string.Equals(encoders[i].MimeType, "image/jpeg", StringComparison.OrdinalIgnoreCase))
                    {
                        jpgCodec = encoders[i];
                        break;
                    }
                }
                using (EncoderParameters ep = new EncoderParameters(1))
                {
                    ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, jpegQuality);
                    bmp.Save(path, jpgCodec, ep);
                }
            }
        }
    }
}
