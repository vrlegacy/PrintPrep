package io.printprep.app.print

import android.app.Application
import android.net.Uri
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import io.printprep.app.data.ImageStore
import io.printprep.app.engine.LayoutEngine
import io.printprep.app.engine.PrintPlan
import io.printprep.app.engine.Sheet
import io.printprep.app.model.CanonDriver
import io.printprep.app.model.ColorCorrect
import io.printprep.app.model.ColorMode
import io.printprep.app.model.Duplex
import io.printprep.app.model.FitMode
import io.printprep.app.model.ItemKind
import io.printprep.app.model.JobItem
import io.printprep.app.model.MarginPreset
import io.printprep.app.model.PaperType
import io.printprep.app.model.PrintSettings
import io.printprep.app.model.PrintTone
import io.printprep.app.model.Quality
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.util.concurrent.atomic.AtomicBoolean

/** What the print sheet shows. */
sealed interface PrintUi {
    data object Idle : PrintUi
    data class Running(
        val label: String,
        val page: Int,
        val total: Int,
        val stage: String,
        val fraction: Float,
        val notice: String? = null,
        /** Pages the printer has finished in this pass. */
        val done: Int = 0,
    ) : PrintUi {
        val remaining: Int get() = (total - done).coerceAtLeast(0)
    }
    /** Fronts are done: the user flips the stack, then continues. */
    data class WaitingFlip(val backs: List<Int>, val blankBackSheet: Int?, val isSetupTest: Boolean) : PrintUi
    /**
     * Driver comparison, between passes: the user puts the same sheets ([sheets], by tone letter,
     * first one in front) back in the rear tray, then continues with pass [nextPass] ([nextDriver]).
     */
    data class WaitingReload(val nextPass: Int, val passes: Int, val nextDriver: String, val sheets: List<String>) : PrintUi
    /** The setup test has printed: ask the two questions. */
    data object SetupQuestions : PrintUi
    /** [jobPrinted] is true only for the user's own job (not a test/colour-match/setup print). */
    data class Done(val message: String, val jobPrinted: Boolean = false) : PrintUi
    data class Failed(val message: String) : PrintUi
}

/**
 * Runs print jobs (including manual two-sided and the setup test) and exposes their state to the UI.
 * One per app process ([get]), not per screen, so a job keeps going after the app is closed; the
 * [PrintService] keeps the process alive and mirrors [ui] in a notification.
 */
class PrintController private constructor(private val app: Application, private val store: ImageStore) {

    companion object {
        @Volatile private var instance: PrintController? = null

        fun get(app: Application, store: ImageStore): PrintController =
            instance ?: synchronized(this) { instance ?: PrintController(app, store).also { instance = it } }

        /** The running instance, if the app has created one (used by the notification buttons). */
        fun current(): PrintController? = instance
    }

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

    val printer = UsbPrinter(app)
    private val runner = PrintJobRunner(app, store, printer)
    private val cancelFlag = AtomicBoolean(false)

    var ui by mutableStateOf<PrintUi>(PrintUi.Idle)
        private set

    /** The most recent job that reached the printer (shown in Printer diagnostics). */
    var lastReport by mutableStateOf<JobReport?>(null)
        private set

    private var pendingBacks: Pending? = null

    private data class Pending(val sheets: List<Sheet>, val settings: PrintSettings, val rotate: Boolean, val isSetupTest: Boolean, val isUserJob: Boolean, val total: Int)

    val busy: Boolean get() = ui is PrintUi.Running

    fun reset() {
        if (!busy) ui = PrintUi.Idle
    }

    fun cancel() {
        cancelFlag.set(true)
        if (ui is PrintUi.WaitingFlip) {
            pendingBacks = null
            ui = PrintUi.Failed("Two-sided printing stopped after the fronts. The backs weren't printed.")
        }
        (ui as? PrintUi.WaitingReload)?.let { w ->
            endComparison()
            ui = PrintUi.Failed("Driver comparison stopped after ${w.nextPass - 1} of ${w.passes} passes. The boxes already printed are still usable.")
        }
    }

