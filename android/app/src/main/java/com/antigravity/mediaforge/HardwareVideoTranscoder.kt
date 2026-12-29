package com.antigravity.mediaforge

import android.graphics.SurfaceTexture
import android.media.MediaCodec
import android.media.MediaCodecInfo
import android.media.MediaCodecList
import android.media.MediaExtractor
import android.media.MediaFormat
import android.media.MediaMuxer
import android.opengl.EGL14
import android.opengl.EGLConfig
import android.opengl.EGLContext
import android.opengl.EGLDisplay
import android.opengl.EGLExt
import android.opengl.EGLSurface
import android.opengl.GLES11Ext
import android.opengl.GLES20
import android.opengl.Matrix
import android.os.Build
import android.view.Surface
import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.FloatBuffer
import kotlin.math.max

/**
 * Hardware-accelerated Android MediaCodec + EGL 1.4 / OpenGL ES 2.0 Surface-to-Surface
 * video transcoder. Decodes directly on GPU into an OES SurfaceTexture and renders onto
 * the hardware H.264/HEVC encoder Surface with zero CPU pixel copies.
 */
object HardwareVideoTranscoder {

    data class GpuProbeResult(
        val hasHardwareH264: Boolean,
        val hasHardwareHevc: Boolean,
        val h264Name: String?,
        val hevcName: String?,
        val badgeText: String
    )

