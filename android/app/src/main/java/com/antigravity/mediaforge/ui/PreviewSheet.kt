package com.antigravity.mediaforge.ui

import android.graphics.BitmapFactory
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.detectTransformGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import com.antigravity.mediaforge.MediaKind
import com.antigravity.mediaforge.MediaMath
import com.antigravity.mediaforge.SamplePreviewData
import com.antigravity.mediaforge.StorageEngine
import java.io.File
import java.util.Locale

@Composable
fun SamplePreviewDialog(
    data: SamplePreviewData,
    onDismiss: () -> Unit
) {
    val ctx = LocalContext.current
    val beforeBmp = remember(data.beforeVisualPath) { loadPreviewBitmap(data.beforeVisualPath) }
    val afterBmp = remember(data.afterVisualPath) { loadPreviewBitmap(data.afterVisualPath) }

    var viewMode by remember { mutableIntStateOf(0) } // 0 = Side-by-Side, 1 = Original, 2 = Output
    var scale by remember { mutableFloatStateOf(1f) }
    var offsetX by remember { mutableFloatStateOf(0f) }
    var offsetY by remember { mutableFloatStateOf(0f) }

    val deltaPct = if (data.outcome.originalBytes > 0L) {
        ((data.outcome.outputBytes - data.outcome.originalBytes).toDouble() / data.outcome.originalBytes) * 100.0
    } else 0.0
    val isSmaller = deltaPct <= 0.0

    Dialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false)
    ) {
        Surface(
            modifier = Modifier
                .fillMaxSize()
                .padding(10.dp),
            shape = RoundedCornerShape(14.dp),
            color = MfColors.Bg,
            border = BorderStroke(1.dp, MfColors.Border)
        ) {
            Column(
                modifier = Modifier
                    .fillMaxSize()
                    .padding(14.dp)
            ) {
                // Header card
                Surface(
                    shape = RoundedCornerShape(10.dp),
                    color = MfColors.Surface,
                    border = BorderStroke(1.dp, MfColors.Border),
                    modifier = Modifier.fillMaxWidth()
                ) {
                    Column(modifier = Modifier.padding(12.dp)) {
                        Row(
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.SpaceBetween,
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Text(
                                text = data.sourceItem.displayName,
                                color = MfColors.TextPrimary,
                                fontWeight = FontWeight.SemiBold,
                                fontSize = 14.sp,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                                modifier = Modifier.weight(1f)
                            )
                            Spacer(Modifier.width(8.dp))
                            Surface(
                                shape = RoundedCornerShape(6.dp),
                                color = if (isSmaller) MfColors.SuccessSoft else MfColors.WarningSoft,
                                border = BorderStroke(1.dp, if (isSmaller) MfColors.Success else MfColors.Warning)
                            ) {
                                Text(
                                    text = String.format(
                                        Locale.US, "%s → %s (%+.1f%%)",
                                        MediaMath.formatBytes(data.outcome.originalBytes),
                                        MediaMath.formatBytes(data.outcome.outputBytes),
                                        deltaPct
                                    ),
                                    color = if (isSmaller) MfColors.Success else MfColors.Warning,
                                    fontWeight = FontWeight.Bold,
                                    fontSize = 11.5.sp,
                                    modifier = Modifier.padding(horizontal = 8.dp, vertical = 4.dp)
                                )
                            }
                        }
                        Spacer(Modifier.height(4.dp))
                        Text(
                            text = String.format(
                                Locale.US,
                                "Route: %s  •  %d×%d → %d×%d  •  %.2fs",
                                data.outcome.formatSummary,
                                data.outcome.originalWidth, data.outcome.originalHeight,
                                data.outcome.outputWidth, data.outcome.outputHeight,
                                data.elapsedSeconds
                            ),
                            color = MfColors.TextMuted,
                            fontSize = 11.5.sp
                        )
                    }
                }

                Spacer(Modifier.height(8.dp))

                // View mode + zoom controls
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    modifier = Modifier.fillMaxWidth()
                ) {
                    listOf("Side-by-Side", "Original", "Converted").forEachIndexed { idx, lbl ->
                        FilterChip(
                            selected = viewMode == idx,
                            onClick = { viewMode = idx },
                            label = { Text(lbl, fontSize = 11.5.sp) },
                            colors = FilterChipDefaults.filterChipColors(
                                selectedContainerColor = MfColors.PrimarySoft,
                                selectedLabelColor = MfColors.TextPrimary,
                                containerColor = MfColors.Surface,
                                labelColor = MfColors.TextMuted
                            )
                        )
                    }
                    Spacer(Modifier.weight(1f))
                    if (scale > 1.05f) {
                        FilterChip(
                            selected = false,
                            onClick = { scale = 1f; offsetX = 0f; offsetY = 0f },
                            label = { Text("Reset Zoom", fontSize = 11.sp) }
                        )
                    }
                }

                Spacer(Modifier.height(6.dp))

                // Pinch-to-zoom visual comparison canvas over transparency checkerboard
                Box(
                    modifier = Modifier
                        .weight(1f)
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(10.dp))
                        .border(1.dp, MfColors.Border, RoundedCornerShape(10.dp))
                        .pointerInput(Unit) {
                            detectTransformGestures { _, pan, zoom, _ ->
                                val newScale = (scale * zoom).coerceIn(1f, 6f)
                                scale = newScale
                                if (newScale > 1.01f) {
                                    offsetX += pan.x
                                    offsetY += pan.y
                                } else {
                                    offsetX = 0f
                                    offsetY = 0f
                                }
                            }
                        }
                ) {
                    if (viewMode == 0) {
                        Row(modifier = Modifier.fillMaxSize()) {
                            PreviewPane(
                                label = "ORIGINAL (${MediaMath.formatBytes(data.outcome.originalBytes)})",
                                labelColor = MfColors.TextMuted,
                                bmp = beforeBmp,
                                scale = scale, offsetX = offsetX, offsetY = offsetY,
                                modifier = Modifier.weight(1f).fillMaxSize()
                            )
                            Box(Modifier.width(1.dp).fillMaxSize().background(MfColors.Border))
                            PreviewPane(
                                label = "OUTPUT .${data.outcome.outputExtension.uppercase()} (${MediaMath.formatBytes(data.outcome.outputBytes)})",
                                labelColor = MfColors.Success,
                                bmp = afterBmp,
                                scale = scale, offsetX = offsetX, offsetY = offsetY,
                                modifier = Modifier.weight(1f).fillMaxSize()
                            )
                        }
                    } else {
                        val isOrig = viewMode == 1
                        PreviewPane(
                            label = if (isOrig) "ORIGINAL (${MediaMath.formatBytes(data.outcome.originalBytes)})"
                            else "CONVERTED .${data.outcome.outputExtension.uppercase()} (${MediaMath.formatBytes(data.outcome.outputBytes)})",
                            labelColor = if (isOrig) MfColors.TextMuted else MfColors.Success,
                            bmp = if (isOrig) beforeBmp else afterBmp,
                            scale = scale, offsetX = offsetX, offsetY = offsetY,
                            modifier = Modifier.fillMaxSize()
                        )
                    }
                }

                Spacer(Modifier.height(10.dp))

                // Batch projection strip
                Surface(
                    shape = RoundedCornerShape(8.dp),
                    color = MfColors.PrimarySoft,
                    border = BorderStroke(1.dp, MfColors.Primary),
                    modifier = Modifier.fillMaxWidth()
                ) {
                    Text(
                        text = "Batch Projection (${data.totalBatchCount} files):  ${MediaMath.formatBytes(data.totalBatchOriginalBytes)} → est. ~${MediaMath.formatBytes(data.projectedBatchOutputBytes)}  •  ~${MediaMath.formatDuration(data.projectedBatchSeconds)}  •  Pinch to zoom",
                        color = MfColors.TextPrimary,
                        fontSize = 11.5.sp,
                        modifier = Modifier.padding(horizontal = 10.dp, vertical = 8.dp)
                    )
                }

                Spacer(Modifier.height(10.dp))

                Row(
                    horizontalArrangement = Arrangement.End,
                    modifier = Modifier.fillMaxWidth()
                ) {
                    OutlinedButton(
                        onClick = {
                            runCatching {
                                StorageEngine.openLocalFile(ctx, File(data.outputSamplePath), data.outcome.outputMime)
                            }
                        },
                        border = BorderStroke(1.dp, MfColors.Border)
                    ) {
                        Text(
                            if (data.sourceItem.kind == MediaKind.VIDEO) "Play Sample MP4" else "Open Sample",
                            color = MfColors.TextPrimary,
                            fontSize = 12.sp
                        )
                    }
                    Spacer(Modifier.width(8.dp))
                    Button(
                        onClick = onDismiss,
                        colors = ButtonDefaults.buttonColors(containerColor = MfColors.Primary)
                    ) {
                        Text("Close", fontSize = 12.sp)
                    }
                }
            }
        }
    }
}

