package com.antigravity.mediaforge

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.content.ContextCompat
import com.antigravity.mediaforge.ui.MediaForgeScreen
import com.antigravity.mediaforge.ui.MediaForgeTheme

class MainActivity : ComponentActivity() {

    private val pickGalleryLauncher = registerForActivityResult(
        ActivityResultContracts.PickMultipleVisualMedia(500)
    ) { uris ->
        if (uris.isNotEmpty()) BatchEngine.addUrisAsync(applicationContext, uris)
    }

    private val pickFilesLauncher = registerForActivityResult(
        ActivityResultContracts.OpenMultipleDocuments()
    ) { uris ->
        if (uris.isNotEmpty()) BatchEngine.addUrisAsync(applicationContext, uris)
    }

    private val pickInputFolderLauncher = registerForActivityResult(
        ActivityResultContracts.OpenDocumentTree()
    ) { uri ->
        if (uri != null) BatchEngine.addFolderTreeAsync(applicationContext, uri)
    }

    private val pickCustomOutputFolderLauncher = registerForActivityResult(
        ActivityResultContracts.OpenDocumentTree()
    ) { uri ->
        if (uri != null) {
            runCatching {
                contentResolver.takePersistableUriPermission(
                    uri,
                    Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION
                )
            }
            val label = StorageEngine.treeDisplayLabel(uri)
            BatchEngine.updateSettings {
                it.copy(
                    outputMode = AndroidOutputMode.CUSTOM_TREE_FOLDER,
                    customTreeUriString = uri.toString(),
                    customTreeLabel = label
                )
            }
        }
    }

    private val notificationPermLauncher = registerForActivityResult(
        ActivityResultContracts.RequestPermission()
    ) { _ ->
        // Start foreground batch regardless so users who decline notifications still run cleanly
        BatchEngine.requestStartBatch(applicationContext)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        BatchEngine.probeEngineAsync(applicationContext)
        handleIncomingShareIntent(intent)

        setContent {
            MediaForgeTheme {
                MediaForgeScreen(
                    onPickGallery = {
                        pickGalleryLauncher.launch(
                            PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageAndVideo)
                        )
                    },
                    onPickFiles = {
                        pickFilesLauncher.launch(arrayOf("image/*", "video/*", "*/*"))
                    },
                    onPickInputFolder = {
                        pickInputFolderLauncher.launch(null)
                    },
                    onPickCustomOutputFolder = {
                        pickCustomOutputFolderLauncher.launch(null)
                    },
                    onStartBatch = {
                        startBatchWithPermissions()
                    }
                )
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handleIncomingShareIntent(intent)
    }

    private fun startBatchWithPermissions() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            val granted = ContextCompat.checkSelfPermission(
                this, Manifest.permission.POST_NOTIFICATIONS
            ) == PackageManager.PERMISSION_GRANTED
            if (!granted) {
                notificationPermLauncher.launch(Manifest.permission.POST_NOTIFICATIONS)
                return
            }
        }
        BatchEngine.requestStartBatch(applicationContext)
    }

    private fun handleIncomingShareIntent(intent: Intent?) {
        if (intent == null) return
        val collected = LinkedHashSet<Uri>()

        when (intent.action) {
            Intent.ACTION_SEND -> {
                @Suppress("DEPRECATION")
                val u: Uri? = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                    intent.getParcelableExtra(Intent.EXTRA_STREAM, Uri::class.java)
                } else {
                    intent.getParcelableExtra(Intent.EXTRA_STREAM)
                }
                if (u != null) collected.add(u)
            }
            Intent.ACTION_SEND_MULTIPLE -> {
                @Suppress("DEPRECATION")
                val list: ArrayList<Uri>? = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                    intent.getParcelableArrayListExtra(Intent.EXTRA_STREAM, Uri::class.java)
                } else {
                    intent.getParcelableArrayListExtra(Intent.EXTRA_STREAM)
                }
                if (list != null) collected.addAll(list)
            }
        }

        val clip = intent.clipData
        if (clip != null) {
            for (i in 0 until clip.itemCount) {
                clip.getItemAt(i).uri?.let { collected.add(it) }
            }
        }

        if (collected.isNotEmpty()) {
            BatchEngine.addUrisAsync(applicationContext, collected.toList())
        }
    }
}
