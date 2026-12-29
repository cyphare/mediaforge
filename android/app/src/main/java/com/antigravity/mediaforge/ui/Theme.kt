package com.antigravity.mediaforge.ui

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color

object MfColors {
    val Bg = Color(0xFF0B0F17)
    val Surface = Color(0xFF131926)
    val Elevated = Color(0xFF1C2436)
    val Border = Color(0xFF253047)
    val Primary = Color(0xFF3B82F6)
    val PrimarySoft = Color(0xFF172542)
    val Success = Color(0xFF10B981)
    val SuccessSoft = Color(0xFF0F2E26)
    val Warning = Color(0xFFF59E0B)
    val WarningSoft = Color(0xFF332611)
    val Danger = Color(0xFFEF4444)
    val DangerSoft = Color(0xFF35181D)
    val TextPrimary = Color(0xFFF8FAFC)
    val TextSecondary = Color(0xFFCBD5E1)
    val TextMuted = Color(0xFF94A3B8)
}

private val DarkStudioScheme = darkColorScheme(
    primary = MfColors.Primary,
    onPrimary = Color.White,
    secondary = MfColors.Success,
    onSecondary = Color.White,
    background = MfColors.Bg,
    onBackground = MfColors.TextPrimary,
    surface = MfColors.Surface,
    onSurface = MfColors.TextPrimary,
    surfaceVariant = MfColors.Elevated,
    onSurfaceVariant = MfColors.TextSecondary,
    outline = MfColors.Border,
    error = MfColors.Danger,
    onError = Color.White
)

@Composable
fun MediaForgeTheme(content: @Composable () -> Unit) {
    MaterialTheme(
        colorScheme = DarkStudioScheme,
        content = content
    )
}