    /** The "Continue" step after a pause: the backs of a two-sided job, or the next comparison pass. */
    fun continueWaiting() {
        if (ui is PrintUi.WaitingReload) {
            cancelFlag.set(false)
            runComparisonPass()
        } else {
            continueAfterFlip()
        }
    }

    /** Prints a plan with the given settings: one pass, or fronts then (after a flip) backs. */
    fun print(plan: PrintPlan, s: PrintSettings, isSetupTest: Boolean = false, isUserJob: Boolean = false) {
        if (busy || plan.sheets.isEmpty()) return
        val two = plan.twoSided
        if (two == null) {
            val order = if (s.lastPageFirst) plan.sheets.reversed() else plan.sheets
            run(order, s, rotate = false, label = "Printing") { r ->
                ui = PrintUi.Done(sentMessage(r), jobPrinted = isUserJob)
            }
            return
        }
        val byNumber = plan.sheets.associateBy { it.number }
        val fronts = two.pass1.mapNotNull { byNumber[it] }
        val template = plan.sheets.first()
        val backs = two.pass2.mapNotNull { n ->
            if (n == io.printprep.app.engine.TwoSidedPlan.BLANK_BACK) Sheet(0, template.paperW, template.paperH, emptyList()) else byNumber[n]
        }
        run(fronts, s, rotate = false, label = "Pass 1 of 2 · fronts") { r ->
            if (backs.isEmpty()) {
                ui = if (isSetupTest) PrintUi.SetupQuestions else PrintUi.Done(sentMessage(r), jobPrinted = isUserJob)
            } else {
                pendingBacks = Pending(backs, s, two.rotateBacks, isSetupTest, isUserJob, plan.sheets.size)
                ui = PrintUi.WaitingFlip(two.pass2, two.blankBackSheet, isSetupTest)
            }
        }
    }

    /** After the user has flipped and reloaded the stack. */
    fun continueAfterFlip() {
        val p = pendingBacks ?: return
        pendingBacks = null
        run(p.sheets, p.settings, rotate = p.rotate, label = "Pass 2 of 2 · backs") { r ->
            ui = if (p.isSetupTest) PrintUi.SetupQuestions
                 else PrintUi.Done(sentMessage(r) + " Both sides are done.", jobPrinted = p.isUserJob)
        }
    }

    /** Prints the 4-page, 2-sheet test with the current two-sided settings, in black ink at low quality. */
    fun startSetupTest(current: PrintSettings) {
        if (busy) return
        scope.launch {
            val items = withContext(Dispatchers.Default) {
                TestPages.duplexTest().map { (name, bmp) -> store.saveBitmapItem(bmp, name, ItemKind.WEB_PAGE).also { bmp.recycle() } }
            }
            val s = PrintSettings(
                fit = FitMode.FIT, color = ColorMode.BLACK_ONLY, quality = Quality.INK_SAVER, margin = MarginPreset.DEFAULT,
                duplex = Duplex.LONG_EDGE, reverseBackOrder = current.reverseBackOrder, rotateBack180 = current.rotateBack180,
            )
            print(LayoutEngine.plan(items, s), s, isSetupTest = true)
        }
    }

    /** Turns the user's answers into corrected two-sided settings. */
    fun applySetupAnswers(current: PrintSettings, backOnCorrectSheet: Boolean, backUpsideDown: Boolean): PrintSettings {
        ui = PrintUi.Done("Two-sided printing is set up. These settings are saved for next time.")
        return current.copy(
            reverseBackOrder = if (backOnCorrectSheet) current.reverseBackOrder else !current.reverseBackOrder,
            rotateBack180 = if (backUpsideDown) !current.rotateBack180 else current.rotateBack180,
        )
    }

    /** One page with colour bars and text, at standard quality on plain paper. */
    fun printTestPage() {
        if (busy) return
        scope.launch {
            val item = withContext(Dispatchers.Default) {
                val bmp = TestPages.printerTest()
                store.saveBitmapItem(bmp, "Test page", ItemKind.WEB_PAGE).also { bmp.recycle() }
            }
            val s = PrintSettings(margin = MarginPreset.DEFAULT, quality = Quality.STANDARD, lastPageFirst = false)
            print(LayoutEngine.plan(listOf(item), s), s)
        }
    }

