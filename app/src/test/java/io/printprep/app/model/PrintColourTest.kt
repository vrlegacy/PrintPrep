package io.printprep.app.model

import io.printprep.app.print.ColorCalibration
import io.printprep.app.print.DriverSettings
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Checks that each of the four colour options sends the driver its own Gamma and ink settings
 * (option A none at all, as before), and the other driver options the app means to send.
 */
class PrintColourTest {

    private fun opts(t: PrintTone, s: PrintSettings = PrintSettings()) = DriverSettings.options(s, t).toMap()

    @Test fun fourOptionsWithBrighterAsDefault() {
        assertEquals(listOf("A", "B", "C", "D"), PrintTone.entries.map { it.letter })
        assertEquals(PrintTone.B, PrintTone.DEFAULT)
    }

    @Test fun originalSendsNoColourSettings() {
        val a = opts(PrintTone.A)
        assertTrue(PrintTone.A.isDriverDefault)
        assertNull(a["?Gamma"])
        DriverSettings.INK_DENSITY.forEach { assertNull(a["?$it"]) }
    }

    @Test fun everyOptionGivesTheDriverDifferentSettings() {
        val sent = PrintTone.entries.map { t -> opts(t).filterKeys { it == "?Gamma" || it.endsWith("Density") } }
        assertEquals(sent.size, sent.toSet().size)
    }

    @Test fun laterOptionsAreBrighterWithLessOrEqualInk() {
        var lastGamma = 0.60 // Gutenprint's own default for this printer
        var lastInk = 1.0
        for (t in PrintTone.entries.drop(1)) {
            val g = opts(t)["?Gamma"]!!.toDouble()
            assertTrue("${t.label} gamma", g > lastGamma)
            assertTrue("${t.label} ink", t.ink <= lastInk)
            assertTrue(g in 0.1..4.0)       // Gutenprint's Gamma range
            assertTrue(t.ink in 0.0..2.0)   // Gutenprint's *Density range
            lastGamma = g; lastInk = t.ink
        }
    }

    @Test fun lessInkGoesToEveryColourInkOrJustBlack() {
        val colour = opts(PrintTone.D)
        DriverSettings.INK_DENSITY.forEach { assertEquals("0.8", colour["?$it"]) }
        val bw = opts(PrintTone.D, PrintSettings(color = ColorMode.BLACK_ONLY))
        assertEquals("0.8", bw["?BlackDensity"])
        assertNull(bw["?CyanDensity"])
    }

    @Test fun smoothDitheringAndNoColourCorrectionOverride() {
        val std = opts(PrintTone.B, PrintSettings(quality = Quality.STANDARD))
        assertEquals(DriverSettings.DITHER, std["?DitherAlgorithm"])
        assertFalse(std.containsKey("ColorCorrection"))
        val saver = opts(PrintTone.B, PrintSettings(quality = Quality.INK_SAVER))
        assertFalse(saver.containsKey("?DitherAlgorithm"))
    }

    @Test fun calibratedTurnsOffDriverCorrectionAndColourOption() {
        val c = DriverSettings.options(PrintSettings(), PrintTone.D, calibrated = true).toMap()
        assertEquals("Uncorrected", c["ColorCorrection"]) // never "Raw": that drops the ink limits
        assertNull(c["?Gamma"])
        DriverSettings.INK_DENSITY.forEach { assertNull(c["?$it"]) }
        assertEquals(DriverSettings.DITHER, c["?DitherAlgorithm"])
    }

    @Test fun calibrationTableNamedAfterPaperAndQuality() {
        assertEquals("calibration/Plain_600x600dpi.lut", ColorCalibration.assetName(PrintSettings()))
        assertEquals(
            "calibration/PhotoPlusGloss2_600x600dpi_photohigh2.lut",
            ColorCalibration.assetName(PrintSettings(paperType = PaperType.GLOSSY, quality = Quality.BEST_PHOTO)),
        )
        assertNull(ColorCalibration.assetName(PrintSettings(color = ColorMode.BLACK_ONLY)))
        assertNull(ColorCalibration.assetName(PrintSettings(color = ColorMode.BW_DOCUMENT)))
    }
}
