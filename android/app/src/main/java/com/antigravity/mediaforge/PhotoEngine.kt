package com.antigravity.mediaforge

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Matrix
import android.media.ExifInterface
import kotlinx.coroutines.ensureActive
import java.io.ByteArrayOutputStream
import java.io.File
import kotlin.coroutines.coroutineContext
import kotlin.math.max
import kotlin.math.roundToInt
import kotlin.math.sqrt

object PhotoEngine {

    private val PHOTO_EXTS = setOf(
        "jpg", "jpeg", "png", "webp", "bmp", "gif", "heic", "heif",
        "avif", "tif", "tiff", "ico", "jxl", "tga", "psd", "svg"
    )

    private val FFMPEG_FIRST_EXTS = setOf("tif", "tiff", "jxl", "tga", "psd", "svg")

    fun isPhotoExt(ext: String): Boolean = ext.lowercase() in PHOTO_EXTS

    suspend fun processPhoto(
        ctx: Context,
        stagedSource: File,
        originalName: String,
        targetBytes: Long,
        settings: BatchSettings,
        outTempDir: File
    ): ProcessOutcome {
        coroutineContext.ensureActive()

        val srcBytes = stagedSource.readBytes()
        val origSize = srcBytes.size.toLong()
        val srcExt = originalName.substringAfterLast('.', "").lowercase()
        val stem = originalName.substringBeforeLast('.', originalName)

        // Read EXIF orientation cleanly before decoding
        val exifOrientation = readExifOrientation(stagedSource)
        val needsRotation = exifOrientation > 1

        // Probe bounds first (zero pixel memory!)
        val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        val nativeBoundsOk = if (srcExt !in FFMPEG_FIRST_EXTS) {
            runCatching { BitmapFactory.decodeFile(stagedSource.path, bounds); bounds.outWidth > 0 && bounds.outHeight > 0 }
                .getOrDefault(false)
        } else false

        val probedW = if (nativeBoundsOk) {
            if (exifOrientation in setOf(5, 6, 7, 8)) bounds.outHeight else bounds.outWidth
        } else 0
        val probedH = if (nativeBoundsOk) {
            if (exifOrientation in setOf(5, 6, 7, 8)) bounds.outWidth else bounds.outHeight
        } else 0

        // Fast Zero-Inflation / Lossless Strip Path for already-JPG inputs (JPG can never have alpha!)
        val isAlreadyJpg = srcExt == "jpg" || srcExt == "jpeg"
        val fitsCapProbed = settings.maxPhotoDimensionPx <= 0 ||
            (probedW > 0 && max(probedW, probedH) <= settings.maxPhotoDimensionPx)
        val canSkipBySize = settings.skipIfAlreadyUnderTarget &&
            (settings.mode == CompressionMode.PER_FILE_MAX_SIZE || settings.mode == CompressionMode.TOTAL_BATCH_BUDGET) &&
            targetBytes > 0L && origSize <= targetBytes

        if (isAlreadyJpg && nativeBoundsOk && !needsRotation && fitsCapProbed && canSkipBySize) {
            val outBytes = if (settings.stripMetadata) PngQuantEncoder.stripJpegMetadataLossless(srcBytes) else srcBytes
            val outFile = File(outTempDir, "${stem}_${System.nanoTime()}.jpg")
            outFile.writeBytes(outBytes)
            val note = if (settings.stripMetadata && outBytes.size < srcBytes.size) {
                "JPG (Lossless EXIF strip)"
            } else {
                "JPG (Already optimal)"
            }
            return ProcessOutcome(
                outputFile = outFile,
                outputExtension = "jpg",
                outputMime = "image/jpeg",
                originalBytes = origSize,
                outputBytes = outBytes.size.toLong(),
                originalWidth = probedW,
                originalHeight = probedH,
                outputWidth = probedW,
                outputHeight = probedH,
                formatSummary = note,
                skipped = (outBytes.size == srcBytes.size)
            )
        }

        // Decode OOM-safely into ARGB_8888
        var decoded = decodeOomSafe(ctx, stagedSource, srcExt, exifOrientation, settings.maxPhotoDimensionPx, outTempDir)
            ?: throw IllegalStateException("Could not decode photo \"$originalName\"")

        try {
            val origW = if (probedW > 0) probedW else decoded.width
            val origH = if (probedH > 0) probedH else decoded.height

            // Enforce exact maxPhotoDimensionPx cap if still larger
            var didResize = false
            if (settings.maxPhotoDimensionPx > 0 && max(decoded.width, decoded.height) > settings.maxPhotoDimensionPx) {
                val scale = settings.maxPhotoDimensionPx.toDouble() / max(decoded.width, decoded.height)
                val nw = max(1, (decoded.width * scale).roundToInt())
                val nh = max(1, (decoded.height * scale).roundToInt())
                val scaled = Bitmap.createScaledBitmap(decoded, nw, nh, true)
                if (scaled !== decoded) {
                    decoded.recycle()
                    decoded = scaled
                }
                didResize = true
            }

            // Pixel-level alpha scan
            val w = decoded.width
            val h = decoded.height
            val pixels = IntArray(w * h)
            decoded.getPixels(pixels, 0, w, 0, 0, w, h)
            val minAlpha = PngQuantEncoder.scanMinAlpha(pixels)
            val alphaThreshold = if (settings.ignoreNearOpaqueNoise) 253 else 255
            val hasTransparency = minAlpha < alphaThreshold
            val targetExt = if (hasTransparency) "png" else "jpg"
            val targetMime = if (hasTransparency) "image/png" else "image/jpeg"

            val routingLabel = when {
                hasTransparency -> "PNG (Alpha)"
                minAlpha < 255 -> "JPG (Cleaned α≥253)"
                else -> "JPG (Opaque)"
            }

            // Skip / Lossless Metadata Strip for already-PNG transparent images under target
            val sourceMatchesTarget = if (hasTransparency) srcExt == "png" else isAlreadyJpg
            if (sourceMatchesTarget && !needsRotation && !didResize && canSkipBySize) {
                val outBytes = if (settings.stripMetadata) {
                    if (hasTransparency) PngQuantEncoder.stripPngMetadataLossless(srcBytes)
                    else PngQuantEncoder.stripJpegMetadataLossless(srcBytes)
                } else srcBytes
                val outFile = File(outTempDir, "${stem}_${System.nanoTime()}.$targetExt")
                outFile.writeBytes(outBytes)
                return ProcessOutcome(
                    outputFile = outFile,
                    outputExtension = targetExt,
                    outputMime = targetMime,
                    originalBytes = origSize,
                    outputBytes = outBytes.size.toLong(),
                    originalWidth = origW,
                    originalHeight = origH,
                    outputWidth = w,
                    outputHeight = h,
                    formatSummary = "$routingLabel (Skipped — Optimal)",
                    skipped = (outBytes.size == srcBytes.size)
                )
            }

            // Effective zero-inflation ceiling when targetBytes wasn't tighter
            val effectiveCap: Long = when {
                targetBytes > 0L -> minOf(targetBytes, origSize)
                settings.mode == CompressionMode.SMART_QUALITY && !didResize -> origSize
                else -> 0L
            }

            var outW = w
            var outH = h
            var detailNote: String
            var encodedBytes: ByteArray

            if (!hasTransparency) {
                val res = encodeJpegToTarget(decoded, effectiveCap, settings)
                encodedBytes = res.bytes
                outW = res.width
                outH = res.height
                detailNote = res.note

                // Strict zero-inflation safeguard for already-JPEG sources
                if (isAlreadyJpg && !needsRotation && !didResize && encodedBytes.size >= srcBytes.size &&
                    (targetBytes <= 0L || srcBytes.size <= targetBytes)
                ) {
                    encodedBytes = if (settings.stripMetadata) PngQuantEncoder.stripJpegMetadataLossless(srcBytes) else srcBytes
                    outW = origW
                    outH = origH
                    detailNote = if (settings.stripMetadata && encodedBytes.size < srcBytes.size) "Lossless EXIF strip" else "Kept compact original"
                }
            } else {
                val res = encodeTransparentPngToTarget(decoded, pixels, effectiveCap, settings)
                encodedBytes = res.bytes
                outW = res.width
                outH = res.height
                detailNote = res.note

                // Strict zero-inflation safeguard for already-PNG sources
                if (srcExt == "png" && !needsRotation && !didResize && encodedBytes.size >= srcBytes.size &&
                    (targetBytes <= 0L || srcBytes.size <= targetBytes)
                ) {
                    encodedBytes = if (settings.stripMetadata) PngQuantEncoder.stripPngMetadataLossless(srcBytes) else srcBytes
                    outW = origW
                    outH = origH
                    detailNote = if (settings.stripMetadata && encodedBytes.size < srcBytes.size) "Lossless PNG strip" else "Kept compact original"
                }
            }

            val outFile = File(outTempDir, "${stem}_${System.nanoTime()}.$targetExt")
            outFile.writeBytes(encodedBytes)

            return ProcessOutcome(
                outputFile = outFile,
                outputExtension = targetExt,
                outputMime = targetMime,
                originalBytes = origSize,
                outputBytes = encodedBytes.size.toLong(),
                originalWidth = origW,
                originalHeight = origH,
                outputWidth = outW,
                outputHeight = outH,
                formatSummary = "$routingLabel • $detailNote",
                skipped = false
            )
        } finally {
            if (!decoded.isRecycled) decoded.recycle()
        }
    }

