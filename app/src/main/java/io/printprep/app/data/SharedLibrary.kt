package io.printprep.app.data

import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.Uri
import android.provider.OpenableColumns
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.google.android.gms.auth.api.identity.AuthorizationRequest
import com.google.android.gms.auth.api.identity.AuthorizationResult
import com.google.android.gms.auth.api.identity.Identity
import com.google.android.gms.common.api.Scope
import com.google.android.gms.tasks.Task
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import java.time.Instant
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

/** A photo or PDF in the shared library. */
data class LibraryFile(
    val id: String,
    val name: String,
    val mimeType: String,
    val size: Long?,
    val created: Instant?,
    val thumbnailLink: String?,
    /** "android" or "windows": which app put it there. */
    val from: String?,
) {
    val isPdf: Boolean get() = mimeType == "application/pdf" || name.endsWith(".pdf", ignoreCase = true)
}

/**
 * The shared PrintPrep library in the user's Google Drive, the same one the Windows app uses: a
 * folder called "PrintPrep Library" holding the original files exactly as added from the phone or
 * a PC. Both apps sign in to the same Google account with the drive.file scope and belong to the
 * same Google Cloud project, so they see the same folder and files, and nothing else in the Drive.
 *
 * Keep the folder name and appProperties in step with
 * windows/src/PrintPrep.Core/Storage/DriveLibrary.cs.
 */
class DriveLibrary(private val accessToken: suspend () -> String) {

    companion object {
        const val FOLDER_NAME = "PrintPrep Library"
        const val FOLDER_MARKER = "printprepLibrary"
        const val FILE_MARKER = "printprep"
        const val FROM = "from"
        private const val API = "https://www.googleapis.com/drive/v3/files"
        private const val UPLOAD_API = "https://www.googleapis.com/upload/drive/v3/files"
        private const val FILE_FIELDS = "id,name,mimeType,size,createdTime,thumbnailLink,appProperties"

        private fun enc(s: String) = URLEncoder.encode(s, "UTF-8").replace("+", "%20")

        fun parse(f: JSONObject) = LibraryFile(
            id = f.getString("id"),
            name = f.optString("name", "(no name)"),
            mimeType = f.optString("mimeType", "application/octet-stream"),
            size = f.optString("size", "").toLongOrNull(),
            created = f.optString("createdTime", "").takeIf { it.isNotEmpty() }?.let { runCatching { Instant.parse(it) }.getOrNull() },
            thumbnailLink = f.optString("thumbnailLink", "").takeIf { it.isNotEmpty() },
            from = f.optJSONObject("appProperties")?.optString(FROM, "")?.takeIf { it.isNotEmpty() },
        )
    }

    class DriveException(val status: Int, message: String) : IOException("Google Drive: $message")

    @Volatile private var folderId: String? = null

    suspend fun folderId(): String {
        folderId?.let { return it }
        val q = "mimeType='application/vnd.google-apps.folder' and trashed=false and " +
            "appProperties has { key='$FOLDER_MARKER' and value='1' }"
        val list = json("GET", "$API?q=${enc(q)}&orderBy=createdTime&pageSize=10&fields=files(id)&spaces=drive")
        list.optJSONArray("files")?.optJSONObject(0)?.optString("id")?.takeIf { it.isNotEmpty() }?.let {
            folderId = it
            return it
        }
        val body = JSONObject()
            .put("name", FOLDER_NAME)
            .put("mimeType", "application/vnd.google-apps.folder")
            .put("appProperties", JSONObject().put(FOLDER_MARKER, "1"))
        return json("POST", "$API?fields=id", body).getString("id").also { folderId = it }
    }

    suspend fun accountEmail(): String? =
        json("GET", "https://www.googleapis.com/drive/v3/about?fields=user(emailAddress)")
            .optJSONObject("user")?.optString("emailAddress")?.takeIf { it.isNotEmpty() }

    /** Everything in the library, newest first. */
    suspend fun list(): List<LibraryFile> {
        val q = "'${folderId()}' in parents and trashed=false"
        val out = mutableListOf<LibraryFile>()
        var page: String? = null
        do {
            val url = "$API?q=${enc(q)}&orderBy=${enc("createdTime desc")}&pageSize=200" +
                "&fields=${enc("nextPageToken,files($FILE_FIELDS)")}&spaces=drive" +
                (page?.let { "&pageToken=${enc(it)}" } ?: "")
            val res = json("GET", url)
            val files = res.optJSONArray("files") ?: JSONArray()
            for (i in 0 until files.length()) out += parse(files.getJSONObject(i))
            page = res.optString("nextPageToken", "").takeIf { it.isNotEmpty() }
        } while (page != null)
        return out
    }