    /**
     * Prints a nozzle-check pattern (fine lines in each ink, see [TestPages.nozzleCheck]) at standard
     * quality on plain paper, so missing or clogged nozzles show up as gaps or faded blocks.
     */
    fun printNozzleCheck() {
        if (busy) return
        scope.launch {
            val item = withContext(Dispatchers.Default) {
                val bmp = TestPages.nozzleCheck()
                store.saveBitmapItem(bmp, "Nozzle check", ItemKind.WEB_PAGE).also { bmp.recycle() }
            }
            val s = PrintSettings(margin = MarginPreset.DEFAULT, quality = Quality.STANDARD, lastPageFirst = false)
            print(LayoutEngine.plan(listOf(item), s), s)
        }
    }

    /**
     * Sends a stop + soft reset to the printer to clear a job it is stuck on, without printing
     * anything. Best effort; reports the outcome through [ui].
     */
    fun clearStuckJob() {
        if (busy) return
        scope.launch {
            val ok = withContext(Dispatchers.IO) { printer.cancelOnPrinter() }
            ui = if (ok) PrintUi.Done("Sent a stop and reset to the printer. If it was stuck, it should go idle now.")
                 else PrintUi.Failed("Couldn't reach the printer. Check the cable and that USB access is allowed.")
        }
    }

    /**
     * Prints the colour-match sheet (see [TestPages.colourMatch]) on the paper and quality the user
     * prints with, using [photo] from their job if there is one. The sheet is printed without tone.
     */
    fun printColourMatch(photo: JobItem?, quality: Quality, paperType: io.printprep.app.model.PaperType) {
        if (busy) return
        scope.launch {
            val item = withContext(Dispatchers.Default) {
                val pic = photo?.let { runCatching { store.decode(it, 900, useCache = false) }.getOrNull() }
                val bmp = TestPages.colourMatch(pic)
                pic?.recycle()
                store.saveBitmapItem(bmp, "Colour match", ItemKind.WEB_PAGE).also { bmp.recycle() }
            }
            val s = PrintSettings(
                margin = MarginPreset.DEFAULT, quality = quality, paperType = paperType,
                lastPageFirst = false, toneOverride = io.printprep.app.model.PrintTone.A,
            )
            print(LayoutEngine.plan(listOf(item), s), s)
        }
    }

    private data class CalCombo(val title: String, val subtitle: String, val driver: String, val correction: ColorCorrect)

    /** A driver comparison in progress; kept between passes while the user reloads the sheets. */
    private class Comparison(
        val drivers: List<CanonDriver>,
        val tones: List<PrintTone>,
        /** Each tone's picture, tone already applied; recycled by [endComparison]. */
        val panels: List<android.graphics.Bitmap>,
        val correction: ColorCorrect,
        val quality: Quality,
        val paperType: PaperType,
        /** Drivers this build couldn't load, left off the sheets. */
        val skipped: List<String>,
        var pass: Int = 0,
    )

    private var comparison: Comparison? = null