    private data class EncodedImage(val bytes: ByteArray, val width: Int, val height: Int, val note: String)

    private suspend fun encodeJpegToTarget(
        srcBitmap: Bitmap,
        targetBytes: Long,
        settings: BatchSettings
    ): EncodedImage {
        val opaque = compositeOverWhite(srcBitmap)
        try {
            val w = opaque.width
            val h = opaque.height

            if (settings.mode == CompressionMode.SMART_QUALITY && targetBytes <= 0L) {
                val q = when (settings.qualityPreset) {
                    QualityPreset.VISUALLY_LOSSLESS -> 88
                    QualityPreset.BALANCED -> 80
                    QualityPreset.COMPACT -> 72
                }
                return EncodedImage(compressJpeg(opaque, q), w, h, "Q$q")
            }

            val startQ = when {
                settings.mode != CompressionMode.SMART_QUALITY -> 90
                settings.qualityPreset == QualityPreset.VISUALLY_LOSSLESS -> 88
                settings.qualityPreset == QualityPreset.BALANCED -> 80
                else -> 72
            }

            val initial = compressJpeg(opaque, startQ)
            if (targetBytes <= 0L || initial.size <= targetBytes) {
                return EncodedImage(initial, w, h, "Q$startQ")
            }

            // Binary search Q in [48..startQ-1]
            var lo = 48
            var hi = startQ - 1
            var best: ByteArray? = null
            var bestQ = 48
            while (lo <= hi) {
                coroutineContext.ensureActive()
                val mid = (lo + hi) / 2
                val cand = compressJpeg(opaque, mid)
                if (cand.size <= targetBytes) {
                    best = cand
                    bestQ = mid
                    lo = mid + 1
                } else {
                    hi = mid - 1
                }
            }
            if (best != null) {
                return EncodedImage(best, w, h, "Q$bestQ")
            }

            // Adaptive downscale loop keeping crisp visual quality instead of blocky Q10
            var curAtFloor = compressJpeg(opaque, 52)
            var curW = w
            var curH = h
            for (step in 0 until 6) {
                coroutineContext.ensureActive()
                var ratio = sqrt(targetBytes.toDouble() / max(1, curAtFloor.size)) * 0.94
                ratio = ratio.coerceIn(0.25, 0.90)
                var nextW = max(64, (curW * ratio).roundToInt())
                var nextH = max(64, (curH * ratio).roundToInt())
                if (nextW == curW && nextH == curH) {
                    nextW = max(32, curW * 3 / 4)
                    nextH = max(32, curH * 3 / 4)
                }
                val scaled = Bitmap.createScaledBitmap(opaque, nextW, nextH, true)
                try {
                    var sLo = 52
                    var sHi = 86
                    var sBest: ByteArray? = null
                    var sBestQ = 52
                    while (sLo <= sHi) {
                        val sMid = (sLo + sHi) / 2
                        val sCand = compressJpeg(scaled, sMid)
                        if (sCand.size <= targetBytes) {
                            sBest = sCand
                            sBestQ = sMid
                            sLo = sMid + 1
                        } else {
                            sHi = sMid - 1
                        }
                    }
                    if (sBest != null) {
                        return EncodedImage(sBest, nextW, nextH, "Q$sBestQ (${nextW}×${nextH})")
                    }
                    curAtFloor = compressJpeg(scaled, 52)
                    curW = nextW
                    curH = nextH
                    if (curW <= 64 && curH <= 64) {
                        return EncodedImage(compressJpeg(scaled, 32), curW, curH, "Q32 (${curW}×${curH})")
                    }
                } finally {
                    if (scaled !== opaque) scaled.recycle()
                }
            }

            val finalScaled = Bitmap.createScaledBitmap(opaque, curW, curH, true)
            try {
                for (q in 44 downTo 20 step 8) {
                    val c = compressJpeg(finalScaled, q)
                    if (c.size <= targetBytes || q <= 20) {
                        return EncodedImage(c, curW, curH, "Q$q (${curW}×${curH})")
                    }
                }
            } finally {
                if (finalScaled !== opaque) finalScaled.recycle()
            }
            return EncodedImage(compressJpeg(opaque, 48), w, h, "Q48")
        } finally {
            if (opaque !== srcBitmap && !opaque.isRecycled) opaque.recycle()
        }
    }

