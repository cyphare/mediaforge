package com.antigravity.mediaforge

import java.util.Locale
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt
import kotlin.math.sqrt

enum class MediaKind { PHOTO, VIDEO }

enum class CompressionMode(val label: String) {
    PERCENTAGE("Target Percentage (%)"),
    PER_FILE_MAX_SIZE("Per-File Max Size"),
    TOTAL_BATCH_BUDGET("Total Batch Budget"),
    SMART_QUALITY("Smart Visual Quality")
}

enum class QualityPreset(val label: String) {
    VISUALLY_LOSSLESS("Visually Lossless (JPG Q88 / CRF 20)"),
    BALANCED("Balanced (JPG Q80 / CRF 23)"),
    COMPACT("Compact (JPG Q72 / CRF 27)")
}

enum class AndroidOutputMode(val label: String) {
    GALLERY_MEDIASTORE("Gallery (Pictures & Movies/MediaForge)"),
    DOWNLOADS_FOLDER("Downloads (Download/MediaForge)"),
    CUSTOM_TREE_FOLDER("Custom Output Folder (Mirror Subfolders)")
}

enum class ItemStatus { QUEUED, PROCESSING, DONE, SKIPPED, FAILED, CANCELLED }

data class BatchSettings(
    val processPhotos: Boolean = true,
    val ignoreNearOpaqueNoise: Boolean = true,
    val processVideos: Boolean = true,
    val useHevc: Boolean = false,
    val preferHardwareGpu: Boolean = true,
    val allowLosslessRemux: Boolean = true,

    val mode: CompressionMode = CompressionMode.PERCENTAGE,
    val targetPercentage: Int = 50,
    val photoMaxBytes: Long = 500L * 1024L,
    val videoMaxBytes: Long = 25L * 1024L * 1024L,
    val totalBatchBudgetBytes: Long = 500L * 1024L * 1024L,
    val qualityPreset: QualityPreset = QualityPreset.BALANCED,
    val skipIfAlreadyUnderTarget: Boolean = true,

    val maxPhotoDimensionPx: Int = 0,
    val maxVideoHeightPx: Int = 0,

    val preserveTimestamps: Boolean = true,
    val stripMetadata: Boolean = true,
    val enableCrashSafeResume: Boolean = true,

    val outputMode: AndroidOutputMode = AndroidOutputMode.GALLERY_MEDIASTORE,
    val customTreeUriString: String = "",
    val customTreeLabel: String = ""
)

data class MediaQueueItem(
    val id: String,
    val uriString: String,
    val displayName: String,
    val relativePath: String,
    val kind: MediaKind,
    val originalBytes: Long,
    val lastModifiedMs: Long,
    val status: ItemStatus = ItemStatus.QUEUED,
    val statusText: String = "Queued",
    val progress: Float = 0f,
    val outputUriString: String? = null,
    val outputMime: String? = null,
    val outputBytes: Long = 0L,
    val outputSummary: String = "",
    val errorMessage: String? = null
) {
    val displayLocation: String
        get() = if (relativePath.isBlank()) displayName else "$relativePath/$displayName"
}

data class ProcessOutcome(
    val outputFile: java.io.File,
    val outputExtension: String,
    val outputMime: String,
    val originalBytes: Long,
    val outputBytes: Long,
    val originalWidth: Int,
    val originalHeight: Int,
    val outputWidth: Int,
    val outputHeight: Int,
    val formatSummary: String,
    val skipped: Boolean = false,
    val usedLosslessRemux: Boolean = false
)

data class SamplePreviewData(
    val sourceItem: MediaQueueItem,
    val outcome: ProcessOutcome,
    val beforeVisualPath: String,
    val afterVisualPath: String,
    val outputSamplePath: String,
    val elapsedSeconds: Double,
    val totalBatchCount: Int,
    val totalBatchOriginalBytes: Long,
    val projectedBatchOutputBytes: Long,
    val projectedBatchSeconds: Double
)

data class BatchUiState(
    val items: List<MediaQueueItem> = emptyList(),
    val settings: BatchSettings = BatchSettings(),
    val engineBadge: String = "Probing GPU MediaCodec + FFmpeg...",
    val hasHardwareGpu: Boolean = false,
    val isScanning: Boolean = false,
    val isRunning: Boolean = false,
    val isPaused: Boolean = false,
    val isPreviewLoading: Boolean = false,
    val processedCount: Int = 0,
    val totalActiveCount: Int = 0,
    val totalOriginalBytes: Long = 0L,
    val totalOutputBytes: Long = 0L,
    val statusBanner: String = "Add photos, videos, or a folder tree to begin.",
    val previewData: SamplePreviewData? = null,
    val snackbarMessage: String? = null
)

