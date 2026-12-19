package io.printprep.app.print

import android.content.Context
import java.io.File

/** Pulls RGB rows (3 bytes per pixel) for the page being printed. Return false to cancel. */
fun interface RowSource {
    fun getRow(row: Int, out: ByteArray): Boolean
}

/**
 * Thin wrapper around the native Gutenprint library (the open-source Canon driver).
 * The printer data files ship as app assets and are copied to private storage on first use.
 */
object Gutenprint {

    /**
     * The one driver the app prints with. Gutenprint has no G2010 entry; the G3010 is the same
     * printer with Wi-Fi added. (Gutenprint 5.3.5 gives every G-series name the same printer
     * definition, model 17001000, so this is the closest name, not a different colour profile.)
     */
    const val DRIVER = "bjc-PIXMA-G3010"

    /** What Gutenprint resolves [DRIVER] to, as shown in diagnostics and after each print. */
    data class DriverInfo(val id: String, val longName: String, val model: Int) {
        override fun toString() = "$id → $longName (Gutenprint model $model)"
    }

    private var loaded: Boolean? = null
    @Volatile private var initialised = false

    /** True if this build contains the native driver (GitHub builds do). */
    val available: Boolean
        get() {
            loaded?.let { return it }
            val ok = runCatching { System.loadLibrary("printprep_native") }.isSuccess
            loaded = ok
            return ok
        }

    /**
     * Loads the printer data (once) and checks that [driver] is present. Returns an error message,
     * or null when ready. The driver is checked on every call so a newly-selected one is verified.
     */
    @Synchronized
    fun ensureReady(context: Context, driver: String = DRIVER): String? {
        if (!available) return "This build doesn't include the printer driver. Install the APK from the GitHub build."
        if (!initialised) {
            val dir = File(context.filesDir, "gutenprint")
            val marker = File(dir, ".copied-${appVersion(context)}")
            if (!marker.exists()) {
                dir.deleteRecursively()
                val copied = copyAssets(context, "gutenprint", dir)
                if (copied == 0) return "Printer data is missing from this build."
                marker.createNewFile()
            }
            val xml = File(dir, "xml")
            if (!nativeInit(xml.absolutePath)) return "The printer driver failed to start."
            initialised = true
        }
        if (!nativeHasDriver(driver)) return "The selected printer driver ($driver) isn't available in this build."
        return null
    }

    /** Gutenprint's own record for [driver]; null if not loaded or unknown. Call after [ensureReady]. */
    fun driverInfo(driver: String = DRIVER): DriverInfo? {
        if (!initialised) return null
        val raw = runCatching { nativeDriverInfo(driver) }.getOrNull() ?: return null
        val name = raw.substringBeforeLast('|')
        val model = raw.substringAfterLast('|').toIntOrNull() ?: return null
        return DriverInfo(driver, name, model)
    }

    /** The value Gutenprint will really use for setting [key] (text or number) with these [options]. */
    fun effectiveSetting(options: List<Pair<String, String>>, key: String, driver: String = DRIVER): String? =
        if (!initialised) null else runCatching { nativeEffectiveSetting(driver, options.flatten(), key) }.getOrNull()

    fun version(): String = if (available) runCatching { nativeVersion() }.getOrDefault("?") else "not included"

    /** [pageWidth, pageHeight, left, right, top, bottom] in points, measured from the top-left. */
    fun imageableArea(driver: String, options: List<Pair<String, String>>): DoubleArray? =
        nativeImageableArea(driver, options.flatten())

    /**
     * Writes printer data for one page to [out]. [lut] is a colour calibration table applied to
     * every row first (see [ColorCalibration]), or null. Returns null on success, "cancelled", or an error.
     */
    fun printPage(
        driver: String,
        options: List<Pair<String, String>>,
        widthPx: Int,
        heightPx: Int,
        leftPt: Double,
        topPt: Double,
        widthPt: Double,
        heightPt: Double,
        source: RowSource,
        out: File,
        lut: ByteArray? = null,
    ): String? = nativePrintPage(driver, options.flatten(), widthPx, heightPx, leftPt, topPt, widthPt, heightPt, source, out.absolutePath, lut)

    private fun List<Pair<String, String>>.flatten(): Array<String> = flatMap { listOf(it.first, it.second) }.toTypedArray()

    private fun appVersion(context: Context): Long =
        runCatching { context.packageManager.getPackageInfo(context.packageName, 0).longVersionCode }.getOrDefault(0L) xor
            runCatching { context.packageManager.getPackageInfo(context.packageName, 0).lastUpdateTime }.getOrDefault(0L)

    private fun copyAssets(context: Context, path: String, target: File): Int {
        val am = context.assets
        val children = am.list(path) ?: return 0
        if (children.isEmpty()) {
            target.parentFile?.mkdirs()
            return runCatching {
                am.open(path).use { input -> target.outputStream().use { input.copyTo(it) } }
                1
            }.getOrDefault(0)
        }
        target.mkdirs()
        return children.sumOf { copyAssets(context, "$path/$it", File(target, it)) }
    }

    @JvmStatic private external fun nativeInit(dataPath: String): Boolean
    @JvmStatic private external fun nativeVersion(): String
    @JvmStatic private external fun nativeHasDriver(driver: String): Boolean
    @JvmStatic private external fun nativeDriverInfo(driver: String): String?
    @JvmStatic private external fun nativeEffectiveSetting(driver: String, kv: Array<String>, key: String): String?
    @JvmStatic private external fun nativeImageableArea(driver: String, kv: Array<String>): DoubleArray?
    @JvmStatic private external fun nativePrintPage(
        driver: String, kv: Array<String>,
        widthPx: Int, heightPx: Int,
        left: Double, top: Double, width: Double, height: Double,
        source: RowSource, outPath: String, lut: ByteArray?,
    ): String?
}