    private suspend fun encodeTransparentPngToTarget(
        srcBitmap: Bitmap,
        pixels: IntArray,
        targetBytes: Long,
        settings: BatchSettings
    ): EncodedImage {
        val w = srcBitmap.width
        val h = srcBitmap.height
        val lossless = compressLosslessPng(srcBitmap)

        if (settings.mode == CompressionMode.SMART_QUALITY && targetBytes <= 0L) {
            val cols = when (settings.qualityPreset) {
                QualityPreset.VISUALLY_LOSSLESS -> 256
                QualityPreset.BALANCED -> 256
                QualityPreset.COMPACT -> 128
            }
            val q = PngQuantEncoder.encodeQuantizedRgbaPng(w, h, pixels, cols, true)
            val useQuant = if (settings.qualityPreset == QualityPreset.VISUALLY_LOSSLESS) {
                q.size < lossless.size * 0.72
            } else q.size < lossless.size
            return if (useQuant) EncodedImage(q, w, h, "8-bit Alpha (${cols}c)")
            else EncodedImage(lossless, w, h, "32-bit Lossless")
        }

        if (targetBytes > 0L && lossless.size <= targetBytes) {
            return EncodedImage(lossless, w, h, "32-bit Lossless")
        }

        val colorSteps = intArrayOf(256, 128, 64, 32)
        var smallest = lossless
        var smallestCols = 0
        for (cols in colorSteps) {
            coroutineContext.ensureActive()
            val cand = PngQuantEncoder.encodeQuantizedRgbaPng(w, h, pixels, cols, cols >= 64)
            if (cand.size < smallest.size) {
                smallest = cand
                smallestCols = cols
            }
            if (targetBytes > 0L && cand.size <= targetBytes) {
                return EncodedImage(cand, w, h, "8-bit Alpha (${cols}c)")
            }
        }
        if (targetBytes <= 0L) {
            return EncodedImage(smallest, w, h, if (smallestCols > 0) "8-bit Alpha (${smallestCols}c)" else "32-bit Lossless")
        }

        // Progressive premultiplied-alpha downscale + 8-bit alpha quantization
        var curW = w
        var curH = h
        var curBest = smallest
        for (step in 0 until 6) {
            coroutineContext.ensureActive()
            var ratio = sqrt(targetBytes.toDouble() / max(1, curBest.size)) * 0.92
            ratio = ratio.coerceIn(0.28, 0.88)
            var nextW = max(48, (curW * ratio).roundToInt())
            var nextH = max(48, (curH * ratio).roundToInt())
            if (nextW == curW && nextH == curH) {
                nextW = max(32, curW * 3 / 4)
                nextH = max(32, curH * 3 / 4)
            }
            val scaledPixels = PngQuantEncoder.resizeArgbPremultiplied(w, h, pixels, nextW, nextH)
            var stepBest: ByteArray? = null
            for (cols in colorSteps) {
                val cand = PngQuantEncoder.encodeQuantizedRgbaPng(nextW, nextH, scaledPixels, cols, cols >= 64)
                if (stepBest == null || cand.size < stepBest.size) stepBest = cand
                if (cand.size <= targetBytes) {
                    return EncodedImage(cand, nextW, nextH, "8-bit Alpha (${cols}c, ${nextW}×${nextH})")
                }
            }
            curBest = stepBest ?: curBest
            curW = nextW
            curH = nextH
            if (curW <= 48 && curH <= 48) {
                return EncodedImage(curBest, curW, curH, "8-bit Alpha (32c, ${curW}×${curH})")
            }
        }
        return EncodedImage(curBest, curW, curH, "8-bit Alpha (${curW}×${curH})")
    }

