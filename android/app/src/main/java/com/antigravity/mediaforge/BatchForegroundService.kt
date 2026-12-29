package com.antigravity.mediaforge

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.IBinder
import android.os.PowerManager
import androidx.core.app.NotificationCompat
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch

class BatchForegroundService : Service() {

    companion object {
        const val CHANNEL_ID = "mediaforge_batch_channel"
        const val NOTIF_ID = 4101
        const val NOTIF_DONE_ID = 4102

        const val ACTION_START = "com.antigravity.mediaforge.ACTION_START"
        const val ACTION_TOGGLE_PAUSE = "com.antigravity.mediaforge.ACTION_TOGGLE_PAUSE"
        const val ACTION_CANCEL = "com.antigravity.mediaforge.ACTION_CANCEL"
    }

    private val serviceScope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private var wakeLock: PowerManager.WakeLock? = null
    private var lastNotifyMs = 0L

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        ensureChannel()
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_TOGGLE_PAUSE -> {
                BatchEngine.togglePause()
                val st = BatchEngine.state.value
                if (st.isPaused) releaseWakeLock() else acquireWakeLock()
                updateNotification(
                    processed = st.processedCount,
                    total = st.totalActiveCount.coerceAtLeast(1),
                    savedText = if (st.isPaused) "Paused" else "Running",
                    currentFile = st.statusBanner,
                    paused = st.isPaused,
                    force = true
                )
                return START_NOT_STICKY
            }
            ACTION_CANCEL -> {
                BatchEngine.cancelBatch()
                releaseWakeLock()
                stopSelf()
                return START_NOT_STICKY
            }
            ACTION_START -> {
                val initNotif = buildProgressNotification(
                    processed = 0,
                    total = BatchEngine.state.value.items.size.coerceAtLeast(1),
                    savedText = "Starting...",
                    currentFile = "Preparing parallel workers",
                    paused = false
                )
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                    startForeground(NOTIF_ID, initNotif, ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC)
                } else {
                    startForeground(NOTIF_ID, initNotif)
                }

                acquireWakeLock()
                serviceScope.launch {
                    try {
                        BatchEngine.executeBatch(applicationContext) { done, total, savedText, curFile, isPaused ->
                            updateNotification(done, total, savedText, curFile, isPaused, force = (done == total))
                        }
                        postCompletionNotification(BatchEngine.state.value.statusBanner)
                    } finally {
                        releaseWakeLock()
                        stopForeground(STOP_FOREGROUND_REMOVE)
                        stopSelf()
                    }
                }
            }
        }
        return START_NOT_STICKY
    }

    override fun onDestroy() {
        releaseWakeLock()
        serviceScope.cancel()
        super.onDestroy()
    }

    private fun acquireWakeLock() {
        if (wakeLock?.isHeld == true) return
        runCatching {
            val pm = getSystemService(Context.POWER_SERVICE) as PowerManager
            wakeLock = pm.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "MediaForge::BatchWakeLock").apply {
                setReferenceCounted(false)
                acquire(4L * 60L * 60L * 1000L) // 4h max safety ceiling
            }
        }
    }

    private fun releaseWakeLock() {
        runCatching {
            if (wakeLock?.isHeld == true) wakeLock?.release()
        }
        wakeLock = null
    }

    private fun ensureChannel() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val mgr = getSystemService(NotificationManager::class.java) ?: return
            val channel = NotificationChannel(
                CHANNEL_ID,
                "MediaForge Batch Processing",
                NotificationManager.IMPORTANCE_LOW
            ).apply {
                description = "Shows live conversion progress, Pause/Resume, and Cancel controls"
                setShowBadge(false)
            }
            mgr.createNotificationChannel(channel)
        }
    }

    private fun updateNotification(
        processed: Int,
        total: Int,
        savedText: String,
        currentFile: String,
        paused: Boolean,
        force: Boolean = false
    ) {
        val now = System.currentTimeMillis()
        if (!force && now - lastNotifyMs < 400L) return
        lastNotifyMs = now
        val mgr = getSystemService(NotificationManager::class.java) ?: return
        mgr.notify(NOTIF_ID, buildProgressNotification(processed, total, savedText, currentFile, paused))
    }

    private fun buildProgressNotification(
        processed: Int,
        total: Int,
        savedText: String,
        currentFile: String,
        paused: Boolean
    ): Notification {
        val openIntent = PendingIntent.getActivity(
            this, 0,
            Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )
        val pauseIntent = PendingIntent.getService(
            this, 1,
            Intent(this, BatchForegroundService::class.java).setAction(ACTION_TOGGLE_PAUSE),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )
        val cancelIntent = PendingIntent.getService(
            this, 2,
            Intent(this, BatchForegroundService::class.java).setAction(ACTION_CANCEL),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )

        val title = if (paused) {
            "MediaForge Paused • $processed / $total"
        } else {
            "MediaForge • $processed / $total ($savedText)"
        }

        return NotificationCompat.Builder(this, CHANNEL_ID)
            .setSmallIcon(android.R.drawable.stat_sys_download)
            .setContentTitle(title)
            .setContentText(currentFile)
            .setContentIntent(openIntent)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setProgress(total.coerceAtLeast(1), processed.coerceIn(0, total.coerceAtLeast(1)), false)
            .addAction(0, if (paused) "Resume" else "Pause", pauseIntent)
            .addAction(0, "Cancel", cancelIntent)
            .build()
    }

    private fun postCompletionNotification(summary: String) {
        val mgr = getSystemService(NotificationManager::class.java) ?: return
        val openIntent = PendingIntent.getActivity(
            this, 3,
            Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )
        val notif = NotificationCompat.Builder(this, CHANNEL_ID)
            .setSmallIcon(android.R.drawable.stat_sys_download_done)
            .setContentTitle("MediaForge Batch Finished")
            .setContentText(summary)
            .setStyle(NotificationCompat.BigTextStyle().bigText(summary))
            .setContentIntent(openIntent)
            .setAutoCancel(true)
            .build()
        mgr.notify(NOTIF_DONE_ID, notif)
    }
}
