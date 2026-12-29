package com.antigravity.mediaforge

import java.io.ByteArrayOutputStream
import java.io.OutputStream
import java.util.zip.CRC32
import java.util.zip.Deflater
import java.util.zip.DeflaterOutputStream
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sqrt

/**
 * Pure-Kotlin 8-bit Alpha RGBA Indexed PNG Quantizer (PLTE + full 8-bit tRNS),
 * premultiplied-alpha resizer, and lossless JPEG/PNG metadata strippers.
 * Zero Android framework dependencies so every algorithm is verified via JVM unit tests.
 */
object PngQuantEncoder {

    private data class RgbaColor(val r: Int, val g: Int, val b: Int, val a: Int)

    private class ColorBox(val samples: MutableList<RgbaColor>) {
        var minR = 255; var maxR = 0
        var minG = 255; var maxG = 0
        var minB = 255; var maxB = 0
        var minA = 255; var maxA = 0

        init {
            for (c in samples) {
                if (c.r < minR) minR = c.r
                if (c.r > maxR) maxR = c.r
                if (c.g < minG) minG = c.g
                if (c.g > maxG) maxG = c.g
                if (c.b < minB) minB = c.b
                if (c.b > maxB) maxB = c.b
                if (c.a < minA) minA = c.a
                if (c.a > maxA) maxA = c.a
            }
        }

        fun weightedSpreadScore(): Int {
            if (samples.size <= 1) return 0
            val dr = maxR - minR
            val dg = maxG - minG
            val db = maxB - minB
            val da = ((maxA - minA) * 1.6).toInt()
            val maxRange = max(max(dr, dg), max(db, da))
            if (maxRange <= 0) return 0
            return maxRange * sqrt(samples.size.toDouble()).toInt()
        }

        fun dominantChannel(): Int {
            val dr = maxR - minR
            val dg = maxG - minG
            val db = maxB - minB
            val da = ((maxA - minA) * 1.6).toInt()
            return when {
                da >= dr && da >= dg && da >= db -> 3
                dg >= dr && dg >= db -> 1
                dr >= db -> 0
                else -> 2
            }
        }

        fun centroid(): RgbaColor {
            if (samples.isEmpty()) return RgbaColor(0, 0, 0, 0)
            var sumR = 0L; var sumG = 0L; var sumB = 0L; var sumA = 0L
            var weightRgb = 0L
            for (c in samples) {
                val w = (c.a + 1).toLong()
                sumR += c.r * w
                sumG += c.g * w
                sumB += c.b * w
                weightRgb += w
                sumA += c.a
            }
            val r = ((sumR + weightRgb / 2) / weightRgb).toInt().coerceIn(0, 255)
            val g = ((sumG + weightRgb / 2) / weightRgb).toInt().coerceIn(0, 255)
            val b = ((sumB + weightRgb / 2) / weightRgb).toInt().coerceIn(0, 255)
            val a = ((sumA + samples.size / 2) / samples.size).toInt().coerceIn(0, 255)
            return RgbaColor(r, g, b, a)
        }
    }

    fun scanMinAlpha(argbPixels: IntArray): Int {
        var minA = 255
        for (px in argbPixels) {
            val a = (px ushr 24) and 0xFF
            if (a < minA) {
                minA = a
                if (minA == 0) return 0
            }
        }
        return minA
    }