data class VideoEncodePlan(
    val outWidth: Int,
    val outHeight: Int,
    val useTargetBitrate: Boolean,
    val videoBps: Long,
    val audioBps: Long
)

class RollingBudgetTracker(totalOriginalBytes: Long, totalBudgetBytes: Long) {
    private var remainingOrig = max(1L, totalOriginalBytes)
    private var remainingBudget = max(4096L, (totalBudgetBytes * 0.97).toLong())

    @Synchronized
    fun claimBudget(itemOrigBytes: Long): Long {
        if (remainingOrig <= 0L) return max(4096L, remainingBudget)
        val share = (itemOrigBytes.toDouble() / remainingOrig.toDouble()).coerceIn(0.0, 1.0)
        val alloc = max(4096L, (remainingBudget * share).toLong())
        remainingOrig = max(0L, remainingOrig - itemOrigBytes)
        remainingBudget = max(4096L, remainingBudget - alloc)
        return alloc
    }

    @Synchronized
    fun reconcileActual(claimedBudget: Long, actualOutputBytes: Long) {
        val slack = claimedBudget - actualOutputBytes
        remainingBudget = max(4096L, remainingBudget + slack)
    }
}

object MediaMath {
    fun formatBytes(bytes: Long): String {
        val b = max(0L, bytes)
        return when {
            b < 1024L -> "$b B"
            b < 1024L * 1024L -> String.format(Locale.US, "%.1f KB", b / 1024.0)
            b < 1024L * 1024L * 1024L -> String.format(Locale.US, "%.2f MB", b / (1024.0 * 1024.0))
            else -> String.format(Locale.US, "%.2f GB", b / (1024.0 * 1024.0 * 1024.0))
        }
    }

    fun formatSavingsPercent(origBytes: Long, outBytes: Long): String {
        if (origBytes <= 0L) return "—"
        val deltaPct = ((outBytes - origBytes).toDouble() / origBytes.toDouble()) * 100.0
        return when {
            deltaPct <= -0.1 -> String.format(Locale.US, "%.1f%%", deltaPct)
            deltaPct >= 0.5 -> String.format(Locale.US, "+%.1f%%", deltaPct)
            else -> "0.0%"
        }
    }

    fun formatDuration(sec: Double): String {
        if (sec < 1.0) return "<1s"
        if (sec < 60.0) return String.format(Locale.US, "%.0fs", sec)
        val m = (sec / 60.0).toInt()
        val s = (sec % 60.0).toInt()
        return if (m < 60) "${m}m ${s}s" else "${m / 60}h ${m % 60}m"
    }

    fun computeItemTargetBytes(item: MediaQueueItem, settings: BatchSettings, totalBatchOrigBytes: Long): Long {
        return when (settings.mode) {
            CompressionMode.SMART_QUALITY -> 0L
            CompressionMode.PERCENTAGE -> {
                val pct = settings.targetPercentage.coerceIn(5, 98)
                max(4096L, (item.originalBytes * (pct / 100.0)).toLong())
            }
            CompressionMode.PER_FILE_MAX_SIZE -> {
                if (item.kind == MediaKind.PHOTO) max(4096L, settings.photoMaxBytes)
                else max(32768L, settings.videoMaxBytes)
            }
            CompressionMode.TOTAL_BATCH_BUDGET -> {
                if (totalBatchOrigBytes <= 0L) item.originalBytes
                else {
                    val share = item.originalBytes.toDouble() / totalBatchOrigBytes.toDouble()
                    max(4096L, (settings.totalBatchBudgetBytes * 0.97 * share).toLong())
                }
            }
        }
    }

    fun describeTarget(item: MediaQueueItem, settings: BatchSettings, totalBatchOrigBytes: Long): String {
        return when (settings.mode) {
            CompressionMode.SMART_QUALITY -> when (settings.qualityPreset) {
                QualityPreset.VISUALLY_LOSSLESS -> "Quality: High"
                QualityPreset.BALANCED -> "Quality: Balanced"
                QualityPreset.COMPACT -> "Quality: Compact"
            }
            CompressionMode.PERCENTAGE -> {
                val tb = computeItemTargetBytes(item, settings, totalBatchOrigBytes)
                "${settings.targetPercentage}% (~${formatBytes(tb)})"
            }
            CompressionMode.PER_FILE_MAX_SIZE -> {
                val cap = if (item.kind == MediaKind.PHOTO) settings.photoMaxBytes else settings.videoMaxBytes
                "≤ ${formatBytes(cap)}"
            }
            CompressionMode.TOTAL_BATCH_BUDGET -> {
                val tb = computeItemTargetBytes(item, settings, totalBatchOrigBytes)
                "Budget ~${formatBytes(tb)}"
            }
        }
    }

