package com.antigravity.mediaforge

import android.content.Context
import android.media.MediaMetadataRetriever
import kotlinx.coroutines.ensureActive
import java.io.File
import kotlin.coroutines.coroutineContext
import kotlin.math.max

object VideoEngine {

    private val VIDEO_EXTS = setOf(
        "mp4", "mkv", "mov", "avi", "webm", "wmv", "flv", "ts",
        "mts", "m2ts", "m4v", "3gp", "mpg", "mpeg", "ogv", "vob"
    )

    fun isVideoExt(ext: String): Boolean = ext.lowercase() in VIDEO_EXTS

    suspend fun processVideo(
        ctx: Context,
        stagedSource: File,
        originalName: String,
        targetBytes: Long,
        settings: BatchSettings,
        outTempDir: File,
        isPaused: () -> Boolean,
        isCancelled: () -> Boolean,
        onProgress: ((Float) -> Unit)?
    ): ProcessOutcome {
        coroutineContext.ensureActive()

        val origBytes = stagedSource.length()
        val srcExt = originalName.substringAfterLast('.', "").lowercase()
        val stem = originalName.substringBeforeLast('.', originalName)
        val probe = probeHybrid(ctx, stagedSource)
        if (!probe.isValid) {
            throw IllegalStateException("Could not probe video stream in \"$originalName\"")
        }

        val dispW = if (probe.rotationDegrees == 90 || probe.rotationDegrees == 270) probe.height else probe.width
        val dispH = if (probe.rotationDegrees == 90 || probe.rotationDegrees == 270) probe.width else probe.height

        val wantHevc = settings.useHevc
        val is10Bit = probe.pixelFormat.equals("yuv420p10le", ignoreCase = true)
        val codecCompatible = if (wantHevc) {
            probe.videoCodec == "hevc" || probe.videoCodec == "h264"
        } else {
            probe.videoCodec == "h264" && !is10Bit && probe.pixelFormat == "yuv420p"
        }

        val fitsCap = MediaMath.fitsVideoResolutionCap(dispW, dispH, settings.maxVideoHeightPx)
        val isAlreadyMp4 = srcExt == "mp4"
        val underTarget = targetBytes > 0L && origBytes <= targetBytes

        val outFile = File(outTempDir, "${stem}_${System.nanoTime()}.mp4")

        // 1. Skip / Lossless Metadata Strip for already-optimal MP4 inputs
        if (isAlreadyMp4 && codecCompatible && fitsCap && settings.skipIfAlreadyUnderTarget &&
            (settings.mode == CompressionMode.PER_FILE_MAX_SIZE || settings.mode == CompressionMode.TOTAL_BATCH_BUDGET) &&
            underTarget
        ) {
            onProgress?.invoke(1f)
            if (settings.stripMetadata) {
                val stripOk = tryLosslessMp4Strip(ctx, stagedSource, outFile, probe.videoCodec == "hevc")
                if (stripOk && outFile.length() <= origBytes) {
                    return ProcessOutcome(
                        outputFile = outFile,
                        outputExtension = "mp4",
                        outputMime = "video/mp4",
                        originalBytes = origBytes,
                        outputBytes = outFile.length(),
                        originalWidth = dispW,
                        originalHeight = dispH,
                        outputWidth = dispW,
                        outputHeight = dispH,
                        formatSummary = "MP4 (Lossless Metadata Strip)",
                        skipped = (outFile.length() == origBytes)
                    )
                }
            }
            stagedSource.copyTo(outFile, overwrite = true)
            return ProcessOutcome(
                outputFile = outFile,
                outputExtension = "mp4",
                outputMime = "video/mp4",
                originalBytes = origBytes,
                outputBytes = origBytes,
                originalWidth = dispW,
                originalHeight = dispH,
                outputWidth = dispW,
                outputHeight = dispH,
                formatSummary = "MP4 (Skipped — Already Optimal)",
                skipped = true
            )
        }

        // 2. Instant Lossless Remux (-c:v copy) for non-MP4 containers already carrying compatible H.264/HEVC
        val eligibleRemux = settings.allowLosslessRemux &&
            !isAlreadyMp4 &&
            codecCompatible &&
            fitsCap &&
            (settings.mode == CompressionMode.SMART_QUALITY || underTarget)

        if (eligibleRemux) {
            val remuxArgs = mutableListOf("-i", stagedSource.path, "-map", "0:v:0", "-map", "0:a:0?", "-c:v", "copy")
            if (probe.videoCodec == "hevc") {
                remuxArgs += listOf("-tag:v", "hvc1")
            }
            if (!probe.hasAudio) {
                remuxArgs += "-an"
            } else if (probe.audioCodec == "aac" || probe.audioCodec == "mp3") {
                remuxArgs += listOf("-c:a", "copy")
            } else {
                remuxArgs += listOf("-c:a", "aac", "-b:a", "160k")
            }
            if (settings.stripMetadata) {
                remuxArgs += listOf("-map_metadata", "-1")
            }
            remuxArgs += listOf("-movflags", "+faststart", outFile.path)

            val (code, _) = FfmpegBridge.run(ctx, remuxArgs, probe.durationSeconds, onProgress)
            coroutineContext.ensureActive()
            if (code == 0 && outFile.exists() && outFile.length() > 0L) {
                val len = outFile.length()
                if (targetBytes <= 0L || len <= (targetBytes * 1.03).toLong()) {
                    onProgress?.invoke(1f)
                    return ProcessOutcome(
                        outputFile = outFile,
                        outputExtension = "mp4",
                        outputMime = "video/mp4",
                        originalBytes = origBytes,
                        outputBytes = len,
                        originalWidth = dispW,
                        originalHeight = dispH,
                        outputWidth = dispW,
                        outputHeight = dispH,
                        formatSummary = "MP4 (Lossless Remux)",
                        usedLosslessRemux = true
                    )
                }
            }
            outFile.delete()
        }

        // 3. Plan target resolution & bitrates (with anti-inflation ceiling + BPP adaptive downscale)
        val effectiveTargetBytes = when {
            targetBytes > 0L -> minOf(targetBytes, origBytes)
            settings.mode == CompressionMode.SMART_QUALITY -> 0L
            else -> targetBytes
        }
        val plan = MediaMath.computeVideoEncodePlan(
            dispW = dispW,
            dispH = dispH,
            fps = probe.fps,
            durationSec = probe.durationSeconds,
            origBytes = origBytes,
            origCodec = probe.videoCodec,
            hasAudio = probe.hasAudio,
            targetBytes = effectiveTargetBytes,
            settings = settings
        )

        var usedEncoderLabel = if (wantHevc) "HEVC x265" else "H.264 x264"
        var encodedOk = false

        // 4. Hybrid Strategy: Try Hardware GPU MediaCodec first when preferred & compatible
        val hwEligibleContainer = srcExt in setOf("mp4", "mov", "mkv", "webm", "3gp", "m4v")
        if (settings.preferHardwareGpu && hwEligibleContainer && probe.durationSeconds > 0.2) {
            val directAacPassthrough = probe.hasAudio &&
                probe.audioCodec == "aac" &&
                (!plan.useTargetBitrate || plan.audioBps >= 128_000L)

            val hwTemp = File(outTempDir, "hw_${System.nanoTime()}.mp4")
            try {
                val hwOk = HardwareVideoTranscoder.transcode(
                    inputFile = stagedSource,
                    outMp4 = hwTemp,
                    outWidth = plan.outWidth,
                    outHeight = plan.outHeight,
                    videoBitrateBps = plan.videoBps,
                    fps = probe.fps,
                    useHevc = wantHevc,
                    copyAudioDirectly = directAacPassthrough,
                    durationUs = (probe.durationSeconds * 1_000_000.0).toLong(),
                    isPaused = isPaused,
                    isCancelled = isCancelled,
                    onProgress = { p -> onProgress?.invoke(p * 0.92f) }
                )

                if (hwOk && hwTemp.exists() && hwTemp.length() > 1024L) {
                    if (directAacPassthrough || !probe.hasAudio) {
                        // Faststart + metadata clean in <0.2s via FFmpeg copy
                        val finalizeArgs = mutableListOf("-i", hwTemp.path, "-c", "copy", "-movflags", "+faststart")
                        if (wantHevc) finalizeArgs += listOf("-tag:v", "hvc1")
                        if (settings.stripMetadata) finalizeArgs += listOf("-map_metadata", "-1")
                        finalizeArgs += outFile.path
                        val (fc, _) = FfmpegBridge.run(ctx, finalizeArgs)
                        if (fc == 0 && outFile.exists() && outFile.length() > 1024L) {
                            encodedOk = true
                            usedEncoderLabel = if (wantHevc) "HEVC GPU MediaCodec" else "H.264 GPU MediaCodec"
                        } else {
                            hwTemp.copyTo(outFile, overwrite = true)
                            encodedOk = true
                            usedEncoderLabel = if (wantHevc) "HEVC GPU MediaCodec" else "H.264 GPU MediaCodec"
                        }
                    } else {
                        // Mux GPU-encoded video stream (-c:v copy) with transcoded AAC audio in <0.4s!
                        val audioKbps = max(32L, plan.audioBps / 1000L)
                        val muxArgs = mutableListOf(
                            "-i", hwTemp.path,
                            "-i", stagedSource.path,
                            "-map", "0:v:0",
                            "-map", "1:a:0?",
                            "-c:v", "copy",
                            "-c:a", "aac",
                            "-b:a", "${audioKbps}k",
                            "-ac", "2",
                            "-movflags", "+faststart"
                        )
                        if (wantHevc) muxArgs += listOf("-tag:v", "hvc1")
                        if (settings.stripMetadata) muxArgs += listOf("-map_metadata", "-1")
                        muxArgs += outFile.path
                        val (mc, _) = FfmpegBridge.run(ctx, muxArgs)
                        if (mc == 0 && outFile.exists() && outFile.length() > 1024L) {
                            encodedOk = true
                            usedEncoderLabel = if (wantHevc) "HEVC GPU MediaCodec" else "H.264 GPU MediaCodec"
                        }
                    }
                }
            } finally {
                hwTemp.delete()
            }
        }

        // 5. Seamless Bundled Offline FFmpeg Fallback (handles AVI/FLV/WMV/exotic codecs or HW failure)
        if (!encodedOk) {
            coroutineContext.ensureActive()
            outFile.delete()
            encodedOk = encodeWithFfmpeg(
                ctx = ctx,
                source = stagedSource,
                outFile = outFile,
                wantHevc = wantHevc,
                outW = plan.outWidth,
                outH = plan.outHeight,
                dispW = dispW,
                dispH = dispH,
                useTargetBitrate = plan.useTargetBitrate,
                videoBps = plan.videoBps,
                audioBps = plan.audioBps,
                hasAudio = probe.hasAudio,
                settings = settings,
                durationSec = probe.durationSeconds,
                onProgress = onProgress
            )
            usedEncoderLabel = if (wantHevc) "HEVC x265" else "H.264 x264"
        }

        if (!encodedOk || !outFile.exists() || outFile.length() == 0L) {
            throw IllegalStateException("Failed to encode video \"$originalName\"")
        }

        // 6. Overshoot Safeguard + Zero-Inflation Cap
        var actualLen = outFile.length()
        val hardCap = if (effectiveTargetBytes > 0L) effectiveTargetBytes else origBytes
        if (hardCap > 0L && actualLen > (hardCap * 1.04).toLong() && probe.durationSeconds > 0.2) {
            coroutineContext.ensureActive()
            val corrRatio = (hardCap * 0.91) / actualLen.toDouble()
            val corrVideoBps = max(45_000L, (plan.videoBps * corrRatio).toLong())
            val corrAudioBps = if (probe.hasAudio) {
                minOf(plan.audioBps, max(32_000L, (plan.audioBps * minOf(1.0, corrRatio + 0.15)).toLong()))
            } else 0L

            val fixFile = File(outTempDir, "fix_${System.nanoTime()}.mp4")
            try {
                val fixOk = encodeWithFfmpeg(
                    ctx, stagedSource, fixFile, wantHevc,
                    plan.outWidth, plan.outHeight, dispW, dispH,
                    true, corrVideoBps, corrAudioBps, probe.hasAudio,
                    settings, probe.durationSeconds, onProgress
                )
                if (fixOk && fixFile.exists() && fixFile.length() in 1 until actualLen) {
                    outFile.delete()
                    fixFile.renameTo(outFile)
                    actualLen = outFile.length()
                    usedEncoderLabel = if (wantHevc) "HEVC x265" else "H.264 x264"
                }
            } finally {
                fixFile.delete()
            }
        }

        // Strict Zero-Inflation guard for already-compatible MP4 sources
        if (isAlreadyMp4 && codecCompatible && fitsCap && actualLen >= origBytes &&
            (targetBytes <= 0L || origBytes <= targetBytes)
        ) {
            outFile.delete()
            if (settings.stripMetadata && tryLosslessMp4Strip(ctx, stagedSource, outFile, probe.videoCodec == "hevc") && outFile.length() <= origBytes) {
                onProgress?.invoke(1f)
                return ProcessOutcome(
                    outputFile = outFile,
                    outputExtension = "mp4",
                    outputMime = "video/mp4",
                    originalBytes = origBytes,
                    outputBytes = outFile.length(),
                    originalWidth = dispW,
                    originalHeight = dispH,
                    outputWidth = dispW,
                    outputHeight = dispH,
                    formatSummary = "MP4 (Lossless Metadata Strip)",
                    skipped = (outFile.length() == origBytes)
                )
            }
            stagedSource.copyTo(outFile, overwrite = true)
            onProgress?.invoke(1f)
            return ProcessOutcome(
                outputFile = outFile,
                outputExtension = "mp4",
                outputMime = "video/mp4",
                originalBytes = origBytes,
                outputBytes = origBytes,
                originalWidth = dispW,
                originalHeight = dispH,
                outputWidth = dispW,
                outputHeight = dispH,
                formatSummary = "MP4 (Kept Compact Original)",
                skipped = true
            )
        }

        onProgress?.invoke(1f)
        return ProcessOutcome(
            outputFile = outFile,
            outputExtension = "mp4",
            outputMime = "video/mp4",
            originalBytes = origBytes,
            outputBytes = actualLen,
            originalWidth = dispW,
            originalHeight = dispH,
            outputWidth = plan.outWidth,
            outputHeight = plan.outHeight,
            formatSummary = "MP4 ($usedEncoderLabel, ${plan.outWidth}×${plan.outHeight})"
        )
    }