    private fun decodeOomSafe(
        ctx: Context,
        file: File,
        ext: String,
        exifOrientation: Int,
        maxPhotoDimPx: Int,
        tempDir: File
    ): Bitmap? {
        if (ext !in FFMPEG_FIRST_EXTS) {
            val nativeBmp = runCatching { decodeNativeBitmap(file, exifOrientation, maxPhotoDimPx) }.getOrNull()
            if (nativeBmp != null) return nativeBmp
        }
        // Fallback via bundled offline FFmpeg -> lossless RGBA PNG
        val tmpPng = File(tempDir, "ffdec_${System.nanoTime()}.png")
        return try {
            FfmpegBridge.decodeImageToPng(ctx, file, tmpPng)
            decodeNativeBitmap(tmpPng, ExifInterface.ORIENTATION_NORMAL, maxPhotoDimPx)
        } finally {
            tmpPng.delete()
        }
    }

    private fun decodeNativeBitmap(file: File, exifOrientation: Int, maxPhotoDimPx: Int): Bitmap? {
        val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeFile(file.path, bounds)
        if (bounds.outWidth <= 0 || bounds.outHeight <= 0) return null

        var sampleSize = 1
        val maxEdge = max(bounds.outWidth, bounds.outHeight)
        val capTarget = if (maxPhotoDimPx > 0) maxPhotoDimPx else 4600
        while (maxEdge / (sampleSize * 2) >= capTarget) {
            sampleSize *= 2
        }
        // Additional mobile heap guard (>22MP raw -> subsample to avoid OOM on 3-4GB RAM phones)
        while ((bounds.outWidth.toLong() / sampleSize) * (bounds.outHeight.toLong() / sampleSize) > 22_000_000L) {
            sampleSize *= 2
        }

        val opts = BitmapFactory.Options().apply {
            inSampleSize = sampleSize
            inPreferredConfig = Bitmap.Config.ARGB_8888
            inMutable = false
        }
        val raw = BitmapFactory.decodeFile(file.path, opts) ?: return null
        val argb = if (raw.config != Bitmap.Config.ARGB_8888) {
            raw.copy(Bitmap.Config.ARGB_8888, false).also { raw.recycle() }
        } else raw

        return applyExifOrientation(argb, exifOrientation)
    }