    fun encodeQuantizedRgbaPng(
        width: Int,
        height: Int,
        argbPixels: IntArray,
        maxColors: Int = 256,
        applyDither: Boolean = true
    ): ByteArray {
        val clampedColors = maxColors.coerceIn(2, 256)
        val pixelCount = width * height
        require(argbPixels.size >= pixelCount) { "Pixel buffer smaller than width*height" }

        var hasZeroAlpha = false
        val uniqueMap = HashMap<Int, Int>(min(clampedColors + 16, 512))
        var exceededUnique = false

        for (i in 0 until pixelCount) {
            val px = argbPixels[i]
            val a = (px ushr 24) and 0xFF
            val normPx = if (a == 0) {
                hasZeroAlpha = true
                0
            } else px
            if (!exceededUnique) {
                if (!uniqueMap.containsKey(normPx)) {
                    uniqueMap[normPx] = uniqueMap.size
                    if (uniqueMap.size > clampedColors) {
                        exceededUnique = true
                    }
                }
            }
        }

        val palette: Array<RgbaColor>
        val indices = ByteArray(pixelCount)

        if (!exceededUnique && uniqueMap.isNotEmpty()) {
            palette = Array(uniqueMap.size) { RgbaColor(0, 0, 0, 255) }
            for ((k, idx) in uniqueMap) {
                palette[idx] = RgbaColor(
                    (k ushr 16) and 0xFF,
                    (k ushr 8) and 0xFF,
                    k and 0xFF,
                    (k ushr 24) and 0xFF
                )
            }
            for (i in 0 until pixelCount) {
                val px = argbPixels[i]
                val normPx = if (((px ushr 24) and 0xFF) == 0) 0 else px
                indices[i] = (uniqueMap[normPx] ?: 0).toByte()
            }
        } else {
            val step = max(1, pixelCount / 65536)
            val samples = ArrayList<RgbaColor>(min(pixelCount, 70000))
            var i = 0
            while (i < pixelCount) {
                val px = argbPixels[i]
                val a = (px ushr 24) and 0xFF
                if (a == 0) {
                    hasZeroAlpha = true
                } else {
                    samples.add(RgbaColor((px ushr 16) and 0xFF, (px ushr 8) and 0xFF, px and 0xFF, a))
                }
                i += step
            }
            if (samples.size < 256 && step > 1) {
                samples.clear()
                for (j in 0 until pixelCount) {
                    val px = argbPixels[j]
                    val a = (px ushr 24) and 0xFF
                    if (a == 0) continue
                    samples.add(RgbaColor((px ushr 16) and 0xFF, (px ushr 8) and 0xFF, px and 0xFF, a))
                    if (samples.size >= 65536) break
                }
            }

            val palList = ArrayList<RgbaColor>(clampedColors)
            if (hasZeroAlpha) palList.add(RgbaColor(0, 0, 0, 0))
            val remainingSlots = clampedColors - palList.size

            if (samples.isNotEmpty() && remainingSlots > 0) {
                val boxes = ArrayList<ColorBox>(remainingSlots)
                boxes.add(ColorBox(samples))

                while (boxes.size < remainingSlots) {
                    var bestIdx = -1
                    var bestScore = 0
                    for (bIdx in boxes.indices) {
                        val sc = boxes[bIdx].weightedSpreadScore()
                        if (sc > bestScore) {
                            bestScore = sc
                            bestIdx = bIdx
                        }
                    }
                    if (bestIdx < 0 || bestScore <= 0) break

                    val target = boxes[bestIdx]
                    val ch = target.dominantChannel()
                    target.samples.sortWith { x, y ->
                        when (ch) {
                            0 -> x.r.compareTo(y.r)
                            1 -> x.g.compareTo(y.g)
                            2 -> x.b.compareTo(y.b)
                            else -> x.a.compareTo(y.a)
                        }
                    }
                    val mid = target.samples.size / 2
                    if (mid <= 0 || mid >= target.samples.size) break
                    val left = ArrayList(target.samples.subList(0, mid))
                    val right = ArrayList(target.samples.subList(mid, target.samples.size))
                    boxes[bestIdx] = ColorBox(left)
                    boxes.add(ColorBox(right))
                }

                for (box in boxes) {
                    palList.add(box.centroid())
                }
            } else if (palList.isEmpty()) {
                palList.add(RgbaColor(0, 0, 0, 255))
            }

            palette = palList.toTypedArray()
            mapPixelsToPalette(argbPixels, width, height, palette, hasZeroAlpha, applyDither, indices)
        }

        val out = ByteArrayOutputStream(max(1024, pixelCount / 3))
        writeIndexedPng(out, indices, width, height, palette)
        return out.toByteArray()
    }

