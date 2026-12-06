package io.printprep.app.engine

import io.printprep.app.model.FitMode
import io.printprep.app.model.MarginPreset
import io.printprep.app.model.PrintSettings
import io.printprep.app.model.Presets
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import kotlin.math.abs

/** Passport and stamp sheets: fixed photo sizes, a 3 mm page margin, and passport photos 6 across. */
class PassportLayoutTest {

    private fun preset(label: String) = Presets.all.single { it.label == label }

    @Test fun passportIsSixAcrossAtThirtyTwoByThirtySix() {
        val s = PrintSettings().withLayout(preset("Passport 32×36 mm"))
        assertEquals(MarginPreset.MINIMUM, s.margin)
        assertEquals(3f, s.marginMm, 0.001f)
        assertEquals(2f, s.gapMm, 0.001f)
        assertEquals(FitMode.FILL, s.fit)

        // A4 less 3 mm margins is 204 × 291: 6 columns of 32 mm (202 mm with 5 gaps) and 7 rows of 36 mm.
        assertFalse(LayoutEngine.chooseLandscape(emptyList(), s))
        val cells = LayoutEngine.cells(s, false)
        assertEquals(42, cells.size)
        cells.forEach {
            assertEquals(32f, it.width, 0.001f)
            assertEquals(36f, it.height, 0.001f)
            assertTrue(it.left >= 3f && it.top >= 3f && it.right <= 207f && it.bottom <= 294f)
        }
        val firstRow = cells.filter { abs(it.top - cells[0].top) < 0.001f }.sortedBy { it.left }
        assertEquals(6, firstRow.size)
        firstRow.zipWithNext { a, b -> assertEquals(2f, b.left - a.right, 0.001f) }
        assertEquals(cells.minOf { it.left }, 210f - cells.maxOf { it.right }, 0.001f)
    }

    @Test fun stampKeepsItsSizeWithAThreeMillimetreMargin() {
        val s = PrintSettings(margin = MarginPreset.NONE).withLayout(preset("Stamp 25×30 mm"))
        assertEquals(3f, s.marginMm, 0.001f)
        LayoutEngine.cells(s, false).forEach {
            assertEquals(25f, it.width, 0.001f)
            assertEquals(30f, it.height, 0.001f)
            assertTrue(it.left >= 3f && it.top >= 3f)
        }
    }
}
