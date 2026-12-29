package com.antigravity.mediaforge

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.util.zip.CRC32
import java.util.zip.InflaterInputStream
import kotlin.math.sqrt

class MediaForgeCoreTest {

    private fun readBE32(buf: ByteArray, offset: Int): Int =
        ((buf[offset].toInt() and 0xFF) shl 24) or
            ((buf[offset + 1].toInt() and 0xFF) shl 16) or
            ((buf[offset + 2].toInt() and 0xFF) shl 8) or
            (buf[offset + 3].toInt() and 0xFF)

    @Test
    fun pixelAlphaScan_detectsOpaqueNoiseAndRealAlpha() {
        val opaque = IntArray(100) { (0xFF shl 24) or 0x112233 }
        assertEquals(255, PngQuantEncoder.scanMinAlpha(opaque))

        val noisy = opaque.copyOf()
        noisy[42] = (254 shl 24) or 0x445566
        assertEquals(254, PngQuantEncoder.scanMinAlpha(noisy))
        assertTrue(PngQuantEncoder.scanMinAlpha(noisy) >= 253) // cleaned to JPG when tolerance ON
        assertTrue(PngQuantEncoder.scanMinAlpha(noisy) < 255)  // stays PNG when strict ON

        val transparent = opaque.copyOf()
        transparent[10] = (120 shl 24) or 0x2288FF
        assertEquals(120, PngQuantEncoder.scanMinAlpha(transparent))
    }