    private fun readExifOrientation(file: File): Int {
        return runCatching {
            ExifInterface(file.path).getAttributeInt(ExifInterface.TAG_ORIENTATION, ExifInterface.ORIENTATION_NORMAL)
        }.getOrDefault(ExifInterface.ORIENTATION_NORMAL)
    }

    private fun applyExifOrientation(src: Bitmap, orientation: Int): Bitmap {
        val m = Matrix()
        when (orientation) {
            ExifInterface.ORIENTATION_FLIP_HORIZONTAL -> m.setScale(-1f, 1f)
            ExifInterface.ORIENTATION_ROTATE_180 -> m.setRotate(180f)
            ExifInterface.ORIENTATION_FLIP_VERTICAL -> { m.setRotate(180f); m.postScale(-1f, 1f) }
            ExifInterface.ORIENTATION_TRANSPOSE -> { m.setRotate(90f); m.postScale(-1f, 1f) }
            ExifInterface.ORIENTATION_ROTATE_90 -> m.setRotate(90f)
            ExifInterface.ORIENTATION_TRANSVERSE -> { m.setRotate(-90f); m.postScale(-1f, 1f) }
            ExifInterface.ORIENTATION_ROTATE_270 -> m.setRotate(270f)
            else -> return src
        }
        val rotated = Bitmap.createBitmap(src, 0, 0, src.width, src.height, m, true)
        if (rotated !== src) src.recycle()
        return rotated
    }

    private fun compositeOverWhite(src: Bitmap): Bitmap {
        val rgb = Bitmap.createBitmap(src.width, src.height, Bitmap.Config.ARGB_8888)
        val c = Canvas(rgb)
        c.drawColor(Color.WHITE)
        c.drawBitmap(src, 0f, 0f, null)
        return rgb
    }

    private fun compressJpeg(bmp: Bitmap, quality: Int): ByteArray {
        val bos = ByteArrayOutputStream(65536)
        bmp.compress(Bitmap.CompressFormat.JPEG, quality.coerceIn(10, 100), bos)
        return bos.toByteArray()
    }

    private fun compressLosslessPng(bmp: Bitmap): ByteArray {
        val bos = ByteArrayOutputStream(65536)
        bmp.compress(Bitmap.CompressFormat.PNG, 100, bos)
        return bos.toByteArray()
    }
}
