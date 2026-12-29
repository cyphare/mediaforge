package com.antigravity.mediaforge.ui

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Bolt
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.DeleteSweep
import androidx.compose.material.icons.filled.FolderOpen
import androidx.compose.material.icons.filled.InsertDriveFile
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.PhotoLibrary
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Preview
import androidx.compose.material.icons.filled.Share
import androidx.compose.material.icons.filled.Shield
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material.icons.filled.Tune
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.antigravity.mediaforge.AndroidOutputMode
import com.antigravity.mediaforge.BatchEngine
import com.antigravity.mediaforge.BatchSettings
import com.antigravity.mediaforge.BatchUiState
import com.antigravity.mediaforge.CompressionMode
import com.antigravity.mediaforge.ItemStatus
import com.antigravity.mediaforge.MediaKind
import com.antigravity.mediaforge.MediaMath
import com.antigravity.mediaforge.MediaQueueItem
import com.antigravity.mediaforge.QualityPreset
import com.antigravity.mediaforge.StorageEngine
import kotlin.math.roundToInt

@Composable
fun MediaForgeScreen(
    onPickGallery: () -> Unit,
    onPickFiles: () -> Unit,
    onPickInputFolder: () -> Unit,
    onPickCustomOutputFolder: () -> Unit,
    onStartBatch: () -> Unit
) {
    val ctx = LocalContext.current
    val state by BatchEngine.state.collectAsState()
    val snackbarHostState = remember { SnackbarHostState() }

    var activeTab by remember { mutableIntStateOf(0) } // 0 = Queue, 1 = Settings
    var activeFilter by remember { mutableStateOf("All") }
    var searchQuery by remember { mutableStateOf("") }
    var selectedItemId by remember { mutableStateOf<String?>(null) }

    LaunchedEffect(state.snackbarMessage) {
        val msg = state.snackbarMessage
        if (!msg.isNullOrBlank()) {
            snackbarHostState.showSnackbar(msg)
            BatchEngine.clearSnackbar()
        }
    }

    val previewData = state.previewData
    if (previewData != null) {
        SamplePreviewDialog(
            data = previewData,
            onDismiss = { BatchEngine.closePreview() }
        )
    }

    Scaffold(
        containerColor = MfColors.Bg,
        snackbarHost = { SnackbarHost(snackbarHostState) },
        topBar = { TopStudioHeader(state, activeTab, onSelectTab = { activeTab = it }) },
        bottomBar = {
            BottomExecutionDock(
                state = state,
                selectedItemId = selectedItemId,
                onStart = onStartBatch,
                onPauseResume = { BatchEngine.togglePause() },
                onCancel = { BatchEngine.cancelBatch() },
                onPreview = { BatchEngine.runSamplePreviewAsync(ctx, selectedItemId) }
            )
        }
    ) { innerPadding ->
        Box(
            modifier = Modifier
                .fillMaxSize()
                .padding(innerPadding)
        ) {
            if (activeTab == 0) {
                QueueTabContent(
                    state = state,
                    activeFilter = activeFilter,
                    onFilterChange = { activeFilter = it },
                    searchQuery = searchQuery,
                    onSearchChange = { searchQuery = it },
                    selectedItemId = selectedItemId,
                    onSelectItem = { selectedItemId = it },
                    onPickGallery = onPickGallery,
                    onPickFiles = onPickFiles,
                    onPickFolder = onPickInputFolder,
                    onShareCompleted = {
                        val done = state.items.filter { !it.outputUriString.isNullOrBlank() }
                        StorageEngine.shareCompletedItems(ctx, done)
                    },
                    onOpenItem = { item ->
                        val uri = item.outputUriString
                        if (!uri.isNullOrBlank()) {
                            runCatching { StorageEngine.openUri(ctx, uri, item.outputMime ?: "*/*") }
                        } else {
                            BatchEngine.runSamplePreviewAsync(ctx, item.id)
                        }
                    }
                )
            } else {
                SettingsTabContent(
                    state = state,
                    onPickCustomOutputFolder = onPickCustomOutputFolder
                )
            }
        }
    }
}