    @Test
    fun pngQuantEncoder_validatesChunksCrc32ZlibIdatAnd8BitAlpha() {
        val w = 240
        val h = 240
        val argb = IntArray(w * h)
        val cx = w * 0.5
        val cy = h * 0.5
        val maxR = w * 0.45

        for (y in 0 until h) {
            for (x in 0 until w) {
                val dist = sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy))
                val a = when {
                    dist < maxR * 0.45 -> 255
                    dist > maxR -> 0
                    else -> (((1.0 - (dist - maxR * 0.45) / (maxR * 0.55)) * 255.0).toInt()).coerceIn(1, 254)
                }
                val r = (x * 255) / w
                val g = (y * 255) / h
                val b = ((x + y) * 180) / (w + h)
                argb[y * w + x] = if (a == 0) 0 else ((a shl 24) or (r shl 16) or (g shl 8) or b)
            }
        }

        val quantBytes = PngQuantEncoder.encodeQuantizedRgbaPng(w, h, argb, maxColors = 128, applyDither = true)

        // Verify PNG 8-byte signature
        val expectedSig = byteArrayOf(137.toByte(), 80, 78, 71, 13, 10, 26, 10)
        for (i in expectedSig.indices) assertEquals(expectedSig[i], quantBytes[i])

        // Walk every chunk, verify IEEE CRC32, extract IHDR / PLTE / tRNS / IDAT / IEND
        var pos = 8
        var ihdrW = 0
        var ihdrH = 0
        var colorType = -1
        var plteCount = 0
        var trnsBytes: ByteArray? = null
        val idatStream = ByteArrayOutputStream()
        var sawIend = false

        while (pos + 12 <= quantBytes.size) {
            val len = readBE32(quantBytes, pos)
            val type = String(quantBytes, pos + 4, 4, Charsets.US_ASCII)
            val dataStart = pos + 8
            val expectedCrc = readBE32(quantBytes, dataStart + len)
            val crc = CRC32().apply { update(quantBytes, pos + 4, 4 + len) }.value.toInt()
            assertEquals("CRC32 mismatch on chunk $type", expectedCrc, crc)

            when (type) {
                "IHDR" -> {
                    ihdrW = readBE32(quantBytes, dataStart)
                    ihdrH = readBE32(quantBytes, dataStart + 4)
                    colorType = quantBytes[dataStart + 9].toInt() and 0xFF
                }
                "PLTE" -> {
                    assertEquals(0, len % 3)
                    plteCount = len / 3
                }
                "tRNS" -> {
                    trnsBytes = quantBytes.copyOfRange(dataStart, dataStart + len)
                }
                "IDAT" -> idatStream.write(quantBytes, dataStart, len)
                "IEND" -> sawIend = true
            }
            pos += 12 + len
        }

        assertTrue("IEND chunk missing", sawIend)
        assertEquals(w, ihdrW)
        assertEquals(h, ihdrH)
        assertEquals(3, colorType) // Indexed color PNG
        assertTrue("Palette should have <= 128 entries, got $plteCount", plteCount in 4..128)
        assertTrue("tRNS 8-bit alpha table must exist", trnsBytes != null && trnsBytes!!.isNotEmpty())

        // Verify tRNS preserves 0 (transparent), semi-transparent (1..254), and opaque entries
        val alphas = trnsBytes!!.map { it.toInt() and 0xFF }
        assertTrue("Must preserve alpha=0 entry in tRNS", alphas.any { it == 0 })
        assertTrue("Must preserve semi-transparent 8-bit alpha entries (1..254) in tRNS", alphas.any { it in 1..254 })
        assertTrue("Must have opaque palette entries beyond tRNS or with alpha=255", plteCount > alphas.size || alphas.any { it == 255 })

        // Verify RFC 1950 Zlib IDAT inflates cleanly to exact (w + 1) * h scanlines!
        val inflated = InflaterInputStream(ByteArrayInputStream(idatStream.toByteArray())).use { it.readBytes() }
        assertEquals((w + 1) * h, inflated.size)
        assertTrue("Quantized 240x240 PNG (${quantBytes.size}B) should compress well below raw RGBA (${w * h * 4}B)", quantBytes.size < w * h)
    }

    @Test
    fun premultipliedResize_preventsDarkFringeHalos() {
        val w = 100
        val h = 100
        // Left half: pure bright white opaque; right half: transparent black (0x00000000)
        val argb = IntArray(w * h) { idx ->
            val x = idx % w
            if (x < 50) 0xFFFFFFFF.toInt() else 0x00000000
        }
        val resized = PngQuantEncoder.resizeArgbPremultiplied(w, h, argb, 49, 49)
        var sawEdge = false
        for (px in resized) {
            val a = (px ushr 24) and 0xFF
            if (a in 1..254) {
                sawEdge = true
                val r = (px ushr 16) and 0xFF
                val g = (px ushr 8) and 0xFF
                val b = px and 0xFF
                assertTrue("Semi-transparent edge RGB should stay bright white, got ($r,$g,$b)", r >= 245 && g >= 245 && b >= 245)
            }
        }
        assertTrue("Expected semi-transparent antialiased edge pixel after resize", sawEdge)
    }

    @Test
    fun losslessMetadataStrippers_shrinkAndPreserveExactPayload() {
        // 1. Synthetic JPEG with APP0 (kept), APP1 EXIF (stripped), COM (stripped), and SOS payload (kept verbatim)
        val sosPayload = byteArrayOf(0x00, 0x0C, 0x03, 0x01, 0x00, 0x02, 0x11, 0x03, 0x11, 0x00, 0x3F, 0x00, 0xAA.toByte(), 0xBB.toByte(), 0xFF.toByte(), 0xD9.toByte())
        val app0Payload = byteArrayOf(0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00)

        val bloatedJpg = ByteArrayOutputStream().apply {
            write(0xFF); write(0xD8) // SOI
            write(0xFF); write(0xE0); write(0); write(app0Payload.size + 2); write(app0Payload) // APP0 JFIF (keep)
            write(0xFF); write(0xE1); val len = 1002; write((len ushr 8) and 0xFF); write(len and 0xFF); write(ByteArray(1000) { 0x41 }) // APP1 EXIF (drop)
            write(0xFF); write(0xFE); write(0); write(22); write(ByteArray(20) { 0x42 }) // COM (drop)
            write(0xFF); write(0xDA); write(sosPayload) // SOS + scan + EOI
        }.toByteArray()

        val strippedJpg = PngQuantEncoder.stripJpegMetadataLossless(bloatedJpg)
        assertTrue("Stripped JPG (${strippedJpg.size}) must drop >1020 bytes of metadata", strippedJpg.size <= bloatedJpg.size - 1020)
        // Verify SOI, APP0 JFIF, and SOS scan tail are intact
        assertEquals(0xFF.toByte(), strippedJpg[0])
        assertEquals(0xD8.toByte(), strippedJpg[1])
        assertEquals(0xFF.toByte(), strippedJpg[2])
        assertEquals(0xE0.toByte(), strippedJpg[3])
        assertEquals(0xD9.toByte(), strippedJpg[strippedJpg.size - 1])

        // 2. Real quantized PNG + injected tEXt & eXIf chunks -> lossless PNG strip returns exact original bytes!
        val cleanPng = PngQuantEncoder.encodeQuantizedRgbaPng(16, 16, IntArray(256) { 0xFF336699.toInt() }, 16, false)
        val textData = "Author\u0000MediaForgeTestMetadataPayload".toByteArray(Charsets.US_ASCII)
        val textCrc = CRC32().apply {
            update("tEXt".toByteArray(Charsets.US_ASCII))
            update(textData)
        }.value.toInt()
        val bloatedPng = ByteArrayOutputStream().apply {
            write(cleanPng, 0, 8 + 25) // Signature + IHDR (25 bytes)
            write(byteArrayOf(0, 0, 0, textData.size.toByte()))
            write("tEXt".toByteArray(Charsets.US_ASCII))
            write(textData)
            write(byteArrayOf(((textCrc ushr 24) and 0xFF).toByte(), ((textCrc ushr 16) and 0xFF).toByte(), ((textCrc ushr 8) and 0xFF).toByte(), (textCrc and 0xFF).toByte()))
            write(cleanPng, 8 + 25, cleanPng.size - (8 + 25))
        }.toByteArray()

        val strippedPng = PngQuantEncoder.stripPngMetadataLossless(bloatedPng)
        assertEquals(cleanPng.size, strippedPng.size)
        assertTrue(cleanPng.contentEquals(strippedPng))
    }

    @Test
    fun budgetTrackerAndVideoMath_portraitAwareAndAntiInflation() {
        // Portrait 1080p phone video (1080x1920) must NOT shrink under 1080p cap!
        assertTrue(MediaMath.fitsVideoResolutionCap(1080, 1920, 1080))
        val (pw, ph) = MediaMath.computeCappedVideoDims(1080, 1920, 1080)
        assertEquals(1080, pw)
        assertEquals(1920, ph)

        // 4K portrait (2160x3840) under 1080p cap -> cleanly 1080x1920
        val (dw, dh) = MediaMath.computeCappedVideoDims(2160, 3840, 1080)
        assertEquals(1080, dw)
        assertEquals(1920, dh)

        // Rolling Total Batch Budget slack recycling
        val tracker = RollingBudgetTracker(totalOriginalBytes = 10_000_000L, totalBudgetBytes = 5_000_000L)
        val b1 = tracker.claimBudget(5_000_000L)
        tracker.reconcileActual(b1, actualOutputBytes = 1_000_000L)
        val b2 = tracker.claimBudget(5_000_000L)
        assertTrue("Second item should receive recycled slack ($b2 > $b1)", b2 > b1)

        // Video BPP adaptive downscale on tight bitrate for 4K input
        val tightSettings = BatchSettings(mode = CompressionMode.PER_FILE_MAX_SIZE, videoMaxBytes = 500_000L)
        val plan = MediaMath.computeVideoEncodePlan(
            dispW = 3840, dispH = 2160, fps = 30.0, durationSec = 20.0,
            origBytes = 40_000_000L, origCodec = "h264", hasAudio = true,
            targetBytes = 500_000L, settings = tightSettings
        )
        assertTrue("Tight 500 KB / 20s 4K video should scale down below 4K for sharpness, got ${plan.outWidth}x${plan.outHeight}", plan.outWidth < 1920)
        assertEquals(0, plan.outWidth % 2)
        assertEquals(0, plan.outHeight % 2)
    }
}