    /**
     * Driver comparison: one sheet per [tones] entry, each showing [picture] (or [fallback], or a
     * built-in chart) once per Canon driver, labelled with the series and driver. A print job can
     * only use one driver, so the sheets go through the printer once per driver: pass k prints
     * box k on every sheet, and between passes the user puts the same stack back (see
     * [PrintUi.WaitingReload]). All passes use the saved colour-correction mode.
     */
    fun printDriverComparison(picture: Uri?, fallback: JobItem?, tones: List<PrintTone>, quality: Quality, paperType: PaperType) {
        if (busy || ui is PrintUi.WaitingReload || tones.isEmpty()) return
        endComparison() // one left over if another print took over while it waited for a reload
        cancelFlag.set(false)
        ui = PrintUi.Running("Driver comparison", 0, tones.size, "Preparing", 0f)
        PrintService.start(app)
        scope.launch {
            try {
                val c = withContext(Dispatchers.Default) {
                    // Only drivers this build can load; a missing one would stop a pass half-way.
                    val (ok, missing) = CanonDriver.entries.take(TestPages.COMPARISON_SLOTS)
                        .partition { Gutenprint.ensureReady(app, it.id) == null }
                    if (ok.isEmpty()) error(Gutenprint.ensureReady(app, CanonDriver.DEFAULT.id) ?: "No printer driver is available.")
                    val item = picture?.let { runCatching { store.importUris(listOf(it)).items.firstOrNull() }.getOrNull() } ?: fallback
                    val pic = item?.let { runCatching { store.decode(it, 1200, useCache = false) }.getOrNull() }
                    val panels = tones.map { TestPages.comparisonPanel(pic, it) }
                    pic?.recycle()
                    Comparison(ok, tones, panels, ColorCorrect.saved(app), quality, paperType, missing.map { it.label })
                }
                comparison = c
                if (cancelFlag.get()) throw PrintCancelled()
                runComparisonPass()
            } catch (e: PrintCancelled) {
                endComparison()
                ui = PrintUi.Failed("Driver comparison cancelled.")
            } catch (e: Throwable) {
                endComparison()
                ui = PrintUi.Failed(e.message ?: "Couldn't prepare the driver comparison.")
            }
        }
    }

    /** Prints the next pass (one driver's box on every sheet), then waits for a reload or finishes. */
    private fun runComparisonPass() {
        val c = comparison ?: return
        val k = c.pass
        val driver = c.drivers[k]
        val passes = c.drivers.size
        val label = "Driver comparison · pass ${k + 1} of $passes: ${driver.label}"
        ui = PrintUi.Running(label, 0, c.tones.size, "Preparing", 0f)
        PrintService.start(app)
        scope.launch {
            try {
                val items = withContext(Dispatchers.Default) {
                    c.tones.mapIndexed { t, tone ->
                        val bmp = TestPages.comparisonPass(c.panels[t], tone, c.drivers, k, c.correction)
                        store.saveBitmapItem(bmp, "Comparison ${tone.letter}${k + 1}", ItemKind.WEB_PAGE).also { bmp.recycle() }
                    }
                }
                // Tone is already in each picture, so print with none on top.
                val s = PrintSettings(
                    margin = MarginPreset.DEFAULT, quality = c.quality, paperType = c.paperType,
                    lastPageFirst = false, toneOverride = PrintTone.A,
                )
                lastReport = runner.printSheets(
                    LayoutEngine.plan(items, s).sheets, s, rotate180 = false,
                    onProgress = { p -> ui = PrintUi.Running(label, p.page, p.total, p.stage, p.fraction, p.notice, p.printed) },
                    isCancelled = { cancelFlag.get() },
                    driver = driver.id, correction = c.correction,
                )
                printer.refresh()
                c.pass = k + 1
                ui = if (c.pass < passes) {
                    PrintUi.WaitingReload(c.pass + 1, passes, c.drivers[c.pass].label, c.tones.map { it.letter })
                } else {
                    endComparison()
                    val msg = StringBuilder(
                        "Driver comparison printed: ${c.tones.size} sheet(s), $passes driver(s) each. " +
                            "Find the box closest to your phone, then pick its driver and the sheet's tone letter in Settings.",
                    )
                    if (c.skipped.isNotEmpty()) msg.append(" Not in this build, so left out: ").append(c.skipped.joinToString())
                    PrintUi.Done(msg.toString())
                }
            } catch (e: PrinterReportedProblem) {
                lastReport = e.report
                endComparison()
                printer.refresh()
                ui = PrintUi.Failed(e.message ?: "The printer reports a problem.")
            } catch (e: PrintCancelled) {
                endComparison()
                clearPrinter()
                ui = PrintUi.Failed("Driver comparison cancelled during pass ${k + 1} of $passes.")
            } catch (e: Throwable) {
                endComparison()
                clearPrinter()
                ui = PrintUi.Failed("Driver comparison stopped in pass ${k + 1} of $passes (${driver.label}): ${e.message ?: "printing failed"}.")
            }
        }
    }