    private fun mapPixelsToPalette(
        argb: IntArray,
        width: Int,
        height: Int,
        palette: Array<RgbaColor>,
        hasZeroAlpha: Boolean,
        applyDither: Boolean,
        indices: ByteArray
    ) {
        val palLen = palette.size
        val startIdx = if (hasZeroAlpha) 1 else 0
        val cache = ByteArray(1 shl 19)

        if (!applyDither) {
            for (i in 0 until width * height) {
                val px = argb[i]
                val a = (px ushr 24) and 0xFF
                if (a == 0 && hasZeroAlpha) {
                    indices[i] = 0
                } else {
                    indices[i] = findNearestCached(
                        (px ushr 16) and 0xFF, (px ushr 8) and 0xFF, px and 0xFF, a,
                        palette, startIdx, palLen, cache
                    )
                }
            }
            return
        }

        var errCurr = FloatArray((width + 2) * 4)
        var errNext = FloatArray((width + 2) * 4)

        for (y in 0 until height) {
            errNext.fill(0f)
            val rowBase = y * width
            for (x in 0 until width) {
                val idx = rowBase + x
                val px = argb[idx]
                val origA = (px ushr 24) and 0xFF
                if (origA == 0 && hasZeroAlpha) {
                    indices[idx] = 0
                    continue
                }
                val origR = (px ushr 16) and 0xFF
                val origG = (px ushr 8) and 0xFF
                val origB = px and 0xFF

                val eOff = (x + 1) * 4
                val r = (origR + errCurr[eOff]).toInt().coerceIn(0, 255)
                val g = (origG + errCurr[eOff + 1]).toInt().coerceIn(0, 255)
                val b = (origB + errCurr[eOff + 2]).toInt().coerceIn(0, 255)
                val a = if (origA == 255) 255 else (origA + errCurr[eOff + 3]).toInt().coerceIn(0, 255)

                val palIdx = findNearestCached(r, g, b, a, palette, startIdx, palLen, cache)
                indices[idx] = palIdx

                val chosen = palette[palIdx.toInt() and 0xFF]
                val dr = (r - chosen.r) * 0.72f
                val dg = (g - chosen.g) * 0.72f
                val db = (b - chosen.b) * 0.72f
                val da = if (origA == 255) 0f else (a - chosen.a) * 0.65f

                val rightOff = (x + 2) * 4
                errCurr[rightOff] += dr * 0.50f
                errCurr[rightOff + 1] += dg * 0.50f
                errCurr[rightOff + 2] += db * 0.50f
                errCurr[rightOff + 3] += da * 0.50f

                val dlOff = x * 4
                errNext[dlOff] += dr * 0.25f
                errNext[dlOff + 1] += dg * 0.25f
                errNext[dlOff + 2] += db * 0.25f
                errNext[dlOff + 3] += da * 0.25f

                val dOff = (x + 1) * 4
                errNext[dOff] += dr * 0.25f
                errNext[dOff + 1] += dg * 0.25f
                errNext[dOff + 2] += db * 0.25f
                errNext[dOff + 3] += da * 0.25f
            }
            val tmp = errCurr
            errCurr = errNext
            errNext = tmp
        }
    }