@Composable
private fun TopStudioHeader(
    state: BatchUiState,
    activeTab: Int,
    onSelectTab: (Int) -> Unit
) {
    Surface(
        color = MfColors.Surface,
        border = BorderStroke(1.dp, MfColors.Border)
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 14.dp, vertical = 10.dp)
        ) {
            Row(
                verticalAlignment = Alignment.CenterVertically,
                modifier = Modifier.fillMaxWidth()
            ) {
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = "MediaForge",
                        color = MfColors.TextPrimary,
                        fontWeight = FontWeight.Bold,
                        fontSize = 18.sp
                    )
                    Text(
                        text = "Batch Photo (JPG/PNG α) & Video (MP4) Compressor",
                        color = MfColors.TextMuted,
                        fontSize = 11.sp
                    )
                }
                Surface(
                    shape = RoundedCornerShape(14.dp),
                    color = if (state.hasHardwareGpu) MfColors.SuccessSoft else MfColors.Elevated,
                    border = BorderStroke(1.dp, if (state.hasHardwareGpu) MfColors.Success else MfColors.Border)
                ) {
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        modifier = Modifier.padding(horizontal = 8.dp, vertical = 4.dp)
                    ) {
                        Icon(
                            Icons.Filled.Bolt,
                            contentDescription = null,
                            tint = if (state.hasHardwareGpu) MfColors.Success else MfColors.Warning,
                            modifier = Modifier.size(13.dp)
                        )
                        Spacer(Modifier.width(4.dp))
                        Text(
                            text = if (state.hasHardwareGpu) "GPU + FFmpeg" else "Offline FFmpeg",
                            color = if (state.hasHardwareGpu) MfColors.Success else MfColors.TextSecondary,
                            fontSize = 10.5.sp,
                            fontWeight = FontWeight.SemiBold
                        )
                    }
                }
            }

            Spacer(Modifier.height(10.dp))

            // Two-tab segmented control
            Row(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                modifier = Modifier.fillMaxWidth()
            ) {
                val qSel = activeTab == 0
                Surface(
                    shape = RoundedCornerShape(8.dp),
                    color = if (qSel) MfColors.PrimarySoft else MfColors.Elevated,
                    border = BorderStroke(1.dp, if (qSel) MfColors.Primary else MfColors.Border),
                    modifier = Modifier
                        .weight(1f)
                        .clickable { onSelectTab(0) }
                ) {
                    Row(
                        horizontalArrangement = Arrangement.Center,
                        verticalAlignment = Alignment.CenterVertically,
                        modifier = Modifier.padding(vertical = 8.dp)
                    ) {
                        Icon(Icons.Filled.PhotoLibrary, null, tint = if (qSel) MfColors.Primary else MfColors.TextMuted, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(6.dp))
                        Text(
                            text = "Queue (${state.items.size})",
                            color = if (qSel) MfColors.TextPrimary else MfColors.TextMuted,
                            fontWeight = FontWeight.SemiBold,
                            fontSize = 12.5.sp
                        )
                    }
                }

                val sSel = activeTab == 1
                Surface(
                    shape = RoundedCornerShape(8.dp),
                    color = if (sSel) MfColors.PrimarySoft else MfColors.Elevated,
                    border = BorderStroke(1.dp, if (sSel) MfColors.Primary else MfColors.Border),
                    modifier = Modifier
                        .weight(1f)
                        .clickable { onSelectTab(1) }
                ) {
                    Row(
                        horizontalArrangement = Arrangement.Center,
                        verticalAlignment = Alignment.CenterVertically,
                        modifier = Modifier.padding(vertical = 8.dp)
                    ) {
                        Icon(Icons.Filled.Tune, null, tint = if (sSel) MfColors.Primary else MfColors.TextMuted, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(6.dp))
                        Text(
                            text = "Settings",
                            color = if (sSel) MfColors.TextPrimary else MfColors.TextMuted,
                            fontWeight = FontWeight.SemiBold,
                            fontSize = 12.5.sp
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun QueueTabContent(
    state: BatchUiState,
    activeFilter: String,
    onFilterChange: (String) -> Unit,
    searchQuery: String,
    onSearchChange: (String) -> Unit,
    selectedItemId: String?,
    onSelectItem: (String) -> Unit,
    onPickGallery: () -> Unit,
    onPickFiles: () -> Unit,
    onPickFolder: () -> Unit,
    onShareCompleted: () -> Unit,
    onOpenItem: (MediaQueueItem) -> Unit
) {
    val totalOrigBytes = remember(state.items) { state.items.sumOf { it.originalBytes } }
    val completedCount = remember(state.items) { state.items.count { !it.outputUriString.isNullOrBlank() } }

    val filtered = remember(state.items, activeFilter, searchQuery) {
        val q = searchQuery.trim()
        state.items.filter { it ->
            val matchTab = when (activeFilter) {
                "Photos" -> it.kind == MediaKind.PHOTO
                "Videos" -> it.kind == MediaKind.VIDEO
                "Done" -> it.status == ItemStatus.DONE
                "Skipped" -> it.status == ItemStatus.SKIPPED
                "Failed" -> it.status == ItemStatus.FAILED
                else -> true
            }
            val matchQuery = q.isEmpty() ||
                it.displayLocation.contains(q, ignoreCase = true) ||
                it.outputSummary.contains(q, ignoreCase = true)
            matchTab && matchQuery
        }
    }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp, vertical = 10.dp)
    ) {
        // Quick-add media buttons
        Row(
            horizontalArrangement = Arrangement.spacedBy(6.dp),
            modifier = Modifier.fillMaxWidth()
        ) {
            AddActionButton(Icons.Filled.PhotoLibrary, "Gallery", onPickGallery, Modifier.weight(1f), !state.isRunning)
            AddActionButton(Icons.Filled.InsertDriveFile, "Files", onPickFiles, Modifier.weight(1f), !state.isRunning)
            AddActionButton(Icons.Filled.FolderOpen, "Folder Tree", onPickFolder, Modifier.weight(1.1f), !state.isRunning)
        }

        if (state.items.isNotEmpty()) {
            Spacer(Modifier.height(8.dp))

            // Filter chips + Share/Clear actions
            Row(
                verticalAlignment = Alignment.CenterVertically,
                modifier = Modifier
                    .fillMaxWidth()
                    .horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(6.dp)
            ) {
                val counts = mapOf(
                    "All" to state.items.size,
                    "Photos" to state.items.count { it.kind == MediaKind.PHOTO },
                    "Videos" to state.items.count { it.kind == MediaKind.VIDEO },
                    "Done" to state.items.count { it.status == ItemStatus.DONE },
                    "Skipped" to state.items.count { it.status == ItemStatus.SKIPPED },
                    "Failed" to state.items.count { it.status == ItemStatus.FAILED }
                )
                counts.forEach { (key, count) ->
                    FilterChip(
                        selected = activeFilter == key,
                        onClick = { onFilterChange(key) },
                        label = { Text("$key ($count)", fontSize = 11.sp) },
                        colors = FilterChipDefaults.filterChipColors(
                            selectedContainerColor = MfColors.PrimarySoft,
                            selectedLabelColor = MfColors.TextPrimary,
                            containerColor = MfColors.Surface,
                            labelColor = MfColors.TextMuted
                        )
                    )
                }
            }

            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                modifier = Modifier.fillMaxWidth()
            ) {
                OutlinedTextField(
                    value = searchQuery,
                    onValueChange = onSearchChange,
                    placeholder = { Text("Search ${state.items.size} files (${MediaMath.formatBytes(totalOrigBytes)})...", fontSize = 12.sp, color = MfColors.TextMuted) },
                    singleLine = true,
                    colors = darkFieldColors(),
                    modifier = Modifier.weight(1f)
                )
                if (completedCount > 0) {
                    IconButton(onClick = onShareCompleted) {
                        Icon(Icons.Filled.Share, "Share completed", tint = MfColors.Success)
                    }
                }
                if (!state.isRunning) {
                    IconButton(onClick = { BatchEngine.clearAll() }) {
                        Icon(Icons.Filled.DeleteSweep, "Clear queue", tint = MfColors.TextMuted)
                    }
                }
            }

            Spacer(Modifier.height(8.dp))

            // Virtualized 10,000+ item queue
            LazyColumn(
                verticalArrangement = Arrangement.spacedBy(6.dp),
                contentPadding = PaddingValues(bottom = 12.dp),
                modifier = Modifier.fillMaxSize()
            ) {
                items(filtered, key = { it.id }) { item ->
                    QueueRowCard(
                        item = item,
                        targetLabel = MediaMath.describeTarget(item, state.settings, totalOrigBytes),
                        isSelected = item.id == selectedItemId,
                        canRemove = !state.isRunning,
                        onClick = {
                            onSelectItem(item.id)
                            if (!item.outputUriString.isNullOrBlank()) onOpenItem(item)
                        },
                        onRemove = { BatchEngine.removeItem(item.id) }
                    )
                }
            }
        } else {
            // Empty Drop / Picker Hero
            Spacer(Modifier.height(16.dp))
            Surface(
                shape = RoundedCornerShape(14.dp),
                color = MfColors.Surface,
                border = BorderStroke(1.dp, MfColors.Border),
                modifier = Modifier
                    .fillMaxWidth()
                    .clickable(enabled = !state.isRunning, onClick = onPickFolder)
            ) {
                Column(
                    horizontalAlignment = Alignment.CenterHorizontally,
                    modifier = Modifier.padding(24.dp)
                ) {
                    Surface(
                        shape = RoundedCornerShape(14.dp),
                        color = MfColors.PrimarySoft,
                        modifier = Modifier.size(56.dp)
                    ) {
                        Box(contentAlignment = Alignment.Center) {
                            Icon(Icons.Filled.FolderOpen, null, tint = MfColors.Primary, modifier = Modifier.size(28.dp))
                        }
                    }
                    Spacer(Modifier.height(14.dp))
                    Text(
                        text = "Convert & Compress Thousands of Files",
                        color = MfColors.TextPrimary,
                        fontWeight = FontWeight.SemiBold,
                        fontSize = 15.sp
                    )
                    Spacer(Modifier.height(6.dp))
                    Text(
                        text = "Opaque photos → JPG  •  Alpha photos → PNG (8-bit quant)\nAll videos → MP4 (Hardware GPU + FFmpeg)",
                        color = MfColors.TextMuted,
                        fontSize = 12.sp,
                        lineHeight = 18.sp
                    )
                    Spacer(Modifier.height(14.dp))
                    Surface(
                        shape = RoundedCornerShape(8.dp),
                        color = MfColors.SuccessSoft,
                        border = BorderStroke(1.dp, MfColors.Success.copy(alpha = 0.5f))
                    ) {
                        Row(
                            verticalAlignment = Alignment.CenterVertically,
                            modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp)
                        ) {
                            Icon(Icons.Filled.Shield, null, tint = MfColors.Success, modifier = Modifier.size(14.dp))
                            Spacer(Modifier.width(6.dp))
                            Text(
                                text = "100% Offline • Zero INTERNET Permission",
                                color = MfColors.Success,
                                fontSize = 11.5.sp,
                                fontWeight = FontWeight.SemiBold
                            )
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun QueueRowCard(
    item: MediaQueueItem,
    targetLabel: String,
    isSelected: Boolean,
    canRemove: Boolean,
    onClick: () -> Unit,
    onRemove: () -> Unit
) {
    val kindColor = if (item.kind == MediaKind.PHOTO) MfColors.Success else MfColors.Primary
    val statusColor = when (item.status) {
        ItemStatus.DONE -> MfColors.Success
        ItemStatus.PROCESSING -> MfColors.Primary
        ItemStatus.SKIPPED -> MfColors.Warning
        ItemStatus.FAILED -> MfColors.Danger
        else -> MfColors.TextMuted
    }
    val savingsText = if (item.outputBytes > 0L) MediaMath.formatSavingsPercent(item.originalBytes, item.outputBytes) else ""

    Surface(
        shape = RoundedCornerShape(10.dp),
        color = if (isSelected) MfColors.PrimarySoft else MfColors.Surface,
        border = BorderStroke(1.dp, if (isSelected) MfColors.Primary else MfColors.Border),
        modifier = Modifier
            .fillMaxWidth()
            .clickable(onClick = onClick)
    ) {
        Column(modifier = Modifier.padding(horizontal = 10.dp, vertical = 9.dp)) {
            Row(
                verticalAlignment = Alignment.CenterVertically,
                modifier = Modifier.fillMaxWidth()
            ) {
                Surface(
                    shape = RoundedCornerShape(4.dp),
                    color = MfColors.Elevated,
                    border = BorderStroke(1.dp, kindColor)
                ) {
                    Text(
                        text = if (item.kind == MediaKind.PHOTO) "PHOTO" else "VIDEO",
                        color = kindColor,
                        fontSize = 9.5.sp,
                        fontWeight = FontWeight.Bold,
                        modifier = Modifier.padding(horizontal = 5.dp, vertical = 2.dp)
                    )
                }
                Spacer(Modifier.width(8.dp))
                Text(
                    text = item.displayLocation,
                    color = MfColors.TextPrimary,
                    fontSize = 12.5.sp,
                    fontWeight = FontWeight.Medium,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f)
                )
                if (savingsText.isNotEmpty()) {
                    Spacer(Modifier.width(6.dp))
                    Text(
                        text = savingsText,
                        color = if (savingsText.startsWith("-")) MfColors.Success else MfColors.TextMuted,
                        fontSize = 11.5.sp,
                        fontWeight = FontWeight.Bold
                    )
                }
                if (canRemove) {
                    IconButton(onClick = onRemove, modifier = Modifier.size(24.dp)) {
                        Icon(Icons.Filled.Close, "Remove", tint = MfColors.TextMuted, modifier = Modifier.size(15.dp))
                    }
                }
            }

            Spacer(Modifier.height(4.dp))

            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween,
                modifier = Modifier.fillMaxWidth()
            ) {
                val sizeLine = if (item.outputBytes > 0L) {
                    "${MediaMath.formatBytes(item.originalBytes)} → ${MediaMath.formatBytes(item.outputBytes)}"
                } else {
                    "${MediaMath.formatBytes(item.originalBytes)} • $targetLabel"
                }
                Text(
                    text = sizeLine,
                    color = MfColors.TextSecondary,
                    fontSize = 11.sp
                )
                Text(
                    text = item.statusText,
                    color = statusColor,
                    fontSize = 11.sp,
                    fontWeight = FontWeight.SemiBold
                )
            }

            if (item.outputSummary.isNotBlank()) {
                Text(
                    text = item.outputSummary,
                    color = if (item.status == ItemStatus.FAILED) MfColors.Danger else MfColors.TextMuted,
                    fontSize = 10.5.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.padding(top = 2.dp)
                )
            }

            if (item.status == ItemStatus.PROCESSING) {
                Spacer(Modifier.height(5.dp))
                LinearProgressIndicator(
                    progress = { item.progress.coerceIn(0.02f, 1f) },
                    color = MfColors.Primary,
                    trackColor = MfColors.Elevated,
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(4.dp)
                )
            }
        }
    }
}

@Composable
private fun SettingsTabContent(
    state: BatchUiState,
    onPickCustomOutputFolder: () -> Unit
) {
    val s = state.settings
    val enabled = !state.isRunning
    val queuedOrigBytes = remember(state.items) { state.items.sumOf { it.originalBytes } }

    var photoMaxText by remember(s.photoMaxBytes) { mutableStateOf((s.photoMaxBytes / 1024L).toString()) }
    var videoMaxText by remember(s.videoMaxBytes) { mutableStateOf((s.videoMaxBytes / (1024L * 1024L)).toString()) }
    var budgetMbText by remember(s.totalBatchBudgetBytes) { mutableStateOf((s.totalBatchBudgetBytes / (1024L * 1024L)).toString()) }

    Column(
        verticalArrangement = Arrangement.spacedBy(10.dp),
        modifier = Modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState())
            .padding(horizontal = 12.dp, vertical = 10.dp)
    ) {
        // 1. Format Routing & Video Engine
        SettingsCard("1. FORMAT ROUTING & VIDEO ENGINE") {
            SettingToggle("Process Photos (Opaque → JPG, Alpha → PNG)", s.processPhotos, enabled) { v ->
                BatchEngine.updateSettings { it.copy(processPhotos = v) }
            }
            SettingToggle("Treat near-opaque noise (α ≥ 253) as JPG", s.ignoreNearOpaqueNoise, enabled && s.processPhotos) { v ->
                BatchEngine.updateSettings { it.copy(ignoreNearOpaqueNoise = v) }
            }
            HorizontalDivider(color = MfColors.Border, modifier = Modifier.padding(vertical = 4.dp))
            SettingToggle("Process Videos (All formats → MP4)", s.processVideos, enabled) { v ->
                BatchEngine.updateSettings { it.copy(processVideos = v) }
            }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                FilterChip(
                    selected = !s.useHevc,
                    enabled = enabled && s.processVideos,
                    onClick = { BatchEngine.updateSettings { it.copy(useHevc = false) } },
                    label = { Text("H.264 Universal", fontSize = 11.5.sp) }
                )
                FilterChip(
                    selected = s.useHevc,
                    enabled = enabled && s.processVideos,
                    onClick = { BatchEngine.updateSettings { it.copy(useHevc = true) } },
                    label = { Text("H.265 / HEVC (50% Smaller)", fontSize = 11.5.sp) }
                )
            }
            SettingToggle("Hardware GPU Encoding (MediaCodec + FFmpeg fallback)", s.preferHardwareGpu, enabled && s.processVideos) { v ->
                BatchEngine.updateSettings { it.copy(preferHardwareGpu = v) }
            }
            SettingToggle("Instant Lossless Remux (when H.264 & under target)", s.allowLosslessRemux, enabled && s.processVideos) { v ->
                BatchEngine.updateSettings { it.copy(allowLosslessRemux = v) }
            }
        }

        // 2. Compression Target Mode
        SettingsCard("2. COMPRESSION TARGET") {
            Row(
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                modifier = Modifier.horizontalScroll(rememberScrollState())
            ) {
                listOf(
                    CompressionMode.PERCENTAGE to "% Size",
                    CompressionMode.PER_FILE_MAX_SIZE to "Per-File Cap",
                    CompressionMode.TOTAL_BATCH_BUDGET to "Total Budget",
                    CompressionMode.SMART_QUALITY to "Smart Quality"
                ).forEach { (mode, label) ->
                    FilterChip(
                        selected = s.mode == mode,
                        enabled = enabled,
                        onClick = { BatchEngine.updateSettings { it.copy(mode = mode) } },
                        label = { Text(label, fontSize = 11.5.sp) },
                        colors = FilterChipDefaults.filterChipColors(
                            selectedContainerColor = MfColors.PrimarySoft,
                            selectedLabelColor = MfColors.TextPrimary
                        )
                    )
                }
            }

            Spacer(Modifier.height(6.dp))

            when (s.mode) {
                CompressionMode.PERCENTAGE -> {
                    Row(
                        horizontalArrangement = Arrangement.SpaceBetween,
                        modifier = Modifier.fillMaxWidth()
                    ) {
                        Text("Target size ratio", color = MfColors.TextMuted, fontSize = 12.sp)
                        Text("${s.targetPercentage}% of original", color = MfColors.Primary, fontWeight = FontWeight.Bold, fontSize = 12.sp)
                    }
                    Slider(
                        value = s.targetPercentage.toFloat(),
                        onValueChange = { v -> BatchEngine.updateSettings { it.copy(targetPercentage = (v / 5f).roundToInt() * 5) } },
                        valueRange = 10f..95f,
                        enabled = enabled,
                        colors = SliderDefaults.colors(thumbColor = MfColors.Primary, activeTrackColor = MfColors.Primary)
                    )
                }
                CompressionMode.PER_FILE_MAX_SIZE -> {
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                        OutlinedTextField(
                            value = photoMaxText,
                            onValueChange = { txt ->
                                photoMaxText = txt.filter { it.isDigit() }
                                val kb = photoMaxText.toLongOrNull()?.coerceAtLeast(10L) ?: 500L
                                BatchEngine.updateSettings { it.copy(photoMaxBytes = kb * 1024L) }
                            },
                            label = { Text("Photo Max (KB)", fontSize = 11.sp) },
                            singleLine = true,
                            enabled = enabled,
                            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                            colors = darkFieldColors(),
                            modifier = Modifier.weight(1f)
                        )
                        OutlinedTextField(
                            value = videoMaxText,
                            onValueChange = { txt ->
                                videoMaxText = txt.filter { it.isDigit() }
                                val mb = videoMaxText.toLongOrNull()?.coerceAtLeast(1L) ?: 25L
                                BatchEngine.updateSettings { it.copy(videoMaxBytes = mb * 1024L * 1024L) }
                            },
                            label = { Text("Video Max (MB)", fontSize = 11.sp) },
                            singleLine = true,
                            enabled = enabled,
                            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                            colors = darkFieldColors(),
                            modifier = Modifier.weight(1f)
                        )
                    }
                    Spacer(Modifier.height(4.dp))
                    SettingToggle("Skip re-encoding files already under cap", s.skipIfAlreadyUnderTarget, enabled) { v ->
                        BatchEngine.updateSettings { it.copy(skipIfAlreadyUnderTarget = v) }
                    }
                }
                CompressionMode.TOTAL_BATCH_BUDGET -> {
                    OutlinedTextField(
                        value = budgetMbText,
                        onValueChange = { txt ->
                            budgetMbText = txt.filter { it.isDigit() }
                            val mb = budgetMbText.toLongOrNull()?.coerceAtLeast(1L) ?: 500L
                            BatchEngine.updateSettings { it.copy(totalBatchBudgetBytes = mb * 1024L * 1024L) }
                        },
                        label = { Text("Total Batch Budget (MB)", fontSize = 11.sp) },
                        singleLine = true,
                        enabled = enabled,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                        colors = darkFieldColors(),
                        modifier = Modifier.fillMaxWidth()
                    )
                    Spacer(Modifier.height(4.dp))
                    Text(
                        text = "Queued Total: ${MediaMath.formatBytes(queuedOrigBytes)} → Target Budget: ${MediaMath.formatBytes(s.totalBatchBudgetBytes)}",
                        color = MfColors.TextMuted,
                        fontSize = 11.5.sp
                    )
                }
                CompressionMode.SMART_QUALITY -> {
                    Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        QualityPreset.values().forEach { qp ->
                            FilterChip(
                                selected = s.qualityPreset == qp,
                                enabled = enabled,
                                onClick = { BatchEngine.updateSettings { it.copy(qualityPreset = qp) } },
                                label = { Text(qp.label, fontSize = 11.5.sp) }
                            )
                        }
                    }
                }
            }
        }

        // 3. Resolution, Metadata & Resume
        SettingsCard("3. MAX RESOLUTION, METADATA & RESUME") {
            Text("Max Photo Longest Edge", color = MfColors.TextMuted, fontSize = 11.5.sp)
            Row(
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                modifier = Modifier.horizontalScroll(rememberScrollState())
            ) {
                listOf(0 to "Original", 3840 to "4K", 2560 to "2K", 1920 to "1920px", 1280 to "1280px").forEach { (px, lbl) ->
                    FilterChip(
                        selected = s.maxPhotoDimensionPx == px,
                        enabled = enabled,
                        onClick = { BatchEngine.updateSettings { it.copy(maxPhotoDimensionPx = px) } },
                        label = { Text(lbl, fontSize = 11.sp) }
                    )
                }
            }

            Spacer(Modifier.height(4.dp))
            Text("Max Video Resolution", color = MfColors.TextMuted, fontSize = 11.5.sp)
            Row(
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                modifier = Modifier.horizontalScroll(rememberScrollState())
            ) {
                listOf(0 to "Original", 2160 to "4K", 1440 to "1440p", 1080 to "1080p", 720 to "720p", 480 to "480p").forEach { (h, lbl) ->
                    FilterChip(
                        selected = s.maxVideoHeightPx == h,
                        enabled = enabled,
                        onClick = { BatchEngine.updateSettings { it.copy(maxVideoHeightPx = h) } },
                        label = { Text(lbl, fontSize = 11.sp) }
                    )
                }
            }

            HorizontalDivider(color = MfColors.Border, modifier = Modifier.padding(vertical = 4.dp))
            SettingToggle("Preserve original timestamps", s.preserveTimestamps, enabled) { v ->
                BatchEngine.updateSettings { it.copy(preserveTimestamps = v) }
            }
            SettingToggle("Strip EXIF & GPS metadata (auto-rotates first)", s.stripMetadata, enabled) { v ->
                BatchEngine.updateSettings { it.copy(stripMetadata = v) }
            }
            SettingToggle("Crash-Safe Resume (skip already completed)", s.enableCrashSafeResume, enabled) { v ->
                BatchEngine.updateSettings { it.copy(enableCrashSafeResume = v) }
            }
        }

        // 4. Output Destination
        SettingsCard("4. OUTPUT DESTINATION") {
            AndroidOutputMode.values().forEach { mode ->
                FilterChip(
                    selected = s.outputMode == mode,
                    enabled = enabled,
                    onClick = { BatchEngine.updateSettings { it.copy(outputMode = mode) } },
                    label = { Text(mode.label, fontSize = 11.5.sp) },
                    modifier = Modifier.fillMaxWidth()
                )
            }
            if (s.outputMode == AndroidOutputMode.CUSTOM_TREE_FOLDER) {
                Spacer(Modifier.height(6.dp))
                OutlinedButton(
                    onClick = onPickCustomOutputFolder,
                    enabled = enabled,
                    border = BorderStroke(1.dp, MfColors.Primary),
                    modifier = Modifier.fillMaxWidth()
                ) {
                    Icon(Icons.Filled.FolderOpen, null, tint = MfColors.Primary, modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(6.dp))
                    Text(
                        text = if (s.customTreeLabel.isNotBlank()) "Folder: ${s.customTreeLabel}" else "Choose Custom Output Folder...",
                        color = MfColors.TextPrimary,
                        fontSize = 12.sp
                    )
                }
            }
            Spacer(Modifier.height(4.dp))
            Text(
                text = "Engine: ${state.engineBadge}  •  Originals are never deleted or overwritten.",
                color = MfColors.TextMuted,
                fontSize = 11.sp
            )
        }

        Spacer(Modifier.height(16.dp))
    }
}

@Composable
private fun BottomExecutionDock(
    state: BatchUiState,
    selectedItemId: String?,
    onStart: () -> Unit,
    onPauseResume: () -> Unit,
    onCancel: () -> Unit,
    onPreview: () -> Unit
) {
    Surface(
        color = MfColors.Surface,
        border = BorderStroke(1.dp, MfColors.Border)
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 10.dp)
        ) {
            Text(
                text = state.statusBanner,
                color = MfColors.TextSecondary,
                fontSize = 11.5.sp,
                maxLines = 2,
                overflow = TextOverflow.Ellipsis
            )
            if (state.isRunning || state.isScanning || state.isPreviewLoading) {
                Spacer(Modifier.height(6.dp))
                if (state.isRunning && state.totalActiveCount > 0) {
                    val prog = (state.processedCount.toFloat() / state.totalActiveCount.toFloat()).coerceIn(0f, 1f)
                    LinearProgressIndicator(
                        progress = { prog },
                        color = if (state.isPaused) MfColors.Warning else MfColors.Primary,
                        trackColor = MfColors.Elevated,
                        modifier = Modifier
                            .fillMaxWidth()
                            .height(6.dp)
                    )
                } else {
                    LinearProgressIndicator(
                        color = MfColors.Primary,
                        trackColor = MfColors.Elevated,
                        modifier = Modifier
                            .fillMaxWidth()
                            .height(6.dp)
                    )
                }
            }

            Spacer(Modifier.height(8.dp))

            Row(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
                modifier = Modifier.fillMaxWidth()
            ) {
                if (!state.isRunning) {
                    OutlinedButton(
                        onClick = onPreview,
                        enabled = state.items.isNotEmpty() && !state.isPreviewLoading,
                        border = BorderStroke(1.dp, MfColors.Border),
                        modifier = Modifier.weight(1f)
                    ) {
                        Icon(Icons.Filled.Preview, null, tint = MfColors.Primary, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(5.dp))
                        Text(
                            text = if (state.isPreviewLoading) "Rendering..." else "Sample Preview",
                            color = MfColors.TextPrimary,
                            fontSize = 12.sp
                        )
                    }
                    Button(
                        onClick = onStart,
                        enabled = state.items.isNotEmpty() && !state.isScanning,
                        colors = ButtonDefaults.buttonColors(containerColor = MfColors.Primary),
                        modifier = Modifier.weight(1.25f)
                    ) {
                        Icon(Icons.Filled.PlayArrow, null, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(5.dp))
                        Text("Start Batch", fontWeight = FontWeight.SemiBold, fontSize = 12.5.sp)
                    }
                } else {
                    OutlinedButton(
                        onClick = onPauseResume,
                        border = BorderStroke(1.dp, if (state.isPaused) MfColors.Warning else MfColors.Border),
                        modifier = Modifier.weight(1f)
                    ) {
                        Icon(
                            if (state.isPaused) Icons.Filled.PlayArrow else Icons.Filled.Pause,
                            null,
                            tint = if (state.isPaused) MfColors.Warning else MfColors.TextPrimary,
                            modifier = Modifier.size(16.dp)
                        )
                        Spacer(Modifier.width(5.dp))
                        Text(
                            if (state.isPaused) "Resume" else "Pause",
                            color = if (state.isPaused) MfColors.Warning else MfColors.TextPrimary,
                            fontSize = 12.sp
                        )
                    }
                    Button(
                        onClick = onCancel,
                        colors = ButtonDefaults.buttonColors(containerColor = MfColors.Danger),
                        modifier = Modifier.weight(1f)
                    ) {
                        Icon(Icons.Filled.Stop, null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(5.dp))
                        Text("Cancel", fontWeight = FontWeight.SemiBold, fontSize = 12.sp)
                    }
                }
            }
        }
    }
}

