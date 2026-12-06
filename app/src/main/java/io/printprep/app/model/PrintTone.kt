package io.printprep.app.model

import android.content.Context

/**
 * The print colour correction, shown in Settings as four options. Each option is a set of settings
 * for the Gutenprint driver itself (see DriverSettings.options), so it changes how the driver turns
 * the picture into ink, not just the picture:
 *
 * - [gamma]: Gutenprint's "Gamma". Larger is brighter. For the Canon G-series Gutenprint 5.3.5
 *   inherits a printer gamma of 0.60, which makes every print dark; null keeps that default.
 * - [ink]: multiplier for each ink (Gutenprint's Cyan/Magenta/Yellow/BlackDensity, default 1.0).
 *   Below 1 lays down less ink, so midtones don't fill in and look muddy.
 *
 * [A] is exactly the driver's own behaviour (how the app printed before). Previews, PDFs and saved
 * images are never affected.
 */
enum class PrintTone(val letter: String, val label: String, val note: String, val gamma: Double?, val ink: Double) {
    A("A", "Original", "The driver's own colour, as the app printed before", null, 1.00),
    B("B", "Brighter", "Lifts the driver's dark default (recommended)", 0.85, 1.00),
    C("C", "Much brighter", "Neutral gamma and a little less ink", 1.00, 0.90),
    D("D", "Lightest", "Brightest, with less ink for dull or muddy prints", 1.20, 0.80);

    /** True when the driver gets no extra settings (option A). */
    val isDriverDefault: Boolean get() = gamma == null && ink == 1.0

    companion object {
        /** Prints come out dark with the driver's default, so new installs start one step brighter. */
        val DEFAULT = B
        private const val KEY = "printColour"

        fun saved(context: Context): PrintTone =
            context.getSharedPreferences("printprep", Context.MODE_PRIVATE).getString(KEY, null)
                ?.let { n -> entries.firstOrNull { it.name == n } } ?: DEFAULT

        fun save(context: Context, t: PrintTone) {
            context.getSharedPreferences("printprep", Context.MODE_PRIVATE).edit().putString(KEY, t.name).apply()
        }
    }
}