    fun probeHardwareEncoders(): GpuProbeResult {
        var hw264: String? = null
        var hwHevc: String? = null
        runCatching {
            val list = MediaCodecList(MediaCodecList.REGULAR_CODECS)
            for (info in list.codecInfos) {
                if (!info.isEncoder) continue
                val isSw = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                    info.isSoftwareOnly
                } else {
                    val n = info.name.lowercase()
                    n.startsWith("omx.google.") || n.startsWith("c2.android.") || n.contains("sw")
                }
                if (isSw) continue
                for (type in info.supportedTypes) {
                    if (type.equals(MediaFormat.MIMETYPE_VIDEO_AVC, ignoreCase = true) && hw264 == null) {
                        hw264 = info.name
                    } else if (type.equals(MediaFormat.MIMETYPE_VIDEO_HEVC, ignoreCase = true) && hwHevc == null) {
                        hwHevc = info.name
                    }
                }
            }
        }
        val badge = when {
            hw264 != null && hwHevc != null -> "GPU Ready: MediaCodec H.264/HEVC + FFmpeg"
            hw264 != null -> "GPU Ready: MediaCodec H.264 + FFmpeg"
            else -> "Offline FFmpeg CPU Engine Ready"
        }
        return GpuProbeResult(hw264 != null, hwHevc != null, hw264, hwHevc, badge)
    }

    /**
     * Transcodes video stream using hardware MediaCodec + EGL surface scaling.
     * If [copyAudioDirectly] is true and input has AAC audio, copies audio packets directly into [outMp4].
     * Returns true on clean success; returns false on any unsupported codec/device quirk so VideoEngine
     * seamlessly falls back to FFmpeg.
     */
    fun transcode(
        inputFile: File,
        outMp4: File,
        outWidth: Int,
        outHeight: Int,
        videoBitrateBps: Long,
        fps: Double,
        useHevc: Boolean,
        copyAudioDirectly: Boolean,
        durationUs: Long,
        isPaused: () -> Boolean,
        isCancelled: () -> Boolean,
        onProgress: ((Float) -> Unit)?
    ): Boolean {
        val gpu = probeHardwareEncoders()
        val mime = if (useHevc) MediaFormat.MIMETYPE_VIDEO_HEVC else MediaFormat.MIMETYPE_VIDEO_AVC
        val hwEncoderName = if (useHevc) gpu.hevcName else gpu.h264Name
        if (hwEncoderName == null) return false

        val extractor = MediaExtractor()
        var decoder: MediaCodec? = null
        var encoder: MediaCodec? = null
        var muxer: MediaMuxer? = null
        var eglBridge: EglSurfaceBridge? = null
        var decodeSurface: Surface? = null

        return try {
            extractor.setDataSource(inputFile.path)
            var videoTrack = -1
            var audioTrack = -1
            var videoFormat: MediaFormat? = null
            var audioFormat: MediaFormat? = null

            for (i in 0 until extractor.trackCount) {
                val f = extractor.getTrackFormat(i)
                val m = f.getString(MediaFormat.KEY_MIME) ?: continue
                if (m.startsWith("video/") && videoTrack < 0) {
                    videoTrack = i
                    videoFormat = f
                } else if (m.startsWith("audio/") && audioTrack < 0) {
                    audioTrack = i
                    audioFormat = f
                }
            }
            if (videoTrack < 0 || videoFormat == null) return false
            val inputVideoMime = videoFormat.getString(MediaFormat.KEY_MIME) ?: return false

            val canPassthroughAudio = copyAudioDirectly &&
                audioTrack >= 0 &&
                audioFormat != null &&
                (audioFormat.getString(MediaFormat.KEY_MIME)?.equals(MediaFormat.MIMETYPE_AUDIO_AAC, true) == true)

            val safeFps = fps.toInt().coerceIn(15, 60)
            val encFormat = MediaFormat.createVideoFormat(mime, outWidth, outHeight).apply {
                setInteger(MediaFormat.KEY_COLOR_FORMAT, MediaCodecInfo.CodecCapabilities.COLOR_FormatSurface)
                setInteger(MediaFormat.KEY_BIT_RATE, videoBitrateBps.coerceIn(80_000L, 40_000_000L).toInt())
                setInteger(MediaFormat.KEY_FRAME_RATE, safeFps)
                setInteger(MediaFormat.KEY_I_FRAME_INTERVAL, 2)
            }

            encoder = MediaCodec.createByCodecName(hwEncoderName)
            encoder.configure(encFormat, null, null, MediaCodec.CONFIGURE_FLAG_ENCODE)
            val encoderInputSurface = encoder.createInputSurface()
            encoder.start()

            eglBridge = EglSurfaceBridge(encoderInputSurface, outWidth, outHeight)
            eglBridge.makeCurrent()
            decodeSurface = Surface(eglBridge.surfaceTexture)

            decoder = MediaCodec.createDecoderByType(inputVideoMime)
            decoder.configure(videoFormat, decodeSurface, null, 0)
            decoder.start()

            if (outMp4.exists()) outMp4.delete()
            muxer = MediaMuxer(outMp4.path, MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4)

            extractor.selectTrack(videoTrack)

            val decInfo = MediaCodec.BufferInfo()
            val encInfo = MediaCodec.BufferInfo()
            var inputDone = false
            var decodeDone = false
            var encodeDone = false
            var muxerStarted = false
            var muxVideoTrack = -1
            var muxAudioTrack = -1

            while (!encodeDone) {
                if (isCancelled()) return false
                while (isPaused()) {
                    if (isCancelled()) return false
                    Thread.sleep(100)
                }

                // 1. Feed compressed packets into hardware decoder
                if (!inputDone) {
                    val inIdx = decoder.dequeueInputBuffer(10_000)
                    if (inIdx >= 0) {
                        val inBuf = decoder.getInputBuffer(inIdx)!!
                        val sampleSize = extractor.readSampleData(inBuf, 0)
                        if (sampleSize < 0) {
                            decoder.queueInputBuffer(inIdx, 0, 0, 0L, MediaCodec.BUFFER_FLAG_END_OF_STREAM)
                            inputDone = true
                        } else {
                            val pts = extractor.sampleTime
                            decoder.queueInputBuffer(inIdx, 0, sampleSize, pts, 0)
                            extractor.advance()
                        }
                    }
                }

                // 2. Drain decoded frames onto SurfaceTexture -> render into encoder input surface
                if (!decodeDone) {
                    val outIdx = decoder.dequeueOutputBuffer(decInfo, 10_000)
                    if (outIdx >= 0) {
                        val render = decInfo.size > 0
                        decoder.releaseOutputBuffer(outIdx, render)
                        if (render) {
                            eglBridge.awaitAndDrawFrame(decInfo.presentationTimeUs * 1000L)
                            if (onProgress != null && durationUs > 100_000L) {
                                onProgress((decInfo.presentationTimeUs.toDouble() / durationUs).toFloat().coerceIn(0f, 0.96f))
                            }
                        }
                        if ((decInfo.flags and MediaCodec.BUFFER_FLAG_END_OF_STREAM) != 0) {
                            decoder.stop()
                            encoder.signalEndOfInputStream()
                            decodeDone = true
                        }
                    }
                }

                // 3. Drain encoded H.264/HEVC packets into MediaMuxer
                while (true) {
                    val encIdx = encoder.dequeueOutputBuffer(encInfo, if (decodeDone) 10_000 else 0)
                    if (encIdx == MediaCodec.INFO_TRY_AGAIN_LATER) {
                        break
                    } else if (encIdx == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
                        if (muxerStarted) return false
                        muxVideoTrack = muxer.addTrack(encoder.outputFormat)
                        if (canPassthroughAudio && audioFormat != null) {
                            muxAudioTrack = muxer.addTrack(audioFormat)
                        }
                        muxer.start()
                        muxerStarted = true
                    } else if (encIdx >= 0) {
                        val outBuf = encoder.getOutputBuffer(encIdx)!!
                        if ((encInfo.flags and MediaCodec.BUFFER_FLAG_CODEC_CONFIG) != 0) {
                            encInfo.size = 0
                        }
                        if (encInfo.size > 0 && muxerStarted) {
                            outBuf.position(encInfo.offset)
                            outBuf.limit(encInfo.offset + encInfo.size)
                            muxer.writeSampleData(muxVideoTrack, outBuf, encInfo)
                        }
                        encoder.releaseOutputBuffer(encIdx, false)
                        if ((encInfo.flags and MediaCodec.BUFFER_FLAG_END_OF_STREAM) != 0) {
                            encodeDone = true
                            break
                        }
                    }
                }
            }

            // 4. Copy AAC audio packets directly if passthrough enabled
            if (canPassthroughAudio && muxerStarted && muxAudioTrack >= 0) {
                extractor.unselectTrack(videoTrack)
                extractor.selectTrack(audioTrack)
                extractor.seekTo(0, MediaExtractor.SEEK_TO_CLOSEST_SYNC)

                val audioBuf = ByteBuffer.allocateDirect(256 * 1024)
                val audioInfo = MediaCodec.BufferInfo()
                while (true) {
                    if (isCancelled()) return false
                    audioBuf.clear()
                    val size = extractor.readSampleData(audioBuf, 0)
                    if (size < 0) break
                    audioInfo.offset = 0
                    audioInfo.size = size
                    audioInfo.presentationTimeUs = max(0L, extractor.sampleTime)
                    @Suppress("DEPRECATION")
                    audioInfo.flags = if ((extractor.sampleFlags and MediaExtractor.SAMPLE_FLAG_SYNC) != 0) {
                        MediaCodec.BUFFER_FLAG_KEY_FRAME
                    } else 0
                    muxer.writeSampleData(muxAudioTrack, audioBuf, audioInfo)
                    extractor.advance()
                }
            }

            muxerStarted && outMp4.exists() && outMp4.length() > 1024L
        } catch (_: Throwable) {
            runCatching { outMp4.delete() }
            false
        } finally {
            runCatching { decoder?.stop() }
            runCatching { decoder?.release() }
            runCatching { encoder?.stop() }
            runCatching { encoder?.release() }
            runCatching { muxer?.stop() }
            runCatching { muxer?.release() }
            runCatching { extractor.release() }
            runCatching { decodeSurface?.release() }
            runCatching { eglBridge?.release() }
        }
    }

    /**
     * Minimal EGL 1.4 + OpenGL ES 2.0 OES external texture renderer connecting
     * MediaCodec hardware decoder output directly to MediaCodec hardware encoder input.
     */
    private class EglSurfaceBridge(
        encoderSurface: Surface,
        private val outWidth: Int,
        private val outHeight: Int
    ) : SurfaceTexture.OnFrameAvailableListener {

        private var eglDisplay: EGLDisplay = EGL14.EGL_NO_DISPLAY
        private var eglContext: EGLContext = EGL14.EGL_NO_CONTEXT
        private var eglSurface: EGLSurface = EGL14.EGL_NO_SURFACE
        private var programId = 0
        private var textureId = 0
        private var uMvpHandle = 0
        private var uStHandle = 0
        private var aPosHandle = 0
        private var aTexHandle = 0

        private val mvpMatrix = FloatArray(16)
        private val stMatrix = FloatArray(16)
        private val frameSync = Object()
        private var frameAvailable = false

        val surfaceTexture: SurfaceTexture

        private val quadVerts: FloatBuffer = ByteBuffer.allocateDirect(20 * 4)
            .order(ByteOrder.nativeOrder())
            .asFloatBuffer().apply {
                put(
                    floatArrayOf(
                        -1f, -1f, 0f, 0f, 0f,
                        1f, -1f, 0f, 1f, 0f,
                        -1f, 1f, 0f, 0f, 1f,
                        1f, 1f, 0f, 1f, 1f
                    )
                )
                position(0)
            }

        init {
            eglDisplay = EGL14.eglGetDisplay(EGL14.EGL_DEFAULT_DISPLAY)
            val version = IntArray(2)
            if (!EGL14.eglInitialize(eglDisplay, version, 0, version, 1)) {
                throw IllegalStateException("EGL14.eglInitialize failed")
            }

            val configAttrs = intArrayOf(
                EGL14.EGL_RED_SIZE, 8,
                EGL14.EGL_GREEN_SIZE, 8,
                EGL14.EGL_BLUE_SIZE, 8,
                EGL14.EGL_ALPHA_SIZE, 8,
                EGL14.EGL_RENDERABLE_TYPE, EGL14.EGL_OPENGL_ES2_BIT,
                0x3142, 1, // EGL_RECORDABLE_ANDROID
                EGL14.EGL_NONE
            )
            val configs = arrayOfNulls<EGLConfig>(1)
            val numConfigs = IntArray(1)
            if (!EGL14.eglChooseConfig(eglDisplay, configAttrs, 0, configs, 0, 1, numConfigs, 0) || numConfigs[0] <= 0) {
                throw IllegalStateException("EGL14.eglChooseConfig failed")
            }

            val ctxAttrs = intArrayOf(EGL14.EGL_CONTEXT_CLIENT_VERSION, 2, EGL14.EGL_NONE)
            eglContext = EGL14.eglCreateContext(eglDisplay, configs[0], EGL14.EGL_NO_CONTEXT, ctxAttrs, 0)
            val surfAttrs = intArrayOf(EGL14.EGL_NONE)
            eglSurface = EGL14.eglCreateWindowSurface(eglDisplay, configs[0], encoderSurface, surfAttrs, 0)

            makeCurrent()
            setupGlPipeline()

            surfaceTexture = SurfaceTexture(textureId)
            surfaceTexture.setOnFrameAvailableListener(this)
        }

        fun makeCurrent() {
            if (!EGL14.eglMakeCurrent(eglDisplay, eglSurface, eglSurface, eglContext)) {
                throw IllegalStateException("EGL14.eglMakeCurrent failed")
            }
        }

        override fun onFrameAvailable(st: SurfaceTexture?) {
            synchronized(frameSync) {
                frameAvailable = true
                frameSync.notifyAll()
            }
        }

        fun awaitAndDrawFrame(presentationTimeNs: Long) {
            synchronized(frameSync) {
                val deadline = System.currentTimeMillis() + 2500L
                while (!frameAvailable) {
                    val waitMs = deadline - System.currentTimeMillis()
                    if (waitMs <= 0L) throw IllegalStateException("SurfaceTexture frame timeout")
                    frameSync.wait(waitMs)
                }
                frameAvailable = false
            }

            surfaceTexture.updateTexImage()
            surfaceTexture.getTransformMatrix(stMatrix)

            GLES20.glViewport(0, 0, outWidth, outHeight)
            GLES20.glClearColor(0f, 0f, 0f, 1f)
            GLES20.glClear(GLES20.GL_COLOR_BUFFER_BIT)
            GLES20.glUseProgram(programId)

            GLES20.glActiveTexture(GLES20.GL_TEXTURE0)
            GLES20.glBindTexture(GLES11Ext.GL_TEXTURE_EXTERNAL_OES, textureId)

            quadVerts.position(0)
            GLES20.glVertexAttribPointer(aPosHandle, 3, GLES20.GL_FLOAT, false, 20, quadVerts)
            GLES20.glEnableVertexAttribArray(aPosHandle)

            quadVerts.position(3)
            GLES20.glVertexAttribPointer(aTexHandle, 2, GLES20.GL_FLOAT, false, 20, quadVerts)
            GLES20.glEnableVertexAttribArray(aTexHandle)

            Matrix.setIdentityM(mvpMatrix, 0)
            GLES20.glUniformMatrix4fv(uMvpHandle, 1, false, mvpMatrix, 0)
            GLES20.glUniformMatrix4fv(uStHandle, 1, false, stMatrix, 0)

            GLES20.glDrawArrays(GLES20.GL_TRIANGLE_STRIP, 0, 4)

            EGLExt.eglPresentationTimeANDROID(eglDisplay, eglSurface, presentationTimeNs)
            EGL14.eglSwapBuffers(eglDisplay, eglSurface)
        }

        private fun setupGlPipeline() {
            val vShader = """
                uniform mat4 uMVPMatrix;
                uniform mat4 uSTMatrix;
                attribute vec4 aPosition;
                attribute vec4 aTextureCoord;
                varying vec2 vTextureCoord;
                void main() {
                    gl_Position = uMVPMatrix * aPosition;
                    vTextureCoord = (uSTMatrix * aTextureCoord).xy;
                }
            """.trimIndent()

            val fShader = """
                #extension GL_OES_EGL_image_external : require
                precision mediump float;
                varying vec2 vTextureCoord;
                uniform samplerExternalOES sTexture;
                void main() {
                    gl_FragColor = texture2D(sTexture, vTextureCoord);
                }
            """.trimIndent()

            val vs = compileShader(GLES20.GL_VERTEX_SHADER, vShader)
            val fs = compileShader(GLES20.GL_FRAGMENT_SHADER, fShader)
            programId = GLES20.glCreateProgram()
            GLES20.glAttachShader(programId, vs)
            GLES20.glAttachShader(programId, fs)
            GLES20.glLinkProgram(programId)

            aPosHandle = GLES20.glGetAttribLocation(programId, "aPosition")
            aTexHandle = GLES20.glGetAttribLocation(programId, "aTextureCoord")
            uMvpHandle = GLES20.glGetUniformLocation(programId, "uMVPMatrix")
            uStHandle = GLES20.glGetUniformLocation(programId, "uSTMatrix")

            val texIds = IntArray(1)
            GLES20.glGenTextures(1, texIds, 0)
            textureId = texIds[0]
            GLES20.glBindTexture(GLES11Ext.GL_TEXTURE_EXTERNAL_OES, textureId)
            GLES20.glTexParameteri(GLES11Ext.GL_TEXTURE_EXTERNAL_OES, GLES20.GL_TEXTURE_MIN_FILTER, GLES20.GL_LINEAR)
            GLES20.glTexParameteri(GLES11Ext.GL_TEXTURE_EXTERNAL_OES, GLES20.GL_TEXTURE_MAG_FILTER, GLES20.GL_LINEAR)
            GLES20.glTexParameteri(GLES11Ext.GL_TEXTURE_EXTERNAL_OES, GLES20.GL_TEXTURE_WRAP_S, GLES20.GL_CLAMP_TO_EDGE)
            GLES20.glTexParameteri(GLES11Ext.GL_TEXTURE_EXTERNAL_OES, GLES20.GL_TEXTURE_WRAP_T, GLES20.GL_CLAMP_TO_EDGE)
        }

        private fun compileShader(type: Int, src: String): Int {
            val id = GLES20.glCreateShader(type)
            GLES20.glShaderSource(id, src)
            GLES20.glCompileShader(id)
            return id
        }

        fun release() {
            runCatching { surfaceTexture.release() }
            if (eglDisplay != EGL14.EGL_NO_DISPLAY) {
                EGL14.eglMakeCurrent(eglDisplay, EGL14.EGL_NO_SURFACE, EGL14.EGL_NO_SURFACE, EGL14.EGL_NO_CONTEXT)
                if (eglSurface != EGL14.EGL_NO_SURFACE) EGL14.eglDestroySurface(eglDisplay, eglSurface)
                if (eglContext != EGL14.EGL_NO_CONTEXT) EGL14.eglDestroyContext(eglDisplay, eglContext)
                EGL14.eglTerminate(eglDisplay)
            }
            eglDisplay = EGL14.EGL_NO_DISPLAY
            eglContext = EGL14.EGL_NO_CONTEXT
            eglSurface = EGL14.EGL_NO_SURFACE
        }
    }
}