@Composable
private fun PreviewPane(
    label: String,
    labelColor: Color,
    bmp: ImageBitmap?,
    scale: Float,
    offsetX: Float,
    offsetY: Float,
    modifier: Modifier
) {
    Box(modifier = modifier.clip(RoundedCornerShape(4.dp))) {
        CheckerboardBackground(Modifier.fillMaxSize())
        if (bmp != null) {
            Image(
                bitmap = bmp,
                contentDescription = label,
                contentScale = ContentScale.Fit,
                modifier = Modifier
                    .fillMaxSize()
                    .graphicsLayer(
                        scaleX = scale,
                        scaleY = scale,
                        translationX = offsetX,
                        translationY = offsetY
                    )
            )
        } else {
            Text(
                text = "Preview unavailable",
                color = MfColors.TextMuted,
                fontSize = 12.sp,
                modifier = Modifier.align(Alignment.Center)
            )
        }
        Surface(
            color = MfColors.Bg.copy(alpha = 0.82f),
            shape = RoundedCornerShape(4.dp),
            modifier = Modifier
                .align(Alignment.TopStart)
                .padding(6.dp)
        ) {
            Text(
                text = label,
                color = labelColor,
                fontSize = 10.5.sp,
                fontWeight = FontWeight.SemiBold,
                modifier = Modifier.padding(horizontal = 6.dp, vertical = 3.dp)
            )
        }
    }
}

@Composable
private fun CheckerboardBackground(modifier: Modifier) {
    Canvas(modifier = modifier) {
        val tile = 14.dp.toPx()
        val dark = Color(0xFF1A2234)
        val light = Color(0xFF263148)
        drawRect(dark)
        var y = 0f
        var row = 0
        while (y < size.height) {
            var x = if (row % 2 == 0) 0f else tile
            while (x < size.width) {
                drawRect(light, topLeft = Offset(x, y), size = Size(tile, tile))
                x += tile * 2
            }
            y += tile
            row++
        }
    }
}

private fun loadPreviewBitmap(path: String): ImageBitmap? {
    if (path.isBlank()) return null
    val f = File(path)
    if (!f.exists() || f.length() <= 0L) return null
    return runCatching {
        val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeFile(f.path, bounds)
        var sample = 1
        while (maxOf(bounds.outWidth, bounds.outHeight) / (sample * 2) >= 1200) sample *= 2
        val opts = BitmapFactory.Options().apply { inSampleSize = sample }
        BitmapFactory.decodeFile(f.path, opts)?.asImageBitmap()
    }.getOrNull()
}