    /** Uploads one original, unchanged (resumable upload: metadata first, then the bytes). */
    suspend fun upload(name: String, mimeType: String, length: Long?, open: () -> InputStream): LibraryFile {
        val meta = JSONObject()
            .put("name", name)
            .put("parents", JSONArray().put(folderId()))
            .put("appProperties", JSONObject().put(FILE_MARKER, "1").put(FROM, "android"))
        val location = withContext(Dispatchers.IO) {
            val c = connect("POST", "$UPLOAD_API?uploadType=resumable&fields=${enc(FILE_FIELDS)}")
            c.setRequestProperty("Content-Type", "application/json; charset=UTF-8")
            c.setRequestProperty("X-Upload-Content-Type", mimeType)
            c.doOutput = true
            c.outputStream.use { it.write(meta.toString().toByteArray()) }
            check(c)
            c.getHeaderField("Location").also { c.disconnect() } ?: throw IOException("Drive gave no upload address")
        }
        return withContext(Dispatchers.IO) {
            val c = URL(location).openConnection() as HttpURLConnection
            c.requestMethod = "PUT"
            c.setRequestProperty("Authorization", "Bearer ${accessToken()}")
            c.setRequestProperty("Content-Type", mimeType)
            c.doOutput = true
            if (length != null && length >= 0) c.setFixedLengthStreamingMode(length) else c.setChunkedStreamingMode(1 shl 16)
            c.outputStream.use { out -> open().use { it.copyTo(out, 1 shl 16) } }
            check(c)
            parse(JSONObject(c.inputStream.bufferedReader().use { it.readText() })).also { c.disconnect() }
        }
    }

    /** Copies a file's original bytes to [target]. */
    suspend fun download(id: String, target: File) = withContext(Dispatchers.IO) {
        val c = connect("GET", "$API/${enc(id)}?alt=media")
        check(c)
        val part = File(target.path + ".part")
        target.parentFile?.mkdirs()
        c.inputStream.use { input -> part.outputStream().use { input.copyTo(it, 1 shl 16) } }
        c.disconnect()
        if (!part.renameTo(target)) {
            part.copyTo(target, overwrite = true)
            part.delete()
        }
    }

    /** Drive's small preview of a photo or PDF; null if there is none yet. */
    suspend fun thumbnail(file: LibraryFile): Bitmap? = withContext(Dispatchers.IO) {
        val link = file.thumbnailLink ?: return@withContext null
        runCatching {
            val c = connect("GET", link)
            check(c)
            c.inputStream.use { BitmapFactory.decodeStream(it) }.also { c.disconnect() }
        }.getOrNull()
    }

    /** Moves a file to the Drive trash (restorable there for 30 days). */
    suspend fun trash(id: String) {
        // HttpURLConnection has no PATCH; Google APIs accept POST with this override header.
        json("POST", "$API/${enc(id)}?fields=id", JSONObject().put("trashed", true), mapOf("X-HTTP-Method-Override" to "PATCH"))
    }

    // ------------------------------------------------------------------ plumbing

    private suspend fun connect(method: String, url: String): HttpURLConnection {
        val token = accessToken()
        return (URL(url).openConnection() as HttpURLConnection).apply {
            requestMethod = method
            connectTimeout = 20_000
            readTimeout = 60_000
            setRequestProperty("Authorization", "Bearer $token")
        }
    }

    private suspend fun json(method: String, url: String, body: JSONObject? = null, headers: Map<String, String> = emptyMap()): JSONObject {
        val c = connect(method, url)
        return withContext(Dispatchers.IO) {
            headers.forEach { (k, v) -> c.setRequestProperty(k, v) }
            if (body != null) {
                c.doOutput = true
                c.setRequestProperty("Content-Type", "application/json; charset=UTF-8")
                c.outputStream.use { it.write(body.toString().toByteArray()) }
            }
            check(c)
            val text = c.inputStream.bufferedReader().use { it.readText() }
            c.disconnect()
            if (text.isBlank()) JSONObject() else JSONObject(text)
        }
    }

    private fun check(c: HttpURLConnection) {
        val code = c.responseCode
        if (code in 200..299) return
        val text = runCatching { c.errorStream?.bufferedReader()?.use { it.readText() } }.getOrNull().orEmpty()
        c.disconnect()
        val message = runCatching { JSONObject(text).getJSONObject("error").getString("message") }.getOrNull()
            ?: text.ifBlank { "HTTP $code" }
        throw DriveException(code, message)
    }
}

/**
 * The shared library as the app sees it: sign-in, what is in it, and the actions on it. Observable
 * Compose state; call from the main thread.
 *
 * Sign-in uses Google Play services' authorization (the drive.file scope only). Google recognises
 * this app by its package name and signing key, which must be registered as an Android OAuth client
 * in the same Google Cloud project as the Windows app's client: see SHARED-LIBRARY.md.
 */
class SharedLibrary(context: Context) {

