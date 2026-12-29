package com.antigravity.mediaforge

import android.content.Context
import android.system.Os
import android.system.OsConstants
import com.yausername.ffmpeg.FFmpeg
import java.io.File
import java.util.Collections

data class VideoProbe(
    val durationSeconds: Double = 0.0,
    val videoCodec: String = "",
    val pixelFormat: String = "",
    val width: Int = 0,
    val height: Int = 0,
    val fps: Double = 30.0,
    val hasAudio: Boolean = false,
    val audioCodec: String = "",
    val rotationDegrees: Int = 0,
    val isValid: Boolean = false
)

object FfmpegBridge {
    private val initLock = Any()
    @Volatile private var initialized = false
    @Volatile private var suspended = false

    private val activeProcs: MutableSet<Process> = Collections.synchronizedSet(HashSet())

    private val rxDuration = Regex("""Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)""")
    private val rxVideo = Regex("""Stream\s+#\d+:\d+.*Video:\s*([a-zA-Z0-9_]+)(.*)""")
    private val rxAudio = Regex("""Stream\s+#\d+:\d+.*Audio:\s*([a-zA-Z0-9_]+)""")
    private val rxDims = Regex(""",\s*(\d{2,5})x(\d{2,5})(?:[\s,\[])""")
    private val rxFps = Regex("""(\d+(?:\.\d+)?)\s*(?:fps|tbr)""")
    private val rxTime = Regex("""time=(\d+):(\d+):(\d+(?:\.\d+)?)""")
    private val rxRot = Regex("""rotation of\s+(-?\d+(?:\.\d+)?)""", RegexOption.IGNORE_CASE)

    fun ensureInit(ctx: Context) {
        if (initialized) return
        synchronized(initLock) {
            if (!initialized) {
                FFmpeg.getInstance().init(ctx.applicationContext)
                initialized = true
            }
        }
    }

    private fun ffmpegBinary(ctx: Context): File =
        File(ctx.applicationInfo.nativeLibraryDir, "libffmpeg.so")

    private fun ffmpegLibDir(ctx: Context): String =
        File(ctx.noBackupFilesDir, "youtubedl-android/packages/ffmpeg/usr/lib").path

    fun run(
        ctx: Context,
        args: List<String>,
        durationSeconds: Double = 0.0,
        onProgress: ((Float) -> Unit)? = null
    ): Pair<Int, String> {
        ensureInit(ctx)
        val bin = ffmpegBinary(ctx)
        val pb = ProcessBuilder(listOf(bin.path, "-y", "-hide_banner", "-nostdin") + args)
            .redirectErrorStream(true)
        pb.environment()["LD_LIBRARY_PATH"] = ffmpegLibDir(ctx)
        pb.environment()["TMPDIR"] = ctx.cacheDir.path

        val proc = pb.start()
        activeProcs.add(proc)
        if (suspended) signalProcess(proc, OsConstants.SIGSTOP)

        val logTail = StringBuilder()
        return try {
            proc.inputStream.bufferedReader().use { reader ->
                var line: String?
                while (reader.readLine().also { line = it } != null) {
                    val text = line ?: continue
                    if (logTail.length > 8000) {
                        logTail.delete(0, 4000)
                    }
                    logTail.append(text).append('\n')

                    if (onProgress != null && durationSeconds > 0.1) {
                        val m = rxTime.find(text)
                        if (m != null) {
                            val h = m.groupValues[1].toDoubleOrNull() ?: 0.0
                            val min = m.groupValues[2].toDoubleOrNull() ?: 0.0
                            val sec = m.groupValues[3].toDoubleOrNull() ?: 0.0
                            val cur = h * 3600.0 + min * 60.0 + sec
                            onProgress((cur / durationSeconds).toFloat().coerceIn(0f, 0.99f))
                        }
                    }
                }
            }
            val code = proc.waitFor()
            code to logTail.toString()
        } finally {
            activeProcs.remove(proc)
            runCatching { proc.destroy() }
        }
    }