    private fun encodeWithFfmpeg(
        ctx: Context,
        source: File,
        outFile: File,
        wantHevc: Boolean,
        outW: Int,
        outH: Int,
        dispW: Int,
        dispH: Int,
        useTargetBitrate: Boolean,
        videoBps: Long,
        audioBps: Long,
        hasAudio: Boolean,
        settings: BatchSettings,
        durationSec: Double,
        onProgress: ((Float) -> Unit)?
    ): Boolean {
        val encoder = if (wantHevc) "libx265" else "libx264"
        val vf = if (outW != dispW || outH != dispH) {
            "scale=$outW:$outH:flags=lanczos"
        } else {
            "scale=trunc(iw/2)*2:trunc(ih/2)*2"
        }
        val args = mutableListOf(
            "-i", source.path,
            "-map", "0:v:0",
            "-map", "0:a:0?",
            "-vf", vf,
            "-pix_fmt", "yuv420p",
            "-c:v", encoder,
            "-preset", "veryfast"
        )
        if (useTargetBitrate) {
            val kbps = max(50L, videoBps / 1000L)
            val maxKbps = max(kbps + 20L, (kbps * 1.08).toLong())
            val bufKbps = max(kbps * 2L, 128L)
            args += listOf("-b:v", "${kbps}k", "-maxrate", "${maxKbps}k", "-bufsize", "${bufKbps}k")
        } else {
            val crf = if (wantHevc) {
                when (settings.qualityPreset) {
                    QualityPreset.VISUALLY_LOSSLESS -> 23
                    QualityPreset.BALANCED -> 26
                    QualityPreset.COMPACT -> 30
                }
            } else {
                when (settings.qualityPreset) {
                    QualityPreset.VISUALLY_LOSSLESS -> 20
                    QualityPreset.BALANCED -> 23
                    QualityPreset.COMPACT -> 27
                }
            }
            args += listOf("-crf", crf.toString())
        }
        if (wantHevc) args += listOf("-tag:v", "hvc1")
        if (hasAudio) {
            args += listOf("-c:a", "aac", "-b:a", "${max(32L, audioBps / 1000L)}k", "-ac", "2")
        } else {
            args += "-an"
        }
        if (settings.stripMetadata) args += listOf("-map_metadata", "-1")
        args += listOf("-movflags", "+faststart", outFile.path)

        val (code, _) = FfmpegBridge.run(ctx, args, durationSec, onProgress)
        return code == 0 && outFile.exists() && outFile.length() > 1024L
    }