    private fun findNearestCached(
        r: Int, g: Int, b: Int, a: Int,
        palette: Array<RgbaColor>, startIdx: Int, palLen: Int, cache: ByteArray
    ): Byte {
        val key = ((r ushr 3) shl 14) or ((g ushr 3) shl 9) or ((b ushr 3) shl 4) or (a ushr 4)
        val cached = cache[key].toInt() and 0xFF
        if (cached != 0) return (cached - 1).toByte()

        var bestIdx = if (startIdx < palLen) startIdx else 0
        var bestDist = Long.MAX_VALUE
        for (i in startIdx until palLen) {
            val p = palette[i]
            val dr = r - p.r
            val dg = g - p.g
            val db = b - p.b
            val da = a - p.a
            val dist = dr.toLong() * dr * 2L + dg.toLong() * dg * 4L + db.toLong() * db * 2L + da.toLong() * da * 9L
            if (dist < bestDist) {
                bestDist = dist
                bestIdx = i
                if (dist == 0L) break
            }
        }
        if (bestIdx < 255) cache[key] = (bestIdx + 1).toByte()
        return bestIdx.toByte()
    }

    private fun writeIndexedPng(
        out: OutputStream,
        indices: ByteArray,
        width: Int,
        height: Int,
        palette: Array<RgbaColor>
    ) {
        out.write(byteArrayOf(137.toByte(), 80, 78, 71, 13, 10, 26, 10))

        // IHDR
        val ihdr = ByteArray(13)
        writeBE32(ihdr, 0, width)
        writeBE32(ihdr, 4, height)
        ihdr[8] = 8 // bit depth
        ihdr[9] = 3 // indexed color
        ihdr[10] = 0
        ihdr[11] = 0
        ihdr[12] = 0
        writeChunk(out, "IHDR", ihdr)

        // PLTE
        val plte = ByteArray(palette.size * 3)
        var lastNonOpaque = -1
        for (i in palette.indices) {
            plte[i * 3] = palette[i].r.toByte()
            plte[i * 3 + 1] = palette[i].g.toByte()
            plte[i * 3 + 2] = palette[i].b.toByte()
            if (palette[i].a < 255) lastNonOpaque = i
        }
        writeChunk(out, "PLTE", plte)

        // Full 8-bit tRNS alpha table
        if (lastNonOpaque >= 0) {
            val trns = ByteArray(lastNonOpaque + 1)
            for (i in 0..lastNonOpaque) {
                trns[i] = palette[i].a.toByte()
            }
            writeChunk(out, "tRNS", trns)
        }

        // Adaptive filtered scanlines (None vs Sub vs Up)
        val stride = width + 1
        val filtered = ByteArray(stride * height)
        val candSub = ByteArray(width)
        val candUp = ByteArray(width)

        for (y in 0 until height) {
            val srcRow = y * width
            val dstRow = y * stride
            var scoreNone = 0
            var scoreSub = 0
            var scoreUp = 0

            for (x in 0 until width) {
                val cur = indices[srcRow + x].toInt() and 0xFF
                val left = if (x > 0) (indices[srcRow + x - 1].toInt() and 0xFF) else 0
                val up = if (y > 0) (indices[srcRow - width + x].toInt() and 0xFF) else 0

                val fSub = ((cur - left) and 0xFF).toByte()
                val fUp = ((cur - up) and 0xFF).toByte()
                candSub[x] = fSub
                candUp[x] = fUp

                scoreNone += abs(cur.toByte().toInt())
                scoreSub += abs(fSub.toInt())
                scoreUp += abs(fUp.toInt())
            }

            when {
                scoreNone <= scoreSub && scoreNone <= scoreUp -> {
                    filtered[dstRow] = 0
                    System.arraycopy(indices, srcRow, filtered, dstRow + 1, width)
                }
                scoreSub <= scoreUp -> {
                    filtered[dstRow] = 1
                    System.arraycopy(candSub, 0, filtered, dstRow + 1, width)
                }
                else -> {
                    filtered[dstRow] = 2
                    System.arraycopy(candUp, 0, filtered, dstRow + 1, width)
                }
            }
        }

        // RFC 1950 Zlib stream (header + optimal deflate + Adler32 handled natively by Deflater)
        val zOut = ByteArrayOutputStream(max(512, filtered.size / 3))
        val deflater = Deflater(Deflater.BEST_COMPRESSION)
        try {
            DeflaterOutputStream(zOut, deflater).use { dos ->
                dos.write(filtered)
            }
        } finally {
            deflater.end()
        }
        writeChunk(out, "IDAT", zOut.toByteArray())
        writeChunk(out, "IEND", ByteArray(0))
    }

