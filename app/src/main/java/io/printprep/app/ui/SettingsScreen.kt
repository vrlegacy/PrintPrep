package io.printprep.app.ui

import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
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
import androidx.compose.material3.FilterChip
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
import io.printprep.app.print.PrintUi
import io.printprep.app.print.PrinterState
import io.printprep.app.model.CanonDriver
import io.printprep.app.model.ColorCorrect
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
            Text("Printer driver & colour", style = MaterialTheme.typography.titleMedium)
            DriverColourCard(vm)
            Text("Print tone", style = MaterialTheme.typography.titleMedium)
            PrintColourCard(vm)
            Hint("Printer status, nozzle check, cleaning and diagnostics are on the Printer tab.")
        }
    }
}

/**
 * Picks the Canon driver and colour-correction mode, and prints the sheets used to choose them:
 * the driver comparison (every driver side by side, one sheet per print tone, on a picture the
 * user picks) and the colour-correction test. Fixing wrong hues usually lives here.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun DriverColourCard(vm: JobViewModel) {
    val context = LocalContext.current
    val ctl = vm.print
    var driver by remember { mutableStateOf(CanonDriver.saved(context)) }
    var correct by remember { mutableStateOf(ColorCorrect.saved(context)) }
    val ready = ctl.printer.state is PrinterState.Ready && !ctl.busy
    val photo = vm.items.firstOrNull { it.kind == ItemKind.IMAGE }
    var picture by rememberSaveable { mutableStateOf<Uri?>(null) }
    val pickPicture = rememberLauncherForActivityResult(ActivityResultContracts.PickVisualMedia()) { uri -> if (uri != null) picture = uri }
    // Which print tones get a comparison sheet (one sheet each); all by default.
    var tones by rememberSaveable { mutableStateOf(PrintTone.entries.map { it.name }) }
    val chosenTones = PrintTone.entries.filter { it.name in tones }
    Card(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Text(
                "If colours print with the wrong tint, try a different Canon driver and colour-correction mode. " +
                    "Print the driver comparison, compare each box with your phone, and keep what looks right.",
                style = MaterialTheme.typography.bodyMedium,
            )
            ChoiceChips("Canon driver", CanonDriver.entries, driver, { it.label }, enabled = !ctl.busy) { d ->
                driver = d
                CanonDriver.save(context, d)
            }
            Text(driver.note, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.primary)
            ChoiceChips("Colour correction", ColorCorrect.entries, correct, { it.label }, enabled = !ctl.busy) { c ->
                correct = c
                ColorCorrect.save(context, c)
            }
            Text("Driver comparison", style = MaterialTheme.typography.titleSmall)
            Text(
                when {
                    picture != null -> "Picture: the one you chose"
                    photo != null -> "Picture: first photo in your job (${photo.name})"
                    else -> "Picture: built-in colour chart"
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
            Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Text("Tones (one sheet each)", style = MaterialTheme.typography.titleSmall)
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    PrintTone.entries.forEach { t ->
                        FilterChip(
                            selected = t.name in tones,
                            onClick = { tones = if (t.name in tones) tones - t.name else tones + t.name },
                            label = { Text(t.letter) },
                            enabled = !ctl.busy,
                        )
                    }
                }
                Hint(chosenTones.joinToString(" · ") { "${it.letter} ${it.label}" }.ifEmpty { "Pick at least one tone." })
            }
            val drivers = CanonDriver.entries.size
            Button(
                onClick = { ctl.printDriverComparison(picture, photo, chosenTones, vm.settings.quality, vm.settings.paperType) },
                enabled = ready && chosenTones.isNotEmpty() && ctl.ui !is PrintUi.WaitingReload,
                modifier = Modifier.fillMaxWidth(),
            ) { Text("Print driver comparison (${chosenTones.size} sheet(s), $drivers passes)") }
            Hint(
                "Every sheet shows the picture once per driver, labelled with the series and driver, with that sheet's tone. " +
                    "A print job can only use one driver, so the sheets go through the printer $drivers times: after each pass " +
                    "the app asks you to put the same sheets back. Uses your current paper, quality and colour correction.",
            )
            OutlinedButton(
                onClick = { ctl.printToneSheets(picture, photo, vm.settings.quality, vm.settings.paperType) },
                enabled = ready && ctl.ui !is PrintUi.WaitingReload,
                modifier = Modifier.fillMaxWidth(),
            ) { Text("Print tone sheets for all drivers ($drivers pages)") }
            Hint(
                "One page per driver with the same picture as tones A–F, labelled with the series and driver. " +
                    "Each page is a single print, one after another — no reloading.",
            )
            OutlinedButton(
                onClick = { ctl.printCorrectionTest(photo, vm.settings.quality, vm.settings.paperType) },
                enabled = ready,
                modifier = Modifier.fillMaxWidth(),
            ) { Text("Print colour-correction test (${ColorCorrect.entries.size} pages)") }
            Hint(
                "The colour-correction test prints one page per mode with the first photo in your job (or a built-in chart), " +
                    "on the driver selected above.",
            )
            PrintStatus(ctl)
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
        is PrintUi.WaitingReload -> ReloadPrompt(ui, onContinue = { ctl.continueWaiting() }, onCancel = { ctl.cancel() })
        is PrintUi.Done -> Text(ui.message, color = MaterialTheme.colorScheme.primary)
        is PrintUi.Failed -> Text(ui.message, color = MaterialTheme.colorScheme.error)
        else -> {}
    }
}

/** Between driver-comparison passes: how to put the same sheets back, then Continue or Stop. */
@Composable
fun ReloadPrompt(w: PrintUi.WaitingReload, onContinue: () -> Unit, onCancel: () -> Unit) {
    Text("Pass ${w.nextPass - 1} of ${w.passes} done · reload the sheets", style = MaterialTheme.typography.titleMedium)
    Card(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            Text("1. Wait until the last sheet has come out.")
            if (w.sheets.size > 1) {
                Text("2. Put the sheets in order: ${w.sheets.joinToString(", ")} — sheet ${w.sheets.first()} at the front (nearest you), ${w.sheets.last()} at the back.")
            } else {
                Text("2. Take the sheet out.")
            }
            Text("3. Put them back in the rear tray the same way as before: printed side facing you, the big letter at the top going in first.")
            Text("4. Tap Continue to add the ${w.nextDriver} box.")
            Hint("Each box label starts with its sheet's letter. If a box shows a different letter from its sheet, the order was off.")
        }
    }
    Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
        Button(onClick = onContinue) { Text("Continue: pass ${w.nextPass}") }
        OutlinedButton(onClick = onCancel) { Text("Stop here") }
    }
}