    private fun tryLosslessMp4Strip(ctx: Context, source: File, outFile: File, isHevc: Boolean): Boolean {
        val args = mutableListOf(
            "-i", source.path,
            "-map", "0:v:0",
            "-map", "0:a:0?",
            "-c", "copy",
            "-map_metadata", "-1",
            "-movflags", "+faststart"
        )
        if (isHevc) args += listOf("-tag:v", "hvc1")
        args += outFile.path
        val (code, _) = FfmpegBridge.run(ctx, args)
        return code == 0 && outFile.exists() && outFile.length() > 0L
    }

    fun probeHybrid(ctx: Context, file: File): VideoProbe {
        val ff = FfmpegBridge.probe(ctx, file)
        if (ff.isValid && ff.durationSeconds > 0.0) return ff

        // Supplement with Android MediaMetadataRetriever if FFmpeg missed duration/rotation
        val mmr = MediaMetadataRetriever()
        return try {
            mmr.setDataSource(file.path)
            val durMs = mmr.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toLongOrNull() ?: 0L
            val w = mmr.extractMetadata(MediaMetadataRetriever.METADATA_KEY_VIDEO_WIDTH)?.toIntOrNull() ?: ff.width
            val h = mmr.extractMetadata(MediaMetadataRetriever.METADATA_KEY_VIDEO_HEIGHT)?.toIntOrNull() ?: ff.height
            val rot = mmr.extractMetadata(MediaMetadataRetriever.METADATA_KEY_VIDEO_ROTATION)?.toIntOrNull() ?: ff.rotationDegrees
            val hasAud = mmr.extractMetadata(MediaMetadataRetriever.METADATA_KEY_HAS_AUDIO) != null || ff.hasAudio
            ff.copy(
                durationSeconds = if (ff.durationSeconds > 0.0) ff.durationSeconds else durMs / 1000.0,
                width = if (ff.width > 0) ff.width else w,
                height = if (ff.height > 0) ff.height else h,
                rotationDegrees = rot,
                hasAudio = hasAud,
                isValid = (if (ff.width > 0) ff.width else w) > 0 && (if (ff.height > 0) ff.height else h) > 0
            )
        } catch (_: Throwable) {
            ff
        } finally {
            runCatching { mmr.release() }
        }
    }
}