@Composable
private fun AddActionButton(
    icon: androidx.compose.ui.graphics.vector.ImageVector,
    label: String,
    onClick: () -> Unit,
    modifier: Modifier,
    enabled: Boolean
) {
    OutlinedButton(
        onClick = onClick,
        enabled = enabled,
        border = BorderStroke(1.dp, MfColors.Border),
        contentPadding = PaddingValues(horizontal = 8.dp, vertical = 8.dp),
        colors = ButtonDefaults.outlinedButtonColors(containerColor = MfColors.Elevated),
        modifier = modifier
    ) {
        Icon(icon, null, tint = MfColors.Primary, modifier = Modifier.size(15.dp))
        Spacer(Modifier.width(4.dp))
        Text(label, color = MfColors.TextPrimary, fontSize = 11.5.sp, maxLines = 1)
    }
}

@Composable
private fun SettingsCard(title: String, content: @Composable () -> Unit) {
    Surface(
        shape = RoundedCornerShape(12.dp),
        color = MfColors.Surface,
        border = BorderStroke(1.dp, MfColors.Border),
        modifier = Modifier.fillMaxWidth()
    ) {
        Column(modifier = Modifier.padding(12.dp)) {
            Text(
                text = title,
                color = MfColors.TextMuted,
                fontSize = 10.5.sp,
                fontWeight = FontWeight.Bold,
                letterSpacing = 0.6.sp
            )
            Spacer(Modifier.height(8.dp))
            content()
        }
    }
}

