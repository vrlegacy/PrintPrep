package io.printprep.app.ui

import android.graphics.Bitmap
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.IntentSenderRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import io.printprep.app.JobViewModel
import io.printprep.app.data.LibraryFile
import io.printprep.app.data.SharedLibrary
import kotlinx.coroutines.launch
import java.time.ZoneId
import java.time.format.DateTimeFormatter

/**
 * The shared library: photos and PDFs kept at original quality in the user's Google Drive, the same
 * as in the Windows app. Sign in once; then pick files to add to the job, upload from the phone or
 * remove files from the library.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun LibraryScreen(vm: JobViewModel) {
    val lib = vm.library
    val scope = rememberCoroutineScope()
    var selected by remember { mutableStateOf(setOf<String>()) }
    var confirmRemove by remember { mutableStateOf(false) }

    val consent = rememberLauncherForActivityResult(ActivityResultContracts.StartIntentSenderForResult()) { result ->
        lib.finishSignIn(result.data)
    }
    val pick = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
        lib.upload(uris, skipDuplicates = false) { failed ->
            if (failed.isNotEmpty()) vm.message = "Couldn't upload: ${failed.joinToString()}"
        }
    }
    fun signIn() {
        scope.launch {
            lib.beginSignIn()?.let { consent.launch(IntentSenderRequest.Builder(it.intentSender).build()) }
        }
    }

    Scaffold(
        topBar = {
            TopAppBar(
                title = { Text("Shared library") },
                navigationIcon = {
                    IconButton(onClick = { vm.back() }) { Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Back") }
                },
            )
        },
    ) { pad ->
        val chosen = lib.files.filter { it.id in selected }
        LazyVerticalGrid(
            columns = GridCells.Adaptive(150.dp),
            modifier = Modifier.padding(pad).fillMaxSize(),
            contentPadding = androidx.compose.foundation.layout.PaddingValues(16.dp),
            horizontalArrangement = Arrangement.spacedBy(10.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            item(span = { GridItemSpan(maxLineSpan) }) {
                Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    Text(
                        "One library for the phone and your PC: photos and PDFs kept at original quality in your Google Drive, " +
                            "in a folder called “PrintPrep Library”. Use the same Google account in the Windows app.",
                        style = MaterialTheme.typography.bodyMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    when (lib.status) {
                        SharedLibrary.Status.SIGNED_OUT -> {
                            Text("PrintPrep only sees the files it puts in its own folder, nothing else in your Drive.")
                            Button(onClick = { signIn() }, modifier = Modifier.fillMaxWidth()) { Text("Sign in with Google") }
                        }
                        SharedLibrary.Status.SIGNING_IN -> {
                            Text("Connecting to Google Drive…")
                            LinearProgressIndicator(Modifier.fillMaxWidth())
                        }
                        SharedLibrary.Status.READY -> {
                            Text(lib.email?.let { "Signed in as $it" } ?: "Signed in to Google Drive", style = MaterialTheme.typography.titleSmall)
                            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                Button(onClick = {
                                    vm.addFromLibrary(chosen)
                                    selected = emptySet()
                                }, enabled = chosen.isNotEmpty()) {
                                    Text(if (chosen.size > 1) "Add ${chosen.size} to job" else "Add to job")
                                }
                                OutlinedButton(onClick = { pick.launch(arrayOf("application/pdf", "image/*")) }) { Text("Upload") }
                            }
                            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                TextButton(onClick = {
                                    selected = if (selected.size == lib.files.size) emptySet() else lib.files.map { it.id }.toSet()
                                }, enabled = lib.files.isNotEmpty()) {
                                    Text(if (lib.files.isNotEmpty() && selected.size == lib.files.size) "Select none" else "Select all")
                                }
                                TextButton(onClick = { confirmRemove = true }, enabled = chosen.isNotEmpty()) { Text("Remove") }
                                TextButton(onClick = { lib.refresh() }) { Text("Refresh") }
                                TextButton(onClick = { lib.signOut() }) { Text("Sign out") }
                            }
                            SwitchRow(
                                "Save photos and PDFs I add to a job here too",
                                lib.saveImports,
                                subtitle = "Files you pick or share into PrintPrep are uploaded once, at original quality, so the PC has them too.",
                            ) { lib.changeSaveImports(it) }
                            if (lib.loading || vm.importing) LinearProgressIndicator(Modifier.fillMaxWidth())
                            if (lib.uploading > 0) Text("Uploading ${lib.uploading} file(s)…", style = MaterialTheme.typography.bodySmall)
                            if (!lib.loading && lib.files.isEmpty()) {
                                Text("The library is empty. Upload photos and PDFs here, or add them from the PC.")
                            }
                        }
                    }
                    lib.message?.let {
                        Text(it, color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall)
                    }
                }
            }
            if (lib.ready) {
                items(lib.files, key = { it.id }) { file ->
                    LibraryTile(lib, file, file.id in selected) {
                        selected = if (file.id in selected) selected - file.id else selected + file.id
                    }
                }
            }
        }
    }

    if (confirmRemove) {
        val chosen = lib.files.filter { it.id in selected }
        AlertDialog(
            onDismissRequest = { confirmRemove = false },
            title = { Text("Remove from library") },
            text = {
                Text(
                    "Remove ${if (chosen.size == 1) "“${chosen[0].name}”" else "these ${chosen.size} files"} from the shared library, " +
                        "on the phone and the PC? They go to your Google Drive trash, where they can be restored for 30 days.",
                )
            },
            confirmButton = {
                TextButton(onClick = {
                    confirmRemove = false
                    lib.trash(chosen)
                    selected = emptySet()
                }) { Text("Remove") }
            },
            dismissButton = { TextButton(onClick = { confirmRemove = false }) { Text("Cancel") } },
        )
    }
}

private val dateFormat = DateTimeFormatter.ofPattern("d MMM yyyy")

@Composable
private fun LibraryTile(lib: SharedLibrary, file: LibraryFile, isSelected: Boolean, onClick: () -> Unit) {
    var thumb by remember(file.id) { mutableStateOf<Bitmap?>(null) }
    LaunchedEffect(file.id) { thumb = lib.thumbnail(file) }
    Card(
        modifier = Modifier.fillMaxWidth().clickable(onClick = onClick),
        shape = RoundedCornerShape(10.dp),
        border = BorderStroke(2.dp, if (isSelected) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.outlineVariant),
        colors = CardDefaults.cardColors(
            containerColor = if (isSelected) MaterialTheme.colorScheme.primaryContainer else MaterialTheme.colorScheme.surface,
        ),
    ) {
        Column(Modifier.padding(8.dp)) {
            Box(
                Modifier.fillMaxWidth().aspectRatio(1f).background(MaterialTheme.colorScheme.surfaceVariant),
                contentAlignment = Alignment.Center,
            ) {
                val bmp = thumb
                if (bmp != null) {
                    Image(bmp.asImageBitmap(), contentDescription = null, contentScale = ContentScale.Fit, modifier = Modifier.fillMaxSize())
                } else {
                    Text(if (file.isPdf) "PDF" else "Photo", color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
            Text(file.name, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(top = 6.dp))
            val from = when (file.from) {
                "android" -> "From a phone"
                "windows" -> "From the PC"
                else -> null
            }
            val date = file.created?.atZone(ZoneId.systemDefault())?.format(dateFormat)
            Text(
                listOfNotNull(from, date).joinToString(" · "),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
    }
}
