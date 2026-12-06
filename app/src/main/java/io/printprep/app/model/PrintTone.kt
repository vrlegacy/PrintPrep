package io.printprep.app.model

import android.content.Context
import kotlin.math.pow
import kotlin.math.roundToInt

/**
 * The print colour correction, shown in Settings as four options. Ink on paper spreads ("dot
 * gain"), so the same picture comes out darker and duller on paper than on screen, and the
 * open-source driver doesn't compensate the way Canon's own driver does. Each option rewrites the
 * picture's RGB values just before they go to the driver ([apply], used by the print renderer and
 * the colour check sheet), so the choice really changes the ink laid down. [A] changes nothing.
 * Previews, PDFs and saved images are never affected.
 *
 * [gamma] above 1 lifts the midtones (lighter, without washing out black or white); [saturation]
 * above 1 makes colours stronger, below 1 calmer.
 */
enum class PrintTone(val letter: String, val label: String, val note: String, val gamma: Float, val saturation: Float) {
    A("A", "Natural", "Exactly the picture's own colours", 1.00f, 1.00f),
    B("B", "Brighter", "Lifts the dark look of ink on paper (recommended)", 1.25f, 1.08f),
    C("C", "Vivid", "Brighter with stronger colours", 1.18f, 1.30f),
    D("D", "Light & soft", "Much lighter, calmer colours, for dark photos", 1.45f, 0.95f);

    val isIdentity: Boolean get() = gamma == 1f && saturation == 1f

    private val lut: IntArray by lazy {
        IntArray(256) { v -> (255.0 * (v / 255.0).pow(1.0 / gamma)).roundToInt().coerceIn(0, 255) }
    }
    private val satQ = (saturation * 256).roundToInt()

    /** Applies the tone to one ARGB pixel; returns RGB packed as 0xRRGGBB. */
    fun apply(argb: Int): Int {
        var r = (argb shr 16) and 0xFF
        var g = (argb shr 8) and 0xFF
        var b = argb and 0xFF
        if (satQ != 256) {
            val y = (r * 77 + g * 150 + b * 29) shr 8
            r = (y + (((r - y) * satQ) shr 8)).coerceIn(0, 255)
            g = (y + (((g - y) * satQ) shr 8)).coerceIn(0, 255)
            b = (y + (((b - y) * satQ) shr 8)).coerceIn(0, 255)
        }
        return (lut[r] shl 16) or (lut[g] shl 8) or lut[b]
    }

    companion object {
        /** Prints come out darker than the screen, so new installs start one step lighter. */
        val DEFAULT = B
        // New key: the old six-step tone and five-mode correction settings don't carry over.
        private const val KEY = "printColour"

        fun saved(context: Context): PrintTone =
            context.getSharedPreferences("printprep", Context.MODE_PRIVATE).getString(KEY, null)
                ?.let { n -> entries.firstOrNull { it.name == n } } ?: DEFAULT

        fun save(context: Context, t: PrintTone) {
            context.getSharedPreferences("printprep", Context.MODE_PRIVATE).edit().putString(KEY, t.name).apply()
        }
    }
}