    fun probe(ctx: Context, inputFile: File): VideoProbe {
        val (_, output) = run(ctx, listOf("-i", inputFile.path))
        var duration = 0.0
        rxDuration.find(output)?.let { m ->
            val h = m.groupValues[1].toDoubleOrNull() ?: 0.0
            val min = m.groupValues[2].toDoubleOrNull() ?: 0.0
            val sec = m.groupValues[3].toDoubleOrNull() ?: 0.0
            duration = h * 3600.0 + min * 60.0 + sec
        }

        var vCodec = ""
        var pixFmt = ""
        var width = 0
        var height = 0
        var fps = 30.0
        rxVideo.find(output)?.let { mv ->
            vCodec = mv.groupValues[1].lowercase()
            val rest = mv.groupValues[2]
            rxDims.find(rest)?.let { md ->
                width = md.groupValues[1].toIntOrNull() ?: 0
                height = md.groupValues[2].toIntOrNull() ?: 0
            }
            rxFps.find(rest)?.let { mf ->
                val f = mf.groupValues[1].toDoubleOrNull() ?: 30.0
                if (f in 1.0..240.0) fps = f
            }
            pixFmt = when {
                rest.contains("yuv420p10", ignoreCase = true) || rest.contains("p010", ignoreCase = true) -> "yuv420p10le"
                rest.contains("yuv420p", ignoreCase = true) || rest.contains("yuvj420p", ignoreCase = true) -> "yuv420p"
                else -> "other"
            }
        }

        var hasAudio = false
        var aCodec = ""
        rxAudio.find(output)?.let { ma ->
            hasAudio = true
            aCodec = ma.groupValues[1].lowercase()
        }

        var rotation = 0
        rxRot.find(output)?.let { mr ->
            val deg = mr.groupValues[1].toDoubleOrNull()?.toInt() ?: 0
            rotation = ((deg % 360) + 360) % 360
        }

        return VideoProbe(
            durationSeconds = duration,
            videoCodec = vCodec,
            pixelFormat = pixFmt,
            width = width,
            height = height,
            fps = fps,
            hasAudio = hasAudio,
            audioCodec = aCodec,
            rotationDegrees = rotation,
            isValid = width > 0 && height > 0
        )
    }

    fun decodeImageToPng(ctx: Context, inputFile: File, outPng: File) {
        val (code, log) = run(ctx, listOf("-loglevel", "error", "-i", inputFile.path, "-frames:v", "1", "-pix_fmt", "rgba", outPng.path))
        if (code != 0 || !outPng.exists() || outPng.length() == 0L) {
            throw IllegalStateException("FFmpeg image decode failed: " + log.trim().lines().takeLast(3).joinToString(" | "))
        }
    }

    fun extractPreviewFrame(ctx: Context, videoFile: File, outPng: File, durationSec: Double): File? {
        val seekSec = if (durationSec > 1.0) minOf(durationSec * 0.35, 10.0) else 0.0
        val (code, _) = run(
            ctx,
            listOf(
                "-loglevel", "error",
                "-ss", String.format(java.util.Locale.US, "%.2f", seekSec),
                "-i", videoFile.path,
                "-frames:v", "1",
                "-vf", "scale='min(960,iw)':-2",
                outPng.path
            )
        )
        return if (code == 0 && outPng.exists() && outPng.length() > 0L) outPng else null
    }

    fun suspendActive() {
        suspended = true
        synchronized(activeProcs) {
            for (p in activeProcs) {
                signalProcess(p, OsConstants.SIGSTOP)
            }
        }
    }

    fun resumeActive() {
        suspended = false
        synchronized(activeProcs) {
            for (p in activeProcs) {
                signalProcess(p, OsConstants.SIGCONT)
            }
        }
    }

    fun killAll() {
        suspended = false
        synchronized(activeProcs) {
            for (p in activeProcs) {
                runCatching {
                    signalProcess(p, OsConstants.SIGCONT)
                    p.destroy()
                    if (android.os.Build.VERSION.SDK_INT >= android.os.Build.VERSION_CODES.O) {
                        p.destroyForcibly()
                    }
                }
            }
            activeProcs.clear()
        }
    }

    private fun signalProcess(proc: Process, sig: Int) {
        runCatching {
            val f = proc.javaClass.getDeclaredField("pid")
            f.isAccessible = true
            val pid = f.getInt(proc)
            if (pid > 0) Os.kill(pid, sig)
        }
    }
}