    private fun writeChunk(out: OutputStream, type: String, data: ByteArray) {
        val len = ByteArray(4)
        writeBE32(len, 0, data.size)
        out.write(len)
        val typeBytes = byteArrayOf(type[0].code.toByte(), type[1].code.toByte(), type[2].code.toByte(), type[3].code.toByte())
        out.write(typeBytes)
        if (data.isNotEmpty()) out.write(data)
        val crc = CRC32()
        crc.update(typeBytes)
        crc.update(data)
        val crcBytes = ByteArray(4)
        writeBE32(crcBytes, 0, crc.value.toInt())
        out.write(crcBytes)
    }

    private fun writeBE32(buf: ByteArray, offset: Int, value: Int) {
        buf[offset] = ((value ushr 24) and 0xFF).toByte()
        buf[offset + 1] = ((value ushr 16) and 0xFF).toByte()
        buf[offset + 2] = ((value ushr 8) and 0xFF).toByte()
        buf[offset + 3] = (value and 0xFF).toByte()
    }

    private fun readBE32(buf: ByteArray, offset: Int): Int {
        return ((buf[offset].toInt() and 0xFF) shl 24) or
            ((buf[offset + 1].toInt() and 0xFF) shl 16) or
            ((buf[offset + 2].toInt() and 0xFF) shl 8) or
            (buf[offset + 3].toInt() and 0xFF)
    }

    /**
     * Premultiplied-alpha bilinear/box resizer preventing dark edge halos on transparent cutouts.
     */
    fun resizeArgbPremultiplied(
        srcW: Int, srcH: Int, srcArgb: IntArray,
        dstW: Int, dstH: Int
    ): IntArray {
        val w = max(1, dstW)
        val h = max(1, dstH)
        val dst = IntArray(w * h)
        val xRatio = srcW.toDouble() / w.toDouble()
        val yRatio = srcH.toDouble() / h.toDouble()

        for (y in 0 until h) {
            val yStart = y * yRatio
            val yEnd = (y + 1) * yRatio
            val sy0 = yStart.toInt().coerceIn(0, srcH - 1)
            val sy1 = max(sy0, (yEnd - 1e-6).toInt().coerceIn(0, srcH - 1))

            for (x in 0 until w) {
                val xStart = x * xRatio
                val xEnd = (x + 1) * xRatio
                val sx0 = xStart.toInt().coerceIn(0, srcW - 1)
                val sx1 = max(sx0, (xEnd - 1e-6).toInt().coerceIn(0, srcW - 1))

                var sumR = 0.0; var sumG = 0.0; var sumB = 0.0; var sumA = 0.0
                var count = 0

                for (sy in sy0..sy1) {
                    val rowBase = sy * srcW
                    for (sx in sx0..sx1) {
                        val px = srcArgb[rowBase + sx]
                        val a = (px ushr 24) and 0xFF
                        if (a > 0) {
                            val af = a / 255.0
                            sumR += ((px ushr 16) and 0xFF) * af
                            sumG += ((px ushr 8) and 0xFF) * af
                            sumB += (px and 0xFF) * af
                            sumA += a
                        }
                        count++
                    }
                }

                if (count > 0 && sumA > 0.0) {
                    val outA = (sumA / count + 0.5).toInt().coerceIn(0, 255)
                    if (outA == 0) {
                        dst[y * w + x] = 0
                    } else {
                        val normAlpha = sumA / 255.0
                        val outR = (sumR / normAlpha + 0.5).toInt().coerceIn(0, 255)
                        val outG = (sumG / normAlpha + 0.5).toInt().coerceIn(0, 255)
                        val outB = (sumB / normAlpha + 0.5).toInt().coerceIn(0, 255)
                        dst[y * w + x] = (outA shl 24) or (outR shl 16) or (outG shl 8) or outB
                    }
                }
            }
        }
        return dst
    }

