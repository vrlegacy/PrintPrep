package io.printprep.app.print

import android.content.Context
import io.printprep.app.model.PrintSettings

/**
 * Colour calibration tables: one per paper type and print quality, made with tools/calibration by
 * scanning a chart printed by Canon's own driver next to the same chart printed by this app. A
 * table maps each picture colour to the one that makes Gutenprint's print match Canon's, and is
 * applied to every row in native code (app/src/main/cpp/lut3d.h) before the driver sees it.
 *
 * Tables ship as assets/calibration/<MediaType>_<Resolution>.lut (Gutenprint's names, e.g.
 * Plain_600x600dpi.lut). Without a table for the chosen paper and quality, printing is exactly as
 * before. Black-ink printing never uses one.
 */
object ColorCalibration {

    /** Size of a table file: 33 x 33 x 33 nodes of 3 bytes (LUT3D_BYTES in lut3d.h). */
    const val TABLE_BYTES = 33 * 33 * 33 * 3

    class Table(val name: String, val table: ByteArray)

    private val cache = HashMap<String, Table?>()

    /** The asset name of the table for these settings, or null when none can apply. */
    fun assetName(s: PrintSettings): String? =
        if (DriverSettings.isBlackInk(s)) null
        else "calibration/${DriverSettings.media(s)}_${DriverSettings.resolution(s)}.lut"

    /** The table for these settings, or null if the build has none (or it is damaged). */
    @Synchronized
    fun load(context: Context, s: PrintSettings): Table? {
        val name = assetName(s) ?: return null
        return cache.getOrPut(name) {
            runCatching { context.assets.open(name).use { it.readBytes() } }.getOrNull()
                ?.takeIf { it.size == TABLE_BYTES }
                ?.let { Table(name.substringAfter('/'), it) }
        }
    }
}
