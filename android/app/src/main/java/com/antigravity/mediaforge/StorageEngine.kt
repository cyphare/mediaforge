package com.antigravity.mediaforge

import android.content.ContentValues
import android.content.Context
import android.content.Intent
import android.media.MediaScannerConnection
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.DocumentsContract
import android.provider.MediaStore
import android.provider.OpenableColumns
import androidx.annotation.RequiresApi
import androidx.core.content.FileProvider
import java.io.File
import java.util.ArrayDeque
import java.util.UUID
import java.util.concurrent.ConcurrentHashMap

object StorageEngine {

    private val folderCache = ConcurrentHashMap<String, String>()
    private val folderLock = Any()

    fun resetFolderCache() {
        folderCache.clear()
    }

    fun treeDisplayLabel(treeUri: Uri): String {
        val docId = runCatching { DocumentsContract.getTreeDocumentId(treeUri) }.getOrNull()
        if (!docId.isNullOrBlank()) {
            val cleaned = docId.substringAfter(':', docId).trim('/')
            if (cleaned.isNotEmpty()) return cleaned
        }
        return treeUri.lastPathSegment?.substringAfterLast(':') ?: "Selected Folder"
    }

    fun inspectUris(ctx: Context, uris: List<Uri>): List<MediaQueueItem> {
        val out = ArrayList<MediaQueueItem>(uris.size)
        val resolver = ctx.contentResolver
        for (uri in uris) {
            runCatching {
                resolver.takePersistableUriPermission(uri, Intent.FLAG_GRANT_READ_URI_PERMISSION)
            }
            var name = ""
            var size = 0L
            var lastMod = 0L
            runCatching {
                resolver.query(
                    uri,
                    arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE, DocumentsContract.Document.COLUMN_LAST_MODIFIED),
                    null, null, null
                )?.use { c ->
                    if (c.moveToFirst()) {
                        val nIdx = c.getColumnIndex(OpenableColumns.DISPLAY_NAME)
                        val sIdx = c.getColumnIndex(OpenableColumns.SIZE)
                        val mIdx = c.getColumnIndex(DocumentsContract.Document.COLUMN_LAST_MODIFIED)
                        if (nIdx >= 0 && !c.isNull(nIdx)) name = c.getString(nIdx)
                        if (sIdx >= 0 && !c.isNull(sIdx)) size = c.getLong(sIdx)
                        if (mIdx >= 0 && !c.isNull(mIdx)) lastMod = c.getLong(mIdx)
                    }
                }
            }
            if (name.isBlank()) {
                name = uri.lastPathSegment?.substringAfterLast('/')?.substringAfterLast(':') ?: "media_${System.nanoTime()}"
            }
            if (size <= 0L) {
                size = runCatching {
                    resolver.openAssetFileDescriptor(uri, "r")?.use { it.length } ?: 0L
                }.getOrDefault(0L)
            }
            val mime = resolver.getType(uri).orEmpty()
            val kind = classifyMedia(name, mime) ?: continue
            out.add(
                MediaQueueItem(
                    id = UUID.randomUUID().toString(),
                    uriString = uri.toString(),
                    displayName = name,
                    relativePath = "",
                    kind = kind,
                    originalBytes = size,
                    lastModifiedMs = lastMod
                )
            )
        }
        return out
    }

    /**
     * High-throughput recursive SAF folder scanner using direct DocumentsContract cursors
     * (single query per directory — scans thousands of nested files in milliseconds).
     */
    fun scanFolderTree(
        ctx: Context,
        treeUri: Uri,
        onCountUpdate: ((Int) -> Unit)? = null
    ): List<MediaQueueItem> {
        runCatching {
            ctx.contentResolver.takePersistableUriPermission(
                treeUri,
                Intent.FLAG_GRANT_READ_URI_PERMISSION
            )
        }
        val resolver = ctx.contentResolver
        val rootDocId = DocumentsContract.getTreeDocumentId(treeUri)
        val projection = arrayOf(
            DocumentsContract.Document.COLUMN_DOCUMENT_ID,
            DocumentsContract.Document.COLUMN_DISPLAY_NAME,
            DocumentsContract.Document.COLUMN_MIME_TYPE,
            DocumentsContract.Document.COLUMN_SIZE,
            DocumentsContract.Document.COLUMN_LAST_MODIFIED
        )

        val discovered = ArrayList<MediaQueueItem>(256)
        val queue = ArrayDeque<Pair<String, String>>()
        queue.add(rootDocId to "")

        while (queue.isNotEmpty()) {
            val (parentDocId, relPath) = queue.removeFirst()
            val childrenUri = DocumentsContract.buildChildDocumentsUriUsingTree(treeUri, parentDocId)

            runCatching {
                resolver.query(childrenUri, projection, null, null, null)?.use { c ->
                    val idIdx = c.getColumnIndex(DocumentsContract.Document.COLUMN_DOCUMENT_ID)
                    val nameIdx = c.getColumnIndex(DocumentsContract.Document.COLUMN_DISPLAY_NAME)
                    val mimeIdx = c.getColumnIndex(DocumentsContract.Document.COLUMN_MIME_TYPE)
                    val sizeIdx = c.getColumnIndex(DocumentsContract.Document.COLUMN_SIZE)
                    val modIdx = c.getColumnIndex(DocumentsContract.Document.COLUMN_LAST_MODIFIED)

                    while (c.moveToNext()) {
                        val docId = if (idIdx >= 0 && !c.isNull(idIdx)) c.getString(idIdx) else continue
                        val name = if (nameIdx >= 0 && !c.isNull(nameIdx)) c.getString(nameIdx) else continue
                        val mime = if (mimeIdx >= 0 && !c.isNull(mimeIdx)) c.getString(mimeIdx) else ""

                        if (name.startsWith(".") || name.contains(".mediaforge.")) continue

                        if (mime == DocumentsContract.Document.MIME_TYPE_DIR) {
                            val nextRel = if (relPath.isEmpty()) name else "$relPath/$name"
                            queue.add(docId to nextRel)
                            continue
                        }

                        val kind = classifyMedia(name, mime) ?: continue
                        val size = if (sizeIdx >= 0 && !c.isNull(sizeIdx)) c.getLong(sizeIdx) else 0L
                        val lastMod = if (modIdx >= 0 && !c.isNull(modIdx)) c.getLong(modIdx) else 0L
                        if (size <= 0L) continue

                        val docUri = DocumentsContract.buildDocumentUriUsingTree(treeUri, docId)
                        discovered.add(
                            MediaQueueItem(
                                id = UUID.randomUUID().toString(),
                                uriString = docUri.toString(),
                                displayName = name,
                                relativePath = relPath,
                                kind = kind,
                                originalBytes = size,
                                lastModifiedMs = lastMod
                            )
                        )
                        if (discovered.size % 100 == 0) {
                            onCountUpdate?.invoke(discovered.size)
                        }
                    }
                }
            }
        }
        onCountUpdate?.invoke(discovered.size)
        return discovered
    }

    fun classifyMedia(displayName: String, mime: String): MediaKind? {
        val ext = displayName.substringAfterLast('.', "").lowercase()
        if (VideoEngine.isVideoExt(ext)) return MediaKind.VIDEO
        if (PhotoEngine.isPhotoExt(ext)) return MediaKind.PHOTO
        val m = mime.lowercase()
        if (m.startsWith("video/")) return MediaKind.VIDEO
        if (m.startsWith("image/")) return MediaKind.PHOTO
        return null
    }

    fun stageUriToCache(ctx: Context, uriString: String, displayName: String, stageDir: File): File {
        if (!stageDir.exists()) stageDir.mkdirs()
        val safeName = sanitizeName(displayName).ifBlank { "input.bin" }
        val target = File(stageDir, "${System.nanoTime()}_$safeName")
        val uri = Uri.parse(uriString)
        ctx.contentResolver.openInputStream(uri)?.use { inp ->
            target.outputStream().use { out -> inp.copyTo(out, 64 * 1024) }
        } ?: throw IllegalStateException("Cannot read source file \"$displayName\"")
        return target
    }

    /**
     * Publishes an encoded output file to the user's chosen destination (Gallery MediaStore,
     * Downloads/MediaForge, or Custom SAF Folder mirroring relative subfolders).
     */
    fun publishOutput(
        ctx: Context,
        encodedFile: File,
        item: MediaQueueItem,
        outputExt: String,
        outputMime: String,
        settings: BatchSettings
    ): Uri {
        val cleanStem = sanitizeName(item.displayName.substringBeforeLast('.', item.displayName)).ifBlank { "MediaForge" }
        val finalFileName = "$cleanStem.${outputExt.trimStart('.').lowercase()}"
        val cleanRel = sanitizeRelativePath(item.relativePath)

        return when (settings.outputMode) {
            AndroidOutputMode.CUSTOM_TREE_FOLDER -> {
                if (settings.customTreeUriString.isNotBlank()) {
                    publishToCustomTree(ctx, encodedFile, Uri.parse(settings.customTreeUriString), cleanRel, finalFileName, outputMime)
                } else {
                    publishToGalleryMediaStore(ctx, encodedFile, item, cleanRel, finalFileName, outputMime, settings)
                }
            }
            AndroidOutputMode.DOWNLOADS_FOLDER -> {
                publishToDownloads(ctx, encodedFile, item, cleanRel, finalFileName, outputMime, settings)
            }
            AndroidOutputMode.GALLERY_MEDIASTORE -> {
                publishToGalleryMediaStore(ctx, encodedFile, item, cleanRel, finalFileName, outputMime, settings)
            }
        }
    }

    private fun publishToGalleryMediaStore(
        ctx: Context,
        encodedFile: File,
        item: MediaQueueItem,
        cleanRel: String,
        finalFileName: String,
        mime: String,
        settings: BatchSettings
    ): Uri {
        val isVideo = mime.startsWith("video/")
        val baseDir = if (isVideo) Environment.DIRECTORY_MOVIES else Environment.DIRECTORY_PICTURES
        val subPath = if (cleanRel.isEmpty()) "$baseDir/MediaForge" else "$baseDir/MediaForge/$cleanRel"

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            val collection = if (isVideo) {
                MediaStore.Video.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY)
            } else {
                MediaStore.Images.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY)
            }
            return insertIntoMediaStoreApi29(ctx, collection, subPath, finalFileName, mime, encodedFile, item, settings)
        } else {
            @Suppress("DEPRECATION")
            val pubBase = Environment.getExternalStoragePublicDirectory(baseDir)
            val destDir = File(pubBase, if (cleanRel.isEmpty()) "MediaForge" else "MediaForge/$cleanRel")
            return writeLegacyPublicFile(ctx, destDir, finalFileName, mime, encodedFile, item, settings)
        }
    }

    private fun publishToDownloads(
        ctx: Context,
        encodedFile: File,
        item: MediaQueueItem,
        cleanRel: String,
        finalFileName: String,
        mime: String,
        settings: BatchSettings
    ): Uri {
        val subPath = if (cleanRel.isEmpty()) "${Environment.DIRECTORY_DOWNLOADS}/MediaForge"
        else "${Environment.DIRECTORY_DOWNLOADS}/MediaForge/$cleanRel"

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            return insertIntoMediaStoreApi29(
                ctx,
                MediaStore.Downloads.EXTERNAL_CONTENT_URI,
                subPath,
                finalFileName,
                mime,
                encodedFile,
                item,
                settings
            )
        } else {
            @Suppress("DEPRECATION")
            val pubBase = Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS)
            val destDir = File(pubBase, if (cleanRel.isEmpty()) "MediaForge" else "MediaForge/$cleanRel")
            return writeLegacyPublicFile(ctx, destDir, finalFileName, mime, encodedFile, item, settings)
        }
    }

    @RequiresApi(Build.VERSION_CODES.Q)
    private fun insertIntoMediaStoreApi29(
        ctx: Context,
        collection: Uri,
        relativePath: String,
        displayName: String,
        mime: String,
        sourceFile: File,
        item: MediaQueueItem,
        settings: BatchSettings
    ): Uri {
        val resolver = ctx.contentResolver
        val cv = ContentValues().apply {
            put(MediaStore.MediaColumns.DISPLAY_NAME, displayName)
            put(MediaStore.MediaColumns.MIME_TYPE, mime)
            put(MediaStore.MediaColumns.RELATIVE_PATH, "$relativePath/")
            put(MediaStore.MediaColumns.IS_PENDING, 1)
            if (settings.preserveTimestamps && item.lastModifiedMs > 0L) {
                put(MediaStore.MediaColumns.DATE_MODIFIED, item.lastModifiedMs / 1000L)
            }
        }
        val uri = resolver.insert(collection, cv)
            ?: throw IllegalStateException("MediaStore failed to create \"$displayName\"")
        try {
            resolver.openOutputStream(uri)?.use { out ->
                sourceFile.inputStream().use { inp -> inp.copyTo(out, 64 * 1024) }
            } ?: throw IllegalStateException("Could not open MediaStore stream")
            val finishCv = ContentValues().apply {
                put(MediaStore.MediaColumns.IS_PENDING, 0)
            }
            resolver.update(uri, finishCv, null, null)
            return uri
        } catch (e: Throwable) {
            runCatching { resolver.delete(uri, null, null) }
            throw e
        }
    }

    private fun writeLegacyPublicFile(
        ctx: Context,
        destDir: File,
        fileName: String,
        mime: String,
        sourceFile: File,
        item: MediaQueueItem,
        settings: BatchSettings
    ): Uri {
        if (!destDir.exists()) destDir.mkdirs()
        val stem = fileName.substringBeforeLast('.', fileName)
        val ext = fileName.substringAfterLast('.', "")
        var dest = File(destDir, fileName)
        var counter = 2
        while (dest.exists() && counter < 999) {
            dest = File(destDir, "$stem ($counter).$ext")
            counter++
        }
        sourceFile.copyTo(dest, overwrite = true)
        if (settings.preserveTimestamps && item.lastModifiedMs > 0L) {
            runCatching { dest.setLastModified(item.lastModifiedMs) }
        }
        MediaScannerConnection.scanFile(ctx, arrayOf(dest.path), arrayOf(mime), null)
        return FileProvider.getUriForFile(ctx, "${ctx.packageName}.fileprovider", dest)
    }

    private fun publishToCustomTree(
        ctx: Context,
        encodedFile: File,
        treeUri: Uri,
        cleanRel: String,
        finalFileName: String,
        mime: String
    ): Uri {
        val resolver = ctx.contentResolver
        var currentDocId = DocumentsContract.getTreeDocumentId(treeUri)
        if (cleanRel.isNotEmpty()) {
            val segments = cleanRel.split('/').filter { it.isNotBlank() }
            var runningKey = treeUri.toString()
            for (seg in segments) {
                runningKey = "$runningKey/$seg"
                currentDocId = folderCache[runningKey] ?: synchronized(folderLock) {
                    folderCache[runningKey] ?: findOrCreateSubdir(ctx, treeUri, currentDocId, seg).also {
                        folderCache[runningKey] = it
                    }
                }
            }
        }
        val parentUri = DocumentsContract.buildDocumentUriUsingTree(treeUri, currentDocId)
        val createdUri = DocumentsContract.createDocument(resolver, parentUri, mime, finalFileName)
            ?: throw IllegalStateException("Could not create \"$finalFileName\" in selected folder")
        resolver.openOutputStream(createdUri)?.use { out ->
            encodedFile.inputStream().use { inp -> inp.copyTo(out, 64 * 1024) }
        } ?: throw IllegalStateException("Could not write \"$finalFileName\"")
        return createdUri
    }

    private fun findOrCreateSubdir(ctx: Context, treeUri: Uri, parentDocId: String, dirName: String): String {
        val resolver = ctx.contentResolver
        val childrenUri = DocumentsContract.buildChildDocumentsUriUsingTree(treeUri, parentDocId)
        val proj = arrayOf(
            DocumentsContract.Document.COLUMN_DOCUMENT_ID,
            DocumentsContract.Document.COLUMN_DISPLAY_NAME,
            DocumentsContract.Document.COLUMN_MIME_TYPE
        )
        runCatching {
            resolver.query(childrenUri, proj, null, null, null)?.use { c ->
                while (c.moveToNext()) {
                    val mime = c.getString(2) ?: ""
                    val name = c.getString(1) ?: ""
                    if (mime == DocumentsContract.Document.MIME_TYPE_DIR && name.equals(dirName, ignoreCase = true)) {
                        return c.getString(0)
                    }
                }
            }
        }
        val parentUri = DocumentsContract.buildDocumentUriUsingTree(treeUri, parentDocId)
        val created = DocumentsContract.createDocument(resolver, parentUri, DocumentsContract.Document.MIME_TYPE_DIR, dirName)
            ?: throw IllegalStateException("Could not create subfolder \"$dirName\"")
        return DocumentsContract.getDocumentId(created)
    }

    fun uriStillExists(ctx: Context, uriString: String?): Boolean {
        if (uriString.isNullOrBlank()) return false
        return runCatching {
            val uri = Uri.parse(uriString)
            ctx.contentResolver.openAssetFileDescriptor(uri, "r")?.use { it.length != 0L } ?: false
        }.getOrDefault(false)
    }

    fun openUri(ctx: Context, uriString: String, mime: String) {
        val uri = Uri.parse(uriString)
        val intent = Intent(Intent.ACTION_VIEW).apply {
            setDataAndType(uri, mime.ifBlank { "*/*" })
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
        }
        ctx.startActivity(Intent.createChooser(intent, "Open converted file").addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    }

    fun openLocalFile(ctx: Context, file: File, mime: String) {
        val uri = FileProvider.getUriForFile(ctx, "${ctx.packageName}.fileprovider", file)
        openUri(ctx, uri.toString(), mime)
    }

    fun shareCompletedItems(ctx: Context, completed: List<MediaQueueItem>) {
        val uris = ArrayList<Uri>(completed.size)
        for (it in completed) {
            val u = it.outputUriString ?: continue
            uris.add(Uri.parse(u))
        }
        if (uris.isEmpty()) return

        val intent = if (uris.size == 1) {
            Intent(Intent.ACTION_SEND).apply {
                type = completed.firstOrNull()?.outputMime ?: "*/*"
                putExtra(Intent.EXTRA_STREAM, uris[0])
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            }
        } else {
            Intent(Intent.ACTION_SEND_MULTIPLE).apply {
                type = "*/*"
                putParcelableArrayListExtra(Intent.EXTRA_STREAM, uris)
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            }
        }
        ctx.startActivity(Intent.createChooser(intent, "Share converted media").addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    }

    private fun sanitizeName(name: String): String =
        name.replace(Regex("""[\\/:*?"<>|]"""), "_").trim()

    private fun sanitizeRelativePath(rel: String): String =
        rel.replace('\\', '/')
            .split('/')
            .map { sanitizeName(it) }
            .filter { it.isNotEmpty() && it != "." && it != ".." }
            .joinToString("/")
}
