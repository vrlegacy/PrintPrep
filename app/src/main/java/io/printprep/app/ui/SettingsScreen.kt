package io.printprep.app.ui

import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import io.printprep.app.JobViewModel
import io.printprep.app.print.Gutenprint
import io.printprep.app.print.PrintUi
import io.printprep.app.print.PrinterState
import io.printprep.app.model.ItemKind
import io.printprep.app.model.PrintTone
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.getValue
import androidx.compose.runtime.saveable.rememberSaveable
import io.printprep.app.UpdateState

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun SettingsScreen(vm: JobViewModel) {
    Scaffold(
        topBar = { TopAppBar(title = { Text("Settings") }) },
        bottomBar = { AppBottomNav(vm) },
    ) { pad ->
        Column(
            Modifier.padding(pad).fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(14.dp),
        ) {
            Text("App updates", style = MaterialTheme.typography.titleMedium)
            Card(Modifier.fillMaxWidth()) {
                Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                    Text("Installed: build ${vm.currentBuild}", style = MaterialTheme.typography.bodyMedium)
                    SwitchRow(
                        "Check for updates when the app opens",
                        vm.checkUpdatesOnOpen,
                        "Shows a banner on the Home screen when a new version is out",
                    ) { vm.changeCheckUpdatesOnOpen(it) }
                    UpdateStatus(vm)
                    OutlinedButton(
                        onClick = { vm.checkForUpdate(fromUser = true) },
                        enabled = vm.update !is UpdateState.Checking,
                    ) { Text("Check now") }
                    Hint("Update opens the new version in your browser; tap the finished download to install it.")
                }
            }
            Text("Print colour", style = MaterialTheme.typography.titleMedium)
            PrintColourCard(vm)
            Hint("Printer status, nozzle check, cleaning and diagnostics are on the Printer tab.")
        }
    }
}

/** Shared print progress / result row for the Settings cards. */
@Composable
private fun PrintStatus(ctl: io.printprep.app.print.PrintController) {
    when (val ui = ctl.ui) {
        is PrintUi.Running -> {
            Text("${ui.label}: ${ui.stage} ${(ui.fraction * 100).toInt()}%")
            ui.notice?.let { Text(it, color = MaterialTheme.colorScheme.error) }
            LinearProgressIndicator(progress = { ui.fraction.coerceIn(0f, 1f) }, modifier = Modifier.fillMaxWidth())
            OutlinedButton(onClick = { ctl.cancel() }) { Text("Cancel") }
        }
        is PrintUi.Done -> Text(ui.message, color = MaterialTheme.colorScheme.primary)
        is PrintUi.Failed -> Text(ui.message, color = MaterialTheme.colorScheme.error)
        else -> {}
    }
}

/**
 * The print colour correction: four options ([PrintTone]), each a set of the driver's own Gamma
 * and ink settings, and the four-page colour check used to choose. The driver is fixed
 * ([Gutenprint.DRIVER]) and shown here so it's clear what prints are made with.
 */
@Composable
private fun PrintColourCard(vm: JobViewModel) {
    val context = LocalContext.current
    val ctl = vm.print
    var tone by remember { mutableStateOf(PrintTone.saved(context)) }
    val photo = vm.items.firstOrNull { it.kind == ItemKind.IMAGE }
    var picture by rememberSaveable { mutableStateOf<Uri?>(null) }
    val pickPicture = rememberLauncherForActivityResult(ActivityResultContracts.PickVisualMedia()) { uri -> if (uri != null) picture = uri }
    val ready = ctl.printer.state is PrinterState.Ready && !ctl.busy
    Card(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Text(
                "The printer driver makes prints dark and heavy on ink by default. Each option changes the driver's own " +
                    "brightness and ink amount. Print the colour check, find the page closest to your phone, and pick its letter.",
                style = MaterialTheme.typography.bodyMedium,
            )
            ChoiceChips("Colour correction", PrintTone.entries, tone, { "${it.letter} · ${it.label}" }, enabled = !ctl.busy) { t ->
                tone = t
                PrintTone.save(context, t)
            }
            Text(
                tone.note + " · gamma ${tone.gamma ?: "driver default"}, ink ${(tone.ink * 100).toInt()}%",
                style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.primary,
            )
            Text(
                when {
                    picture != null -> "Check picture: the one you chose"
                    photo != null -> "Check picture: first photo in your job (${photo.name})"
                    else -> "Check picture: built-in colour chart"
                },
                style = MaterialTheme.typography.bodyMedium,
            )
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedButton(
                    onClick = { pickPicture.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly)) },
                    enabled = !ctl.busy,
                ) { Text(if (picture == null) "Choose picture" else "Change picture") }
                if (picture != null) TextButton(onClick = { picture = null }, enabled = !ctl.busy) { Text("Don't use it") }
            }
            Button(
                onClick = { ctl.printColourCheck(picture, photo, vm.settings.quality, vm.settings.paperType) },
                enabled = ready,
                modifier = Modifier.fillMaxWidth(),
            ) { Text("Print colour check (${PrintTone.entries.size} pages, A–D)") }
            Hint(
                "One page per option, the same picture on each, printed one after another (no reloading), on your current paper and quality. " +
                    "Printer driver: ${Gutenprint.DRIVER} (Canon PIXMA G3010, the same print engine as the G2010). " +
                    "Only printing changes: previews, PDFs and saved images stay exactly as they are.",
            )
            PrintStatus(ctl)
        }
    }
}

/** One-line status plus the Update button where relevant. Shared by Settings and the Home banner. */
@Composable
fun UpdateStatus(vm: JobViewModel) {
    when (val u = vm.update) {
        UpdateState.Idle -> {}
        UpdateState.Checking -> {
            Text("Checking for updates…", style = MaterialTheme.typography.bodyMedium)
            LinearProgressIndicator(Modifier.fillMaxWidth())
        }
        UpdateState.UpToDate -> Text("You have the latest version.", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.primary)
        is UpdateState.Available -> {
            Text("${u.release.name} is available.", style = MaterialTheme.typography.bodyMedium)
            if (u.release.notes.isNotBlank()) Hint(u.release.notes)
            Button(onClick = { vm.downloadAndInstall() }) { Text("Download update") }
        }
        is UpdateState.Failed -> Text(u.message, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.error)
    }
}

/** Banner for the Home screen: new version available, with Update and Not now. */
@Composable
fun UpdateBanner(vm: JobViewModel) {
    if (!vm.showUpdateBanner) return
    Card(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text("Update available", style = MaterialTheme.typography.titleSmall)
            when (val u = vm.update) {
                is UpdateState.Available -> {
                    Text("${u.release.name}. You're on build ${vm.currentBuild}.", style = MaterialTheme.typography.bodyMedium)
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        Button(onClick = { vm.downloadAndInstall() }) { Text("Update") }
                        TextButton(onClick = { vm.dismissUpdate() }) { Text("Not now") }
                    }
                }
                else -> UpdateStatus(vm)
            }
        }
    }
}
