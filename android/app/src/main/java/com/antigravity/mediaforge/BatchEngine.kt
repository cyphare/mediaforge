package com.antigravity.mediaforge

import android.content.Context
import android.content.Intent
import android.net.Uri
import androidx.core.content.ContextCompat
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import java.io.File
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicLong

object BatchEngine {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)

    private val _state = MutableStateFlow(BatchUiState())
    val state: StateFlow<BatchUiState> = _state.asStateFlow()

    @Volatile private var paused = false
    @Volatile private var cancelled = false
    @Volatile private var activeBatchJob: Job? = null
    private val journalLock = Any()

    private data class ResumeRecord(
        val outputUri: String,
        val outputMime: String,
        val outputBytes: Long,
        val summary: String
    )

    fun probeEngineAsync(ctx: Context) {
        scope.launch {
            val gpu = HardwareVideoTranscoder.probeHardwareEncoders()
            runCatching { FfmpegBridge.ensureInit(ctx) }
            _state.update {
                it.copy(
                    engineBadge = gpu.badgeText,
                    hasHardwareGpu = gpu.hasHardwareH264 || gpu.hasHardwareHevc
                )
            }
        }
    }

    fun updateSettings(transform: (BatchSettings) -> BatchSettings) {
        _state.update { it.copy(settings = transform(it.settings)) }
    }

    fun clearSnackbar() {
        _state.update { it.copy(snackbarMessage = null) }
    }

    fun closePreview() {
        val prev = _state.value.previewData
        _state.update { it.copy(previewData = null) }
        if (prev != null) {
            scope.launch {
                runCatching { File(prev.outputSamplePath).parentFile?.deleteRecursively() }
            }
        }
    }

    fun addUrisAsync(ctx: Context, uris: List<Uri>) {
        if (uris.isEmpty()) return
        scope.launch {
            _state.update { it.copy(isScanning = true, statusBanner = "Importing ${uris.size} items...") }
            val inspected = StorageEngine.inspectUris(ctx, uris)
            mergeNewItems(inspected)
        }
    }

    fun addFolderTreeAsync(ctx: Context, treeUri: Uri) {
        scope.launch {
            _state.update { it.copy(isScanning = true, statusBanner = "Scanning folder tree...") }
            val scanned = StorageEngine.scanFolderTree(ctx, treeUri) { cnt ->
                _state.update { it.copy(statusBanner = "Scanning folder... $cnt media files found") }
            }
            mergeNewItems(scanned)
        }
    }

    private fun mergeNewItems(incoming: List<MediaQueueItem>) {
        _state.update { st ->
            val existingKeys = HashSet<String>(st.items.size + incoming.size)
            for (x in st.items) existingKeys.add(x.uriString)
            val added = incoming.filter { existingKeys.add(it.uriString) }
            val combined = st.items + added
            st.copy(
                items = combined,
                isScanning = false,
                statusBanner = "Added ${added.size} files (${combined.size} total queued) — Ready.",
                snackbarMessage = if (added.isNotEmpty()) "Added ${added.size} media files" else "No new supported media files found"
            )
        }
    }

    fun removeItem(id: String) {
        if (_state.value.isRunning) return
        _state.update { st -> st.copy(items = st.items.filterNot { it.id == id }) }
    }

    fun clearCompleted() {
        if (_state.value.isRunning) return
        _state.update { st ->
            val kept = st.items.filter { it.status != ItemStatus.DONE && it.status != ItemStatus.SKIPPED }
            st.copy(items = kept, statusBanner = "${kept.size} files remaining in queue.")
        }
    }

    fun clearAll() {
        if (_state.value.isRunning) return
        _state.update { st ->
            st.copy(
                items = emptyList(),
                processedCount = 0,
                totalActiveCount = 0,
                totalOriginalBytes = 0L,
                totalOutputBytes = 0L,
                statusBanner = "Queue cleared — Add photos, videos, or folders to begin."
            )
        }
    }

    fun requestStartBatch(ctx: Context) {
        val st = _state.value
        if (st.isRunning) return
        if (st.items.isEmpty()) {
            _state.update { it.copy(snackbarMessage = "Add photos or videos to the queue first") }
            return
        }
        if (!st.settings.processPhotos && !st.settings.processVideos) {
            _state.update { it.copy(snackbarMessage = "Enable Photos or Videos in Settings") }
            return
        }
        val intent = Intent(ctx, BatchForegroundService::class.java).apply {
            action = BatchForegroundService.ACTION_START
        }
        ContextCompat.startForegroundService(ctx, intent)
    }

    fun togglePause() {
        if (!_state.value.isRunning) return
        paused = !paused
        if (paused) {
            FfmpegBridge.suspendActive()
            _state.update { it.copy(isPaused = true, statusBanner = "[PAUSED] Workers & encoders paused cleanly.") }
        } else {
            FfmpegBridge.resumeActive()
            _state.update { it.copy(isPaused = false, statusBanner = "Resuming batch...") }
        }
    }

    fun cancelBatch() {
        if (!_state.value.isRunning) return
        cancelled = true
        paused = false
        FfmpegBridge.killAll()
        activeBatchJob?.cancel()
        _state.update { it.copy(isPaused = false, statusBanner = "Cancelling batch...") }
    }

    fun runSamplePreviewAsync(ctx: Context, selectedId: String? = null) {
        val st = _state.value
        if (st.isRunning || st.isPreviewLoading || st.items.isEmpty()) return
        val sampleItem = st.items.firstOrNull { it.id == selectedId } ?: st.items.first()
        val settings = st.settings
        val allItems = st.items

        scope.launch {
            _state.update { it.copy(isPreviewLoading = true, statusBanner = "Rendering Sample Preview for ${sampleItem.displayName}...") }
            val prevDir = File(ctx.cacheDir, "preview_${System.nanoTime()}").apply { mkdirs() }
            val stageDir = File(prevDir, "stage").apply { mkdirs() }
            try {
                val eligible = allItems.filter {
                    (it.kind == MediaKind.PHOTO && settings.processPhotos) ||
                        (it.kind == MediaKind.VIDEO && settings.processVideos)
                }
                val totalOrig = eligible.sumOf { it.originalBytes }.coerceAtLeast(sampleItem.originalBytes)
                val targetBytes = MediaMath.computeItemTargetBytes(sampleItem, settings, totalOrig)
                val staged = StorageEngine.stageUriToCache(ctx, sampleItem.uriString, sampleItem.displayName, stageDir)

                val t0 = System.nanoTime()
                val outcome = if (sampleItem.kind == MediaKind.PHOTO) {
                    PhotoEngine.processPhoto(ctx, staged, sampleItem.displayName, targetBytes, settings, prevDir)
                } else {
                    VideoEngine.processVideo(
                        ctx, staged, sampleItem.displayName, targetBytes, settings, prevDir,
                        isPaused = { false }, isCancelled = { false }, onProgress = null
                    )
                }
                val elapsedSec = maxOf(0.05, (System.nanoTime() - t0) / 1_000_000_000.0)

                val beforeVisual: String
                val afterVisual: String
                if (sampleItem.kind == MediaKind.PHOTO) {
                    // Ensure Before visual is decodable by Android BitmapFactory (decode TIFF/PSD/JXL via FFmpeg if needed)
                    val ext = sampleItem.displayName.substringAfterLast('.', "").lowercase()
                    beforeVisual = if (ext in setOf("jpg", "jpeg", "png", "webp", "bmp", "heic", "heif")) {
                        staged.path
                    } else {
                        val bPng = File(prevDir, "before_visual.png")
                        runCatching { FfmpegBridge.decodeImageToPng(ctx, staged, bPng); bPng.path }.getOrDefault(staged.path)
                    }
                    afterVisual = outcome.outputFile.path
                } else {
                    val probe = VideoEngine.probeHybrid(ctx, staged)
                    val bFrame = File(prevDir, "before_frame.png")
                    val aFrame = File(prevDir, "after_frame.png")
                    beforeVisual = FfmpegBridge.extractPreviewFrame(ctx, staged, bFrame, probe.durationSeconds)?.path ?: ""
                    afterVisual = FfmpegBridge.extractPreviewFrame(ctx, outcome.outputFile, aFrame, probe.durationSeconds)?.path ?: ""
                }

                val ratio = if (sampleItem.originalBytes > 0L) outcome.outputBytes.toDouble() / sampleItem.originalBytes else 1.0
                val projBytes = if (settings.mode == CompressionMode.TOTAL_BATCH_BUDGET) {
                    minOf(totalOrig, settings.totalBatchBudgetBytes)
                } else {
                    (totalOrig * ratio).toLong()
                }
                val workers = if (sampleItem.kind == MediaKind.PHOTO) 3.0 else 1.0
                val projSec = (elapsedSec * maxOf(1, eligible.size)) / workers

                val data = SamplePreviewData(
                    sourceItem = sampleItem,
                    outcome = outcome,
                    beforeVisualPath = beforeVisual,
                    afterVisualPath = afterVisual,
                    outputSamplePath = outcome.outputFile.path,
                    elapsedSeconds = elapsedSec,
                    totalBatchCount = maxOf(1, eligible.size),
                    totalBatchOriginalBytes = totalOrig,
                    projectedBatchOutputBytes = projBytes,
                    projectedBatchSeconds = projSec
                )
                _state.update { it.copy(isPreviewLoading = false, previewData = data, statusBanner = "Sample Preview ready.") }
            } catch (t: Throwable) {
                runCatching { prevDir.deleteRecursively() }
                _state.update {
                    it.copy(
                        isPreviewLoading = false,
                        statusBanner = "Preview failed.",
                        snackbarMessage = "Preview failed: ${t.message ?: "Unknown error"}"
                    )
                }
            }
        }
    }

    /**
     * Executed inside BatchForegroundService so Android keeps CPU & notification alive
     * even when the user switches apps or turns off the screen.
     */
    suspend fun executeBatch(
        ctx: Context,
        onNotify: (processed: Int, total: Int, savedText: String, currentFile: String, paused: Boolean) -> Unit
    ) {
        val snapshot = _state.value
        val settings = snapshot.settings
        val allItems = snapshot.items.map {
            it.copy(
                status = ItemStatus.QUEUED,
                statusText = "Queued",
                progress = 0f,
                outputUriString = null,
                outputBytes = 0L,
                outputSummary = "",
                errorMessage = null
            )
        }

        val photos = if (settings.processPhotos) allItems.filter { it.kind == MediaKind.PHOTO } else emptyList()
        val videos = if (settings.processVideos) allItems.filter { it.kind == MediaKind.VIDEO } else emptyList()
        val totalActive = photos.size + videos.size
        if (totalActive == 0) return

        val totalEligibleOrig = photos.sumOf { it.originalBytes } + videos.sumOf { it.originalBytes }

        paused = false
        cancelled = false
        StorageEngine.resetFolderCache()

        _state.update {
            it.copy(
                items = allItems,
                isRunning = true,
                isPaused = false,
                processedCount = 0,
                totalActiveCount = totalActive,
                totalOriginalBytes = 0L,
                totalOutputBytes = 0L,
                statusBanner = "Starting batch ($totalActive files)..."
            )
        }

        val journalFile = File(ctx.filesDir, "resume_journal.tsv")
        val resumeMap = if (settings.enableCrashSafeResume) loadResumeJournal(journalFile) else emptyMap()
        val budgetTracker = if (settings.mode == CompressionMode.TOTAL_BATCH_BUDGET) {
            RollingBudgetTracker(totalEligibleOrig, settings.totalBatchBudgetBytes)
        } else null

        val batchWorkDir = File(ctx.cacheDir, "batch_${System.nanoTime()}").apply { mkdirs() }
        val stageDir = File(batchWorkDir, "stage").apply { mkdirs() }
        val outDir = File(batchWorkDir, "out").apply { mkdirs() }

        val processedCounter = AtomicInteger(0)
        val succeededCounter = AtomicInteger(0)
        val skippedCounter = AtomicInteger(0)
        val failedCounter = AtomicInteger(0)
        val aggOrig = AtomicLong(0L)
        val aggOut = AtomicLong(0L)
        val startNs = System.nanoTime()

        val photoSem = Semaphore(3)
        val videoSem = Semaphore(1)

        suspend fun processOne(item: MediaQueueItem) {
            while (paused && !cancelled) delay(150)
            if (cancelled) throw CancellationException("Batch cancelled")

            // 1. Check Crash-Safe Resume journal
            val resumeKey = makeResumeKey(item, settings)
            val prev = resumeMap[resumeKey]
            if (settings.enableCrashSafeResume && prev != null && StorageEngine.uriStillExists(ctx, prev.outputUri)) {
                updateItem(item.id) {
                    it.copy(
                        status = ItemStatus.SKIPPED,
                        statusText = "Skipped (Resume)",
                        progress = 1f,
                        outputUriString = prev.outputUri,
                        outputMime = prev.outputMime,
                        outputBytes = prev.outputBytes,
                        outputSummary = prev.summary
                    )
                }
                if (budgetTracker != null) {
                    val claimed = budgetTracker.claimBudget(item.originalBytes)
                    budgetTracker.reconcileActual(claimed, prev.outputBytes)
                }
                skippedCounter.incrementAndGet()
                val done = processedCounter.incrementAndGet()
                val oSum = aggOrig.addAndGet(item.originalBytes)
                val outSum = aggOut.addAndGet(prev.outputBytes)
                publishProgress(done, totalActive, oSum, outSum, startNs, item.displayName, onNotify)
                return
            }

            updateItem(item.id) {
                it.copy(
                    status = ItemStatus.PROCESSING,
                    statusText = if (item.kind == MediaKind.PHOTO) "Converting..." else "Encoding 0%",
                    progress = 0.03f
                )
            }

            val targetBytes = budgetTracker?.claimBudget(item.originalBytes)
                ?: MediaMath.computeItemTargetBytes(item, settings, totalEligibleOrig)

            var stagedFile: File? = null
            var encodedFile: File? = null
            try {
                stagedFile = StorageEngine.stageUriToCache(ctx, item.uriString, item.displayName, stageDir)
                val outcome = if (item.kind == MediaKind.PHOTO) {
                    PhotoEngine.processPhoto(ctx, stagedFile, item.displayName, targetBytes, settings, outDir)
                } else {
                    var lastProgTick = 0L
                    VideoEngine.processVideo(
                        ctx = ctx,
                        stagedSource = stagedFile,
                        originalName = item.displayName,
                        targetBytes = targetBytes,
                        settings = settings,
                        outTempDir = outDir,
                        isPaused = { paused },
                        isCancelled = { cancelled },
                        onProgress = { pct ->
                            val now = System.currentTimeMillis()
                            if (now - lastProgTick >= 220L || pct >= 0.99f) {
                                lastProgTick = now
                                updateItem(item.id) {
                                    it.copy(
                                        progress = pct,
                                        statusText = "Encoding ${(pct * 100f).toInt()}%"
                                    )
                                }
                            }
                        }
                    )
                }
                encodedFile = outcome.outputFile

                val publishedUri = StorageEngine.publishOutput(
                    ctx = ctx,
                    encodedFile = encodedFile,
                    item = item,
                    outputExt = outcome.outputExtension,
                    outputMime = outcome.outputMime,
                    settings = settings
                )

                budgetTracker?.reconcileActual(targetBytes, outcome.outputBytes)

                val stEnum = if (outcome.skipped) ItemStatus.SKIPPED else ItemStatus.DONE
                val stLabel = when {
                    outcome.skipped -> "Skipped"
                    outcome.usedLosslessRemux -> "Remuxed"
                    else -> "Done"
                }

                updateItem(item.id) {
                    it.copy(
                        status = stEnum,
                        statusText = stLabel,
                        progress = 1f,
                        outputUriString = publishedUri.toString(),
                        outputMime = outcome.outputMime,
                        outputBytes = outcome.outputBytes,
                        outputSummary = outcome.formatSummary
                    )
                }

                if (settings.enableCrashSafeResume) {
                    appendResumeEntry(journalFile, resumeKey, publishedUri.toString(), outcome.outputMime, outcome.outputBytes, outcome.formatSummary)
                }

                if (outcome.skipped) skippedCounter.incrementAndGet() else succeededCounter.incrementAndGet()
                val done = processedCounter.incrementAndGet()
                val oSum = aggOrig.addAndGet(outcome.originalBytes)
                val outSum = aggOut.addAndGet(outcome.outputBytes)
                publishProgress(done, totalActive, oSum, outSum, startNs, item.displayName, onNotify)
            } catch (ce: CancellationException) {
                updateItem(item.id) { it.copy(status = ItemStatus.CANCELLED, statusText = "Cancelled") }
                throw ce
            } catch (t: Throwable) {
                budgetTracker?.reconcileActual(targetBytes, 0L)
                failedCounter.incrementAndGet()
                val done = processedCounter.incrementAndGet()
                updateItem(item.id) {
                    it.copy(
                        status = ItemStatus.FAILED,
                        statusText = "Failed",
                        outputSummary = t.message ?: "Encoding error",
                        errorMessage = t.message
                    )
                }
                publishProgress(done, totalActive, aggOrig.get(), aggOut.get(), startNs, item.displayName, onNotify)
            } finally {
                runCatching { stagedFile?.delete() }
                runCatching { encodedFile?.delete() }
            }
        }

        try {
            coroutineScope {
                activeBatchJob = coroutineContext[Job]
                val photoTasks = photos.map { item ->
                    async(Dispatchers.IO) {
                        photoSem.withPermit {
                            ensureActive()
                            processOne(item)
                        }
                    }
                }
                val videoTasks = videos.map { item ->
                    async(Dispatchers.IO) {
                        videoSem.withPermit {
                            ensureActive()
                            processOne(item)
                        }
                    }
                }
                (photoTasks + videoTasks).awaitAll()
            }
        } catch (_: CancellationException) {
            // Cleanly handled
        } finally {
            activeBatchJob = null
            FfmpegBridge.killAll()
            runCatching { batchWorkDir.deleteRecursively() }

            val elapsedSec = maxOf(0.1, (System.nanoTime() - startNs) / 1_000_000_000.0)
            val oTotal = aggOrig.get()
            val outTotal = aggOut.get()
            val saved = maxOf(0L, oTotal - outTotal)
            val savedPct = if (oTotal > 0L) (saved * 100.0 / oTotal) else 0.0
            val prefix = if (cancelled) "Cancelled" else "Complete"
            val summaryBanner = String.format(
                java.util.Locale.US,
                "%s: %d done, %d skipped, %d failed in %s • %s → %s (Saved %s / %.1f%%)",
                prefix,
                succeededCounter.get(),
                skippedCounter.get(),
                failedCounter.get(),
                MediaMath.formatDuration(elapsedSec),
                MediaMath.formatBytes(oTotal),
                MediaMath.formatBytes(outTotal),
                MediaMath.formatBytes(saved),
                savedPct
            )
            _state.update {
                it.copy(
                    isRunning = false,
                    isPaused = false,
                    processedCount = processedCounter.get(),
                    totalOriginalBytes = oTotal,
                    totalOutputBytes = outTotal,
                    statusBanner = summaryBanner
                )
            }
        }
    }

    private fun publishProgress(
        done: Int,
        total: Int,
        origBytes: Long,
        outBytes: Long,
        startNs: Long,
        currentName: String,
        onNotify: (Int, Int, String, String, Boolean) -> Unit
    ) {
        val elapsed = maxOf(0.1, (System.nanoTime() - startNs) / 1_000_000_000.0)
        val eta = if (done > 0) (elapsed / done) * (total - done) else 0.0
        val saved = maxOf(0L, origBytes - outBytes)
        val savedPct = if (origBytes > 0L) (saved * 100.0 / origBytes) else 0.0
        val savedText = String.format(java.util.Locale.US, "Saved %s (%.1f%%)", MediaMath.formatBytes(saved), savedPct)

        _state.update {
            it.copy(
                processedCount = done,
                totalActiveCount = total,
                totalOriginalBytes = origBytes,
                totalOutputBytes = outBytes,
                statusBanner = "${if (paused) "[PAUSED]" else "Processing"} $done / $total • ${MediaMath.formatBytes(origBytes)} → ${MediaMath.formatBytes(outBytes)} ($savedText) • ETA ~${MediaMath.formatDuration(eta)}"
            )
        }
        onNotify(done, total, savedText, currentName, paused)
    }

    private fun updateItem(id: String, transform: (MediaQueueItem) -> MediaQueueItem) {
        _state.update { st ->
            val idx = st.items.indexOfFirst { it.id == id }
            if (idx < 0) return@update st
            val mutable = st.items.toMutableList()
            mutable[idx] = transform(mutable[idx])
            st.copy(items = mutable)
        }
    }

    private fun makeResumeKey(item: MediaQueueItem, settings: BatchSettings): String =
        "${item.uriString}|${item.originalBytes}|${item.lastModifiedMs}|${settings.outputMode.name}|${settings.customTreeUriString}"

    private fun loadResumeJournal(file: File): Map<String, ResumeRecord> {
        if (!file.exists()) return emptyMap()
        val map = HashMap<String, ResumeRecord>()
        runCatching {
            file.forEachLine { line ->
                val parts = line.split('\t')
                if (parts.size >= 5) {
                    val outBytes = parts[3].toLongOrNull() ?: return@forEachLine
                    map[parts[0]] = ResumeRecord(parts[1], parts[2], outBytes, parts[4])
                }
            }
        }
        return map
    }

    private fun appendResumeEntry(file: File, key: String, outUri: String, mime: String, outBytes: Long, summary: String) {
        synchronized(journalLock) {
            runCatching {
                val cleanSum = summary.replace('\t', ' ').replace('\n', ' ').replace('\r', ' ')
                file.appendText("$key\t$outUri\t$mime\t$outBytes\t$cleanSum\n")
            }
        }
    }
}