    /**
     * Losslessly strips EXIF/XMP/IPTC/Comment segments from a JPEG without re-encoding image pixels.
     * Guarantees output size <= input size.
     */
    fun stripJpegMetadataLossless(jpeg: ByteArray): ByteArray {
        if (jpeg.size < 4 || (jpeg[0].toInt() and 0xFF) != 0xFF || (jpeg[1].toInt() and 0xFF) != 0xD8) {
            return jpeg
        }
        val out = ByteArrayOutputStream(jpeg.size)
        out.write(0xFF)
        out.write(0xD8)

        var i = 2
        while (i + 1 < jpeg.size) {
            if ((jpeg[i].toInt() and 0xFF) != 0xFF) return jpeg
            while (i < jpeg.size && (jpeg[i].toInt() and 0xFF) == 0xFF) i++
            if (i >= jpeg.size) break
            val marker = jpeg[i].toInt() and 0xFF
            i++

            // SOS (Start of Scan): copy marker + rest of file verbatim!
            if (marker == 0xDA) {
                out.write(0xFF)
                out.write(marker)
                out.write(jpeg, i, jpeg.size - i)
                val res = out.toByteArray()
                return if (res.size < jpeg.size) res else jpeg
            }
            if (marker == 0xD9) {
                out.write(0xFF)
                out.write(marker)
                val res = out.toByteArray()
                return if (res.size < jpeg.size) res else jpeg
            }
            // Standalone restart/TEM markers have no length
            if (marker == 0x01 || (marker in 0xD0..0xD7)) {
                out.write(0xFF)
                out.write(marker)
                continue
            }

            if (i + 2 > jpeg.size) return jpeg
            val segLen = ((jpeg[i].toInt() and 0xFF) shl 8) or (jpeg[i + 1].toInt() and 0xFF)
            if (segLen < 2 || i + segLen > jpeg.size) return jpeg

            // Strip APP1 (EXIF/XMP), APP12, APP13 (IPTC), COM (0xFE)
            val shouldDrop = (marker == 0xE1 || marker == 0xEC || marker == 0xED || marker == 0xFE)
            if (!shouldDrop) {
                out.write(0xFF)
                out.write(marker)
                out.write(jpeg, i, segLen)
            }
            i += segLen
        }
        val res = out.toByteArray()
        return if (res.size < jpeg.size) res else jpeg
    }

    /**
     * Losslessly strips metadata chunks (eXIf, tEXt, zTXt, iTXt, tIME) from a PNG without touching IDAT.
     * Guarantees output size <= input size.
     */
    fun stripPngMetadataLossless(png: ByteArray): ByteArray {
        val sig = byteArrayOf(137.toByte(), 80, 78, 71, 13, 10, 26, 10)
        if (png.size < 24) return png
        for (k in sig.indices) if (png[k] != sig[k]) return png

        val out = ByteArrayOutputStream(png.size)
        out.write(sig)

        var pos = 8
        val dropTypes = setOf("eXIf", "tEXt", "zTXt", "iTXt", "tIME")
        while (pos + 12 <= png.size) {
            val chunkLen = readBE32(png, pos)
            if (chunkLen < 0 || pos + 12 + chunkLen > png.size) return png
            val type = String(png, pos + 4, 4, Charsets.US_ASCII)
            val totalChunkBytes = 12 + chunkLen
            if (type !in dropTypes) {
                out.write(png, pos, totalChunkBytes)
            }
            pos += totalChunkBytes
            if (type == "IEND") break
        }
        val res = out.toByteArray()
        return if (res.size < png.size) res else png
    }
}