    enum class Status { SIGNED_OUT, SIGNING_IN, READY }

    class NeedsSignIn : IOException("Sign in to the shared library again.")

    private val app = context.applicationContext
    private val prefs = app.getSharedPreferences("printprep", Context.MODE_PRIVATE)
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val cacheDir = File(app.cacheDir, "library")
    private val thumbs = HashMap<String, Bitmap?>()

    private var token: String? = null
    private var tokenUntil = 0L
    private val drive = DriveLibrary { accessToken() }

    var status by mutableStateOf(if (prefs.getBoolean(KEY_CONNECTED, false)) Status.SIGNING_IN else Status.SIGNED_OUT)
        private set
    var email by mutableStateOf<String?>(null)
        private set
    var files by mutableStateOf<List<LibraryFile>>(emptyList())
        private set
    var loading by mutableStateOf(false)
        private set
    var uploading by mutableIntStateOf(0)
        private set
    var message by mutableStateOf<String?>(null)

    /** Copies of photos and PDFs added to a job (from the phone) are saved to the library too. */
    var saveImports by mutableStateOf(prefs.getBoolean(KEY_SAVE_IMPORTS, true))
        private set

    val ready: Boolean get() = status == Status.READY

    fun changeSaveImports(on: Boolean) {
        saveImports = on
        prefs.edit().putBoolean(KEY_SAVE_IMPORTS, on).apply()
    }

    /** Picks up an earlier sign-in without showing anything. */
    fun start() {
        if (status != Status.SIGNING_IN) return
        scope.launch {
            val result = runCatching { authorize() }.getOrNull()
            if (result?.accessToken != null && !result.hasResolution()) connected(result) else {
                status = Status.SIGNED_OUT
            }
        }
    }

    /**
     * Starts sign-in. Returns the Google consent screen to launch (with
     * ActivityResultContracts.StartIntentSenderForResult) when the user still has to choose an
     * account or allow access; null when it is already done.
     */
    suspend fun beginSignIn(): PendingIntent? {
        status = Status.SIGNING_IN
        message = null
        return try {
            val result = authorize()
            if (result.hasResolution()) result.pendingIntent else {
                connected(result)
                null
            }
        } catch (e: Exception) {
            status = Status.SIGNED_OUT
            message = "Google sign-in failed: ${e.message}"
            null
        }
    }

    /** The result of the consent screen [beginSignIn] returned. */
    fun finishSignIn(data: Intent?) {
        val result = data?.let { runCatching { Identity.getAuthorizationClient(app).getAuthorizationResultFromIntent(it) }.getOrNull() }
        if (result?.accessToken != null) connected(result) else {
            status = Status.SIGNED_OUT
            message = "Sign-in was cancelled."
        }
    }

    fun signOut() {
        val old = token
        prefs.edit().putBoolean(KEY_CONNECTED, false).apply()
        token = null
        email = null
        files = emptyList()
        thumbs.clear()
        status = Status.SIGNED_OUT
        message = "Signed out. The files stay in your Google Drive and on the PC."
        if (old != null) scope.launch(Dispatchers.IO) {
            // Cancels PrintPrep's access for this sign-in, so the next sign-in asks again.
            runCatching {
                val c = URL("https://oauth2.googleapis.com/revoke?token=${URLEncoder.encode(old, "UTF-8")}").openConnection() as HttpURLConnection
                c.requestMethod = "POST"
                c.doOutput = true
                c.outputStream.close()
                c.responseCode
                c.disconnect()
            }
        }
    }

    fun refresh() {
        if (!ready) return
        scope.launch {
            loading = true
            try {
                if (email == null) email = drive.accountEmail()
                files = drive.list()
            } catch (e: Exception) {
                fail(e)
            } finally {
                loading = false
            }
        }
    }

    /**
     * Uploads photos and PDFs from the phone. With [skipDuplicates] a file whose name and size match
     * one already in the library isn't uploaded again. [onDone] gets the names that failed.
     */
    fun upload(uris: List<Uri>, skipDuplicates: Boolean, onDone: (List<String>) -> Unit = {}) {
        if (!ready || uris.isEmpty()) return
        scope.launch {
            val failed = mutableListOf<String>()
            val todo = withContext(Dispatchers.IO) {
                uris.map { uri -> Triple(uri, nameOf(uri), sizeOf(uri)) }
            }.filter { (_, name, size) ->
                !skipDuplicates || files.none { it.size == size && it.name.equals(name, ignoreCase = true) }
            }
            uploading += todo.size
            for ((uri, name, size) in todo) {
                try {
                    val mime = app.contentResolver.getType(uri) ?: mimeOf(name)
                    drive.upload(name, mime, size) {
                        app.contentResolver.openInputStream(uri) ?: throw IOException("can't open $name")
                    }
                } catch (e: Exception) {
                    failed += name
                    if (e is NeedsSignIn) fail(e)
                } finally {
                    uploading -= 1
                }
            }
            if (ready) {
                try {
                    files = drive.list()
                } catch (e: Exception) {
                    fail(e)
                }
            }
            onDone(failed)
        }
    }

