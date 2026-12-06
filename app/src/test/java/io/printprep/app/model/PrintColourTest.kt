package io.printprep.app.model

import io.printprep.app.print.DriverSettings
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Checks that the four colour-correction options really change the pixels sent to the printer
 * driver (not just a label), in the intended direction, and that the driver options are the ones
 * the app means to send.
 */
class PrintColourTest {

    private fun rgb(r: Int, g: Int, b: Int) = (0xFF shl 24) or (r shl 16) or (g shl 8) or b
    private fun r(c: Int) = (c shr 16) and 0xFF
    private fun g(c: Int) = (c shr 8) and 0xFF
    private fun b(c: Int) = c and 0xFF
    private fun luma(c: Int) = (r(c) * 77 + g(c) * 150 + b(c) * 29) shr 8
    private fun chroma(c: Int) = maxOf(r(c), g(c), b(c)) - minOf(r(c), g(c), b(c))

    private val grey = rgb(110, 110, 110)
    private val skin = rgb(190, 140, 110)
    private val sky = rgb(70, 130, 200)

    @Test fun fourOptionsWithBrighterAsDefault() {
        assertEquals(listOf("A", "B", "C", "D"), PrintTone.entries.map { it.letter })
        assertEquals(PrintTone.B, PrintTone.DEFAULT)
    }

    @Test fun naturalChangesNothing() {
        for (c in listOf(grey, skin, sky, rgb(0, 0, 0), rgb(255, 255, 255))) {
            assertEquals(c and 0xFFFFFF, PrintTone.A.apply(c))
        }
        assertTrue(PrintTone.A.isIdentity)
    }

    @Test fun everyOptionGivesDifferentPixels() {
        for (c in listOf(grey, skin, sky)) {
            val outs = PrintTone.entries.map { it.apply(c) }
            assertEquals("each option must change $c differently", outs.size, outs.toSet().size)
        }
        PrintTone.entries.filter { it != PrintTone.A }.forEach { assertFalse(it.isIdentity) }
    }

    @Test fun brighterOptionsLiftMidtonesButKeepBlackAndWhite() {
        for (t in listOf(PrintTone.B, PrintTone.C, PrintTone.D)) {
            assertTrue("${t.label} should lighten midtones", luma(t.apply(grey)) > luma(grey))
            assertEquals(0, t.apply(rgb(0, 0, 0)))
            assertEquals(0xFFFFFF, t.apply(rgb(255, 255, 255)))
        }
        // D is the lightest, A the darkest.
        assertTrue(luma(PrintTone.D.apply(grey)) > luma(PrintTone.B.apply(grey)))
    }

    @Test fun vividHasStrongestColourAndSoftTheCalmest() {
        val vivid = chroma(PrintTone.C.apply(sky))
        assertTrue(vivid > chroma(PrintTone.A.apply(sky)))
        assertTrue(vivid > chroma(PrintTone.B.apply(sky)))
        assertTrue(chroma(PrintTone.D.apply(sky)) < chroma(PrintTone.B.apply(sky)))
    }

    @Test fun driverGetsSmoothDitheringAndNoColourCorrectionOverride() {
        val std = DriverSettings.options(PrintSettings(quality = Quality.STANDARD)).toMap()
        assertEquals(DriverSettings.DITHER, std["?DitherAlgorithm"])
        assertFalse(std.containsKey("ColorCorrection"))
        val photo = DriverSettings.options(PrintSettings(quality = Quality.BEST_PHOTO, paperType = PaperType.GLOSSY)).toMap()
        assertEquals(DriverSettings.DITHER, photo["?DitherAlgorithm"])
        assertEquals("600x600dpi_photohigh2", photo["Resolution"])
        val saver = DriverSettings.options(PrintSettings(quality = Quality.INK_SAVER)).toMap()
        assertFalse(saver.containsKey("?DitherAlgorithm"))
        assertNotEquals(std["Resolution"], saver["Resolution"])
    }
}
