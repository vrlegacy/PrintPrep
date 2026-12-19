package io.printprep.app.print

import io.printprep.app.model.ColorMode
import io.printprep.app.model.MarginPreset
import io.printprep.app.model.PaperSize
import io.printprep.app.model.PaperType
import io.printprep.app.model.PrintSettings
import io.printprep.app.model.PrintTone
import io.printprep.app.model.Quality

/**
 * Maps the app's settings onto the Gutenprint options for [Gutenprint.DRIVER]. The option names and
 * values come from probing the driver in the GitHub build (see native/probe/probe.c).
 */
object DriverSettings {

    /** The dithering used for everything except ink saver; see [options]. */
    const val DITHER = "EvenTone"

    /** Gutenprint's per-ink multipliers, all set together by a colour option's [PrintTone.ink]. */
    val INK_DENSITY = listOf("CyanDensity", "MagentaDensity", "YellowDensity", "BlackDensity")

    /**
     * [calibrated]: a colour calibration table (see [ColorCalibration]) is applied to the picture, so
     * the driver's own colour correction is turned off ("Uncorrected" keeps its ink limits and
     * per-ink linearisation; "Raw" would not) and the colour option is not applied on top.
     */
    fun options(s: PrintSettings, colour: PrintTone = PrintTone.A, calibrated: Boolean = false): List<Pair<String, String>> {
        val blackInk = isBlackInk(s)
        val media = media(s)
        val resolution = resolution(s)
        return buildList {
            add("PageSize" to pageSize(s.paper))
            add("MediaType" to media)
            add("InputSlot" to "Rear")
            add("Quality" to "None") // "Manual control", so our Resolution choice is used
            add("Resolution" to resolution)
            add("PrintingMode" to if (blackInk) "BW" else "Color")
            add("InkType" to if (blackInk) "Gray" else "CMYK")
            // The driver keeps its own ColorCorrection unless a calibration table replaces it;
            // otherwise brightness and ink come from the colour option below.
            if (calibrated) add("ColorCorrection" to "Uncorrected")
            add("InputImageType" to "RGB")
            add("ChannelBitDepth" to "8")
            add("JobMode" to "Job") // one job per page, framed by stp_start_job / stp_end_job (see gp_jni.c)
            add("FullBleed" to if (borderless(s)) "true" else "false")
            // Smoother tones and less visible grain than the driver's default dithering, which is
            // what makes photos look coarse. Optional ("?"): the native side applies it only if
            // this driver offers it, so it can never make a page fail. Ink saver keeps the faster default.
            if (s.quality != Quality.INK_SAVER) add("?DitherAlgorithm" to DITHER)
            // The colour option, as the driver's own Gamma and ink amounts (see PrintTone). Optional
            // like the dithering: the native side checks each against the driver's own range.
            if (!calibrated) {
                colour.gamma?.let { add("?Gamma" to it.toString()) }
                if (colour.ink != 1.0) {
                    val inks = if (blackInk) listOf("BlackDensity") else INK_DENSITY
                    inks.forEach { add("?$it" to colour.ink.toString()) }
                }
            }
        }
    }

    fun isBlackInk(s: PrintSettings) = s.color == ColorMode.BLACK_ONLY || s.color == ColorMode.BW_DOCUMENT

    fun media(s: PrintSettings) = when (s.paperType) {
        PaperType.PLAIN -> "Plain"
        PaperType.GLOSSY -> "PhotoPlusGloss2"
        PaperType.MATTE -> "PhotopaperMatte"
        PaperType.OTHER_PHOTO -> "PhotopaperOther"
    }

    fun resolution(s: PrintSettings): String {
        val photoPaper = s.paperType != PaperType.PLAIN
        return when (s.quality) {
            Quality.INK_SAVER -> "300x300dpi"
            Quality.STANDARD -> "600x600dpi"
            Quality.HIGH -> "600x600dpi_high"
            Quality.PHOTO -> if (photoPaper) "600x600dpi_photo" else "600x600dpi_high"
            Quality.BEST_PHOTO -> when {
                s.paperType == PaperType.GLOSSY -> "600x600dpi_photohigh2"
                photoPaper -> "600x600dpi_photohigh"
                else -> "600x600dpi_high"
            }
        }
    }

    /** Borderless only on photo paper with no margins; plain paper keeps the printer's minimum edge. */
    fun borderless(s: PrintSettings) = s.margin == MarginPreset.NONE && s.paperType != PaperType.PLAIN

    fun pageSize(p: PaperSize) = when (p) {
        PaperSize.A4 -> "A4"
        PaperSize.PHOTO_4X6 -> "w288h432"
    }

    /** Pixels per inch of the page image we hand the driver. */
    fun imageDpi(s: PrintSettings) = if (s.quality == Quality.INK_SAVER) 300 else 600
}