    private fun endComparison() {
        comparison?.panels?.forEach { it.recycle() }
        comparison = null
    }

    /**
     * Tone sheets for every driver: one page per Canon driver showing [picture] (or [fallback], or
     * a built-in chart) six times, as print tones A–F, with the driver's series and id in the
     * heading. Tone is applied by the app, so each page is a single ordinary print; the pages
     * print back to back, each with its own driver, and no reloading is needed.
     */
    fun printToneSheets(picture: Uri?, fallback: JobItem?, quality: Quality, paperType: PaperType) {
        val correction = ColorCorrect.saved(app)
        val combos = CanonDriver.entries.map { d ->
            CalCombo("${d.label} · tones A–F", "Driver ${d.id} · colour correction: ${correction.label}", d.id, correction)
        }
        printCalibration(
            "Tone sheets", fallback, quality, paperType, combos, picture = picture,
            page = { pic, combo ->
                TestPages.colourMatch(pic, combo.title, combo.subtitle + " · pick the closest panel")
            },
        )
    }

    /**
     * Prints one labelled reference page per colour-correction mode, all on the currently-selected
     * driver, so the user can pick the mode that fixes the hues (see [ColorCorrect]).
     */
    fun printCorrectionTest(photo: JobItem?, quality: Quality, paperType: PaperType) {
        val driver = CanonDriver.saved(app)
        val combos = ColorCorrect.entries.map { cc -> CalCombo("Colour: ${cc.label}", "Driver: ${driver.label}", driver.id, cc) }
        printCalibration("Colour test", photo, quality, paperType, combos)
    }

    /**
     * Prints each [combos] entry as its own one-page job with that entry's driver and correction.
     * Entries are printed independently: if one driver/mode is rejected, the rest still print and
     * the skipped ones are listed in the done message.
     */
    private fun printCalibration(
        baseLabel: String,
        photo: JobItem?,
        quality: Quality,
        paperType: PaperType,
        combos: List<CalCombo>,
        /** A picture the user chose for this print; used instead of [photo] when it can be read. */
        picture: Uri? = null,
        page: (android.graphics.Bitmap?, CalCombo) -> android.graphics.Bitmap = { pic, combo ->
            TestPages.calibrationPage(pic, combo.title, combo.subtitle)
        },
    ) {
        if (busy || combos.isEmpty()) return
        cancelFlag.set(false)
        ui = PrintUi.Running(baseLabel, 0, combos.size, "Preparing", 0f)
        PrintService.start(app)
        scope.launch {
            try {
                val items = withContext(Dispatchers.Default) {
                    val item = picture?.let { runCatching { store.importUris(listOf(it)).items.firstOrNull() }.getOrNull() } ?: photo
                    val pic = item?.let { runCatching { store.decode(it, 900, useCache = false) }.getOrNull() }
                    val list = combos.map { combo ->
                        val bmp = page(pic, combo)
                        store.saveBitmapItem(bmp, combo.title, ItemKind.WEB_PAGE).also { bmp.recycle() }
                    }
                    pic?.recycle()
                    list
                }
                var ok = 0
                val fails = mutableListOf<String>()
                for ((i, combo) in combos.withIndex()) {
                    if (cancelFlag.get()) break
                    val s = PrintSettings(
                        margin = MarginPreset.DEFAULT, quality = quality, paperType = paperType,
                        lastPageFirst = false, toneOverride = PrintTone.A,
                    )
                    val plan = LayoutEngine.plan(listOf(items[i]), s)
                    try {
                        lastReport = runner.printSheets(
                            plan.sheets, s, rotate180 = false,
                            onProgress = { p ->
                                ui = PrintUi.Running("$baseLabel ${i + 1}/${combos.size}: ${combo.title}", p.page, p.total, p.stage, p.fraction, p.notice, p.printed)
                            },
                            isCancelled = { cancelFlag.get() },
                            driver = combo.driver, correction = combo.correction,
                        )
                        ok++
                    } catch (e: PrintCancelled) {
                        throw e
                    } catch (e: Throwable) {
                        fails.add("${combo.title} — ${e.message ?: "failed"}")
                    }
                }
                printer.refresh()
                ui = if (cancelFlag.get()) {
                    PrintUi.Failed("Calibration cancelled after $ok page(s).")
                } else {
                    val msg = StringBuilder("Printed $ok of ${combos.size} page(s). Compare them, then pick the best in Settings.")
                    if (fails.isNotEmpty()) msg.append(" Skipped: ").append(fails.joinToString("; "))
                    PrintUi.Done(msg.toString())
                }
            } catch (e: PrintCancelled) {
                clearPrinter()
                ui = PrintUi.Failed("Calibration cancelled.")
            } catch (e: Throwable) {
                clearPrinter()
                ui = PrintUi.Failed(e.message ?: "Calibration failed.")
            }
        }
    }