/**
 * Tone matching for printing only. "A · No change" sends the picture exactly as it is; B–F lift
 * midtones / calm colours to undo ink spreading on paper. Chosen from a printed A–F sheet.
 */
@Composable
private fun PrintColourCard(vm: JobViewModel) {
    val context = LocalContext.current
    val ctl = vm.print
    var tone by remember { mutableStateOf(PrintTone.saved(context)) }
    Card(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Text(
                "Prints come out a little darker and stronger than on screen because ink spreads into paper. " +
                    "Print the colour match sheet, find the panel closest to your original, and pick its letter.",
                style = MaterialTheme.typography.bodyMedium,
            )
            ChoiceChips("Tone used for printing", PrintTone.entries, tone, { it.letter }) { t ->
                tone = t
                PrintTone.save(context, t)
            }
            Text("${tone.letter} · ${tone.label}", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.primary)
            val ready = ctl.printer.state is PrinterState.Ready && !ctl.busy
            Button(
                onClick = {
                    ctl.printColourMatch(
                        vm.items.firstOrNull { it.kind == ItemKind.IMAGE },
                        vm.settings.quality,
                        vm.settings.paperType,
                    )
                },
                enabled = ready,
                modifier = Modifier.fillMaxWidth(),
            ) { Text("Print colour match sheet") }
            Hint(
                "Uses the first photo in your current job (or a built-in chart) and your current paper and quality, " +
                    "so print it with the settings you normally use. Only printing changes: previews, PDFs and saved images stay exactly as they are.",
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