    fun makeEven(v: Int): Int {
        val e = (v / 2) * 2
        return max(2, e)
    }

    fun fitsVideoResolutionCap(width: Int, height: Int, maxShortEdge: Int): Boolean {
        if (maxShortEdge <= 0) return true
        val shortEdge = min(width, height)
        val longEdge = max(width, height)
        val maxLongEdge = (maxShortEdge * 16.0 / 9.0).roundToInt() + 16
        return shortEdge <= maxShortEdge && longEdge <= maxLongEdge
    }

    fun computeCappedVideoDims(width: Int, height: Int, maxShortEdge: Int): Pair<Int, Int> {
        if (maxShortEdge <= 0) return makeEven(width) to makeEven(height)
        val shortEdge = min(width, height)
        val longEdge = max(width, height)
        val maxLongEdge = (maxShortEdge * 16.0 / 9.0).roundToInt()

        val scaleShort = if (shortEdge > maxShortEdge) maxShortEdge.toDouble() / shortEdge else 1.0
        val scaleLong = if (longEdge > maxLongEdge) maxLongEdge.toDouble() / longEdge else 1.0
        val scale = min(scaleShort, scaleLong)
        return if (scale < 0.999) {
            makeEven(max(2, (width * scale).roundToInt())) to makeEven(max(2, (height * scale).roundToInt()))
        } else {
            makeEven(width) to makeEven(height)
        }
    }

    fun computeVideoEncodePlan(
        dispW: Int,
        dispH: Int,
        fps: Double,
        durationSec: Double,
        origBytes: Long,
        origCodec: String,
        hasAudio: Boolean,
        targetBytes: Long,
        settings: BatchSettings
    ): VideoEncodePlan {
        var (outW, outH) = computeCappedVideoDims(dispW, dispH, settings.maxVideoHeightPx)
        val safeFps = fps.coerceIn(15.0, 60.0)
        val wantHevc = settings.useHevc

        val useTargetBitrate = settings.mode != CompressionMode.SMART_QUALITY && targetBytes > 0L && durationSec > 0.1
        if (!useTargetBitrate) {
            val defaultBps = (outW.toDouble() * outH.toDouble() * safeFps * (
                when (settings.qualityPreset) {
                    QualityPreset.VISUALLY_LOSSLESS -> if (wantHevc) 0.085 else 0.13
                    QualityPreset.BALANCED -> if (wantHevc) 0.055 else 0.085
                    QualityPreset.COMPACT -> if (wantHevc) 0.035 else 0.055
                }
            )).toLong().coerceIn(350_000L, 14_000_000L)
            val audioBps = if (hasAudio) 128_000L else 0L
            return VideoEncodePlan(outW, outH, false, defaultBps, audioBps)
        }

        val dur = max(0.25, durationSec)
        val totalBps = ((targetBytes * 8.0 * 0.93) / dur).toLong()
        val audioBps = when {
            !hasAudio -> 0L
            totalBps >= 1_200_000L -> 160_000L
            totalBps >= 650_000L -> 128_000L
            totalBps >= 340_000L -> 96_000L
            totalBps >= 180_000L -> 64_000L
            else -> max(32_000L, totalBps / 4L)
        }
        var videoBps = max(60_000L, totalBps - audioBps)

        // Anti-inflation perceptual ceiling
        val perceptualCeiling = max(800_000L, (outW.toDouble() * outH.toDouble() * safeFps * (if (wantHevc) 0.095 else 0.145)).toLong())
        if (videoBps > perceptualCeiling) videoBps = perceptualCeiling

        val modernCompressed = origCodec in setOf("h264", "hevc", "vp9", "av1")
        if (modernCompressed) {
            val origTotalBps = ((origBytes * 8.0) / dur).toLong()
            val maxAllowedBps = max(80_000L, (origTotalBps * 0.95).toLong() - audioBps)
            if (videoBps > maxAllowedBps && origBytes <= targetBytes) {
                videoBps = maxAllowedBps
            }
        }

        // Content-adaptive BPP scaling so tight bitrates stay sharp instead of blocky
        val bpp = videoBps.toDouble() / (outW.toDouble() * outH.toDouble() * safeFps)
        val minBpp = if (wantHevc) 0.026 else 0.040
        if (bpp < minBpp && max(outW, outH) > 320) {
            val scaleFactor = sqrt(bpp / minBpp)
            val sw = makeEven(max(160, (outW * scaleFactor).roundToInt()))
            val sh = makeEven(max(160, (outH * scaleFactor).roundToInt()))
            if (max(sw, sh) >= 320) {
                outW = sw
                outH = sh
            }
        }

        return VideoEncodePlan(outW, outH, true, videoBps, audioBps)
    }
}