    /** Downloads the originals (once; kept in the app's cache) and returns them as file:// URIs. */
    fun download(chosen: List<LibraryFile>, onDone: (List<Uri>, List<String>) -> Unit) {
        scope.launch {
            val uris = mutableListOf<Uri>()
            val failed = mutableListOf<String>()
            loading = true
            for (f in chosen) {
                try {
                    // The file keeps its own name (the job shows it); the folder keeps names apart.
                    val safe = f.name.replace(Regex("[^A-Za-z0-9._ -]"), "_").take(80).ifBlank { "file" }
                    val target = File(File(cacheDir, f.id.replace(Regex("[^A-Za-z0-9_-]"), "_")), safe)
                    if (!target.exists()) drive.download(f.id, target)
                    uris += Uri.fromFile(target)
                } catch (e: Exception) {
                    failed += f.name
                    if (e is NeedsSignIn) fail(e)
                }
            }
            loading = false
            onDone(uris, failed)
        }
    }

    fun trash(chosen: List<LibraryFile>) {
        scope.launch {
            try {
                for (f in chosen) drive.trash(f.id)
                files = drive.list()
            } catch (e: Exception) {
                fail(e)
            }
        }
    }

    suspend fun thumbnail(file: LibraryFile): Bitmap? {
        if (thumbs.containsKey(file.id)) return thumbs[file.id]
        return drive.thumbnail(file).also { thumbs[file.id] = it }
    }

    // ------------------------------------------------------------------

    private fun connected(result: AuthorizationResult) {
        token = result.accessToken
        tokenUntil = System.currentTimeMillis() + 45 * 60_000L
        prefs.edit().putBoolean(KEY_CONNECTED, true).apply()
        status = Status.READY
        message = null
        refresh()
    }

    private fun fail(e: Exception) {
        if (e is NeedsSignIn) {
            status = Status.SIGNED_OUT
            message = e.message
            return
        }
        message = if (e is DriveLibrary.DriveException) e.message else "Couldn't reach Google Drive. Check the internet connection and try again."
    }

    /** A current access token. Play services keeps the grant; asking again is quick and silent. */
    private suspend fun accessToken(): String {
        token?.let { if (System.currentTimeMillis() < tokenUntil) return it }
        val result = withContext(Dispatchers.Main) { authorize() }
        if (result.hasResolution() || result.accessToken == null) throw NeedsSignIn()
        token = result.accessToken
        tokenUntil = System.currentTimeMillis() + 45 * 60_000L
        return result.accessToken!!
    }

    private suspend fun authorize(): AuthorizationResult {
        val request = AuthorizationRequest.builder().setRequestedScopes(listOf(Scope(DRIVE_FILE))).build()
        return Identity.getAuthorizationClient(app).authorize(request).await()
    }

    private fun nameOf(uri: Uri): String {
        if (uri.scheme == "file") return uri.lastPathSegment ?: "file"
        runCatching {
            app.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { c ->
                if (c.moveToFirst() && !c.isNull(0)) return c.getString(0)
            }
        }
        return uri.lastPathSegment?.substringAfterLast('/') ?: "file"
    }

    private fun sizeOf(uri: Uri): Long? {
        if (uri.scheme == "file") return uri.path?.let { File(it).length() }
        return runCatching {
            app.contentResolver.query(uri, arrayOf(OpenableColumns.SIZE), null, null, null)?.use { c ->
                if (c.moveToFirst() && !c.isNull(0)) c.getLong(0) else null
            }
        }.getOrNull()
    }

    companion object {
        const val DRIVE_FILE = "https://www.googleapis.com/auth/drive.file"
        private const val KEY_CONNECTED = "libraryConnected"
        private const val KEY_SAVE_IMPORTS = "saveImportsToLibrary"

        fun mimeOf(name: String): String = when (name.substringAfterLast('.', "").lowercase()) {
            "pdf" -> "application/pdf"
            "jpg", "jpeg", "jpe" -> "image/jpeg"
            "png" -> "image/png"
            "webp" -> "image/webp"
            "gif" -> "image/gif"
            "heic" -> "image/heic"
            "heif" -> "image/heif"
            "bmp" -> "image/bmp"
            "tif", "tiff" -> "image/tiff"
            else -> "application/octet-stream"
        }
    }
}

private suspend fun <T> Task<T>.await(): T = suspendCancellableCoroutine { cont ->
    addOnSuccessListener { cont.resume(it) }
    addOnFailureListener { cont.resumeWithException(it) }
    addOnCanceledListener { cont.cancel() }
}