    /** Sends a raw printer file (e.g. made on a PC) unchanged. For diagnostics. */
    fun sendRawFile(uri: Uri) {
        if (busy) return
        cancelFlag.set(false)
        ui = PrintUi.Running("Sending file", 1, 1, "Copying", 0f)
        PrintService.start(app)
        scope.launch {
            val tmp = File(app.cacheDir, "raw_upload.prn")
            try {
                withContext(Dispatchers.IO) {
                    app.contentResolver.openInputStream(uri)?.use { i -> tmp.outputStream().use { i.copyTo(it) } }
                        ?: error("Cannot open the file")
                    val size = tmp.length().coerceAtLeast(1)
                    printer.busy = true
                    try {
                        printer.send(
                            tmp,
                            onProgress = { sent -> ui = PrintUi.Running("Sending file", 1, 1, "Sending", sent.toFloat() / size) },
                            shouldContinue = { !cancelFlag.get() },
                        )
                    } finally {
                        printer.busy = false
                    }
                }
                ui = PrintUi.Done("File sent (${tmp.length()} bytes). Check the printer.")
            } catch (e: Exception) {
                ui = PrintUi.Failed(if (cancelFlag.get()) "Cancelled." else e.message ?: "Sending failed.")
            } finally {
                tmp.delete()
            }
        }
    }

    fun close() = printer.close()

    /** After a cancel or failure: drop any half-sent page from the printer's USB buffer. */
    private suspend fun clearPrinter() = withContext(Dispatchers.IO) {
        printer.cancelOnPrinter()
        printer.refresh()
    }

    private fun sentMessage(r: JobReport): String =
        if (r.confirmedByPrinter) "Printed ${r.pages} page(s). The printer confirmed each one." else "Sent ${r.pages} page(s) to the printer (%.1f MB). It should start printing within a few seconds. ".format(r.bytes / 1_048_576.0) +
            "If nothing happens, open Printer diagnostics → Last print job."

    private fun run(sheets: List<Sheet>, s: PrintSettings, rotate: Boolean, label: String, onDone: (JobReport) -> Unit) {
        cancelFlag.set(false)
        ui = PrintUi.Running(label, 0, sheets.size, "Starting", 0f)
        PrintService.start(app)
        scope.launch {
            try {
                val report = runner.printSheets(
                    sheets, s, rotate,
                    onProgress = { p ->
                        ui = PrintUi.Running(label, p.page, p.total, p.stage, p.fraction, p.notice, p.printed)
                    },
                    isCancelled = { cancelFlag.get() },
                )
                lastReport = report
                printer.refresh()
                onDone(report)
            } catch (e: PrinterReportedProblem) {
                lastReport = e.report
                pendingBacks = null
                printer.refresh()
                ui = PrintUi.Failed(e.message ?: "The printer reports a problem.")
            } catch (e: PrintCancelled) {
                pendingBacks = null
                clearPrinter()
                ui = PrintUi.Failed(
                    "Printing cancelled. If a sheet is still half-way in the printer, press the printer's Stop button to push it out " +
                        "before printing again.",
                )
            } catch (e: Throwable) {
                pendingBacks = null
                clearPrinter()
                ui = PrintUi.Failed(
                    (e.message ?: "Printing failed.") +
                        " If the printer's light is blinking or a sheet is stuck, remove it, press the Stop button and try again.",
                )
            }
        }
    }
}