@Composable
private fun SettingToggle(
    label: String,
    checked: Boolean,
    enabled: Boolean,
    onCheckedChange: (Boolean) -> Unit
) {
    Row(
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween,
        modifier = Modifier
            .fillMaxWidth()
            .padding(vertical = 2.dp)
    ) {
        Text(
            text = label,
            color = if (enabled) MfColors.TextPrimary else MfColors.TextMuted,
            fontSize = 12.sp,
            modifier = Modifier.weight(1f).padding(end = 8.dp)
        )
        Switch(
            checked = checked,
            enabled = enabled,
            onCheckedChange = onCheckedChange,
            colors = SwitchDefaults.colors(
                checkedThumbColor = Color.White,
                checkedTrackColor = MfColors.Primary,
                uncheckedTrackColor = MfColors.Elevated
            )
        )
    }
}

@Composable
private fun darkFieldColors() = OutlinedTextFieldDefaults.colors(
    focusedBorderColor = MfColors.Primary,
    unfocusedBorderColor = MfColors.Border,
    focusedTextColor = MfColors.TextPrimary,
    unfocusedTextColor = MfColors.TextPrimary,
    focusedContainerColor = MfColors.Bg,
    unfocusedContainerColor = MfColors.Bg,
    focusedLabelColor = MfColors.Primary,
    unfocusedLabelColor = MfColors.TextMuted
)
