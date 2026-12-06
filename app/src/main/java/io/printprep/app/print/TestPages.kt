package io.printprep.app.print

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.Rect
import android.graphics.RectF
import android.graphics.Typeface
import io.printprep.app.model.CanonDriver
import io.printprep.app.model.ColorCorrect
import io.printprep.app.model.PrintTone

/** Simple generated pages for the two-sided setup test and the printer test page (A4 at 100 DPI). */
object TestPages {
    private const val W = 827
    private const val H = 1169

    /** Four pages = two sheets: "Sheet 1 FRONT", "Sheet 1 BACK", "Sheet 2 FRONT", "Sheet 2 BACK". */
    fun duplexTest(): List<Pair<String, Bitmap>> = listOf(
        "Sheet 1 FRONT" to labelled("SHEET 1", "FRONT"),
        "Sheet 1 BACK" to labelled("SHEET 1", "BACK"),
        "Sheet 2 FRONT" to labelled("SHEET 2", "FRONT"),
        "Sheet 2 BACK" to labelled("SHEET 2", "BACK"),
    )

    private fun labelled(top: String, bottom: String): Bitmap {
        val b = Bitmap.createBitmap(W, H, Bitmap.Config.ARGB_8888)
        val c = Canvas(b)
        c.drawColor(Color.WHITE)
        val p = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            color = Color.BLACK
            textAlign = Paint.Align.CENTER
            typeface = Typeface.DEFAULT_BOLD
        }
        // big arrow pointing to the top edge
        val arrow = Path().apply {
            moveTo(W / 2f, 120f); lineTo(W / 2f + 140f, 320f); lineTo(W / 2f + 50f, 320f)
            lineTo(W / 2f + 50f, 520f); lineTo(W / 2f - 50f, 520f); lineTo(W / 2f - 50f, 320f)
            lineTo(W / 2f - 140f, 320f); close()
        }
        c.drawPath(arrow, p)
        p.textSize = 110f
        c.drawText(top, W / 2f, 720f, p)
        p.textSize = 150f
        c.drawText(bottom, W / 2f, 900f, p)
        p.textSize = 34f
        p.typeface = Typeface.DEFAULT
        c.drawText("PrintPrep two-sided setup test · arrow = top of the page", W / 2f, 1080f, p)
        return b
    }

    /** Colour bars, grey steps and text, to check the printer works and colours look right. */
    fun printerTest(): Bitmap {
        val b = Bitmap.createBitmap(W, H, Bitmap.Config.ARGB_8888)
        val c = Canvas(b)
        c.drawColor(Color.WHITE)
        val p = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.BLACK; typeface = Typeface.DEFAULT_BOLD; textSize = 64f }
        c.drawText("PrintPrep test page", 60f, 140f, p)
        p.typeface = Typeface.DEFAULT; p.textSize = 30f
        c.drawText("If you can read this, phone → USB → Canon G2010 printing works.", 60f, 200f, p)
        val colors = intArrayOf(Color.CYAN, Color.MAGENTA, Color.YELLOW, Color.BLACK, Color.RED, Color.GREEN, Color.BLUE)
        val bw = (W - 120f) / colors.size
        colors.forEachIndexed { i, col ->
            p.color = col
            c.drawRect(60f + i * bw, 260f, 60f + (i + 1) * bw - 8f, 460f, p)
        }
        for (i in 0 until 10) {
            p.color = Color.rgb(255 - i * 28, 255 - i * 28, 255 - i * 28)
            c.drawRect(60f + i * (W - 120f) / 10, 500f, 60f + (i + 1) * (W - 120f) / 10, 600f, p)
        }
        p.color = Color.BLACK; p.style = Paint.Style.STROKE; p.strokeWidth = 3f
        c.drawRect(20f, 20f, W - 20f, H - 20f, p)
        p.style = Paint.Style.FILL; p.textSize = 26f
        for (i in 0 until 12) c.drawText("Line ${i + 1}: The quick brown fox jumps over the lazy dog 0123456789", 60f, 680f + i * 36f, p)
        return b
    }

    /**
     * Nozzle-check pattern: a block of fine horizontal lines in each ink (black, cyan, magenta,
     * yellow) plus a light grey block. On a healthy head every block is solid and evenly striped;
     * missing nozzles show as white gaps or faint bands, which is the sign a head cleaning is due.
     */
    fun nozzleCheck(): Bitmap {
        val b = Bitmap.createBitmap(W, H, Bitmap.Config.ARGB_8888)
        val c = Canvas(b)
        c.drawColor(Color.WHITE)
        val text = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.BLACK; typeface = Typeface.DEFAULT_BOLD; textSize = 56f }
        c.drawText("PrintPrep nozzle check", 60f, 120f, text)
        text.typeface = Typeface.DEFAULT; text.textSize = 28f
        c.drawText("Every block should be solid and evenly striped. White gaps or faint", 60f, 170f, text)
        c.drawText("bands mean clogged nozzles — run a head cleaning, then check again.", 60f, 206f, text)

        // One labelled block per ink: fine 1px lines, 2px apart, so a dropped nozzle leaves a gap.
        val channels = listOf(
            "Black (K)" to Color.BLACK,
            "Cyan (C)" to Color.rgb(0, 174, 239),
            "Magenta (M)" to Color.rgb(236, 0, 140),
            "Yellow (Y)" to Color.rgb(255, 222, 0),
            "Light grey" to Color.rgb(170, 170, 170),
        )
        val left = 60f
        val right = W - 60f
        val blockH = 120f
        val gap = 48f
        var y = 260f
        val line = Paint().apply { style = Paint.Style.STROKE; strokeWidth = 1f }
        channels.forEach { (name, col) ->
            text.typeface = Typeface.DEFAULT_BOLD; text.textSize = 30f; text.color = Color.BLACK
            c.drawText(name, left, y - 12f, text)
            line.color = col
            var ly = y
            while (ly < y + blockH) {
                c.drawLine(left, ly, right, ly, line)
                ly += 2f
            }
            // a solid swatch beside the lines, as a second reference for density
            val swatch = Paint().apply { color = col; style = Paint.Style.FILL }
            c.drawRect(right - 160f, y, right, y + blockH, swatch)
            c.drawRect(right - 160f, y, right, y + blockH, Paint().apply { style = Paint.Style.STROKE; color = Color.LTGRAY })
            y += blockH + gap
        }
        return b
    }

    /**
     * Colour-match sheet (A4 at 150 DPI): the same picture six times, each with one [PrintTone]
     * already applied, labelled A–F. Printed with no extra tone, so the user can pick the panel that
     * looks most like the original. Uses [photo] if given, plus grey steps and colour patches.
     */
    fun colourMatch(
        photo: Bitmap?,
        title: String = "PrintPrep colour match",
        subtitle: String = "Pick the panel that looks most like the original on your phone, then choose that letter in Settings.",
    ): Bitmap {
        val w = 1240; val h = 1754
        val b = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888)
        val c = Canvas(b)
        c.drawColor(Color.WHITE)
        val text = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.BLACK; typeface = Typeface.DEFAULT_BOLD; textSize = 46f }
        c.drawText(title, 70f, 100f, text)
        text.typeface = Typeface.DEFAULT; text.textSize = 26f
        c.drawText(subtitle, 70f, 145f, text)

        val tones = PrintTone.entries
        val cols = 2; val rows = 3
        val top = 180f; val gap = 30f; val side = 70f
        val pw = (w - side * 2 - gap) / cols
        val ph = (h - top - 60f - gap * (rows - 1)) / rows
        tones.forEachIndexed { i, t ->
            val x = side + (i % cols) * (pw + gap)
            val y = top + (i / cols) * (ph + gap)
            val panel = panel(photo, pw.toInt(), (ph - 56f).toInt())
            if (!t.isIdentity) {
                val px = IntArray(panel.width * panel.height)
                panel.getPixels(px, 0, panel.width, 0, 0, panel.width, panel.height)
                for (k in px.indices) px[k] = (0xFF shl 24) or t.apply(px[k])
                panel.setPixels(px, 0, panel.width, 0, 0, panel.width, panel.height)
            }
            c.drawBitmap(panel, x, y + 56f, null)
            panel.recycle()
            text.typeface = Typeface.DEFAULT_BOLD; text.textSize = 40f
            c.drawText(t.letter, x, y + 42f, text)
            text.typeface = Typeface.DEFAULT; text.textSize = 26f
            c.drawText(t.label, x + 44f, y + 40f, text)
        }
        return b
    }

    /**
     * One calibration page (A4 at 150 DPI): a bold [title] and [subtitle] naming the driver or
     * colour-correction mode under test, above the same reference chart (the job's photo if given,
     * plus grey steps and colour patches). One of these is printed per candidate so the user can
     * lay them side by side and pick the one whose colour matches their phone.
     */
    fun calibrationPage(photo: Bitmap?, title: String, subtitle: String): Bitmap {
        val w = 1240; val h = 1754
        val b = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888)
        val c = Canvas(b)
        c.drawColor(Color.WHITE)
        val text = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.BLACK; typeface = Typeface.DEFAULT_BOLD; textSize = 54f }
        c.drawText(title, 70f, 100f, text)
        text.typeface = Typeface.DEFAULT; text.textSize = 28f
        c.drawText(subtitle, 70f, 150f, text)
        text.textSize = 24f
        c.drawText("Compare with the same picture on your phone, then pick the best option in Settings.", 70f, 190f, text)
        val top = 220f; val side = 70f; val bottom = 60f
        val panel = panel(photo, (w - side * 2).toInt(), (h - top - bottom).toInt())
        c.drawBitmap(panel, side, top, null)
        panel.recycle()
        return b
    }

    // ---------------------------------------------------------------- driver comparison sheet
    //
    // One A4 sheet (150 DPI) per print tone, with one labelled box per Canon driver. The driver is
    // fixed for a whole print job, so the sheet is built up over several passes through the
    // printer: pass k prints only box k (and pass 1 also the heading), the rest of the page white.

    private const val CMP_W = 1240
    private const val CMP_H = 1754
    private const val CMP_SIDE = 60f
    private const val CMP_TOP = 250f
    private const val CMP_BOTTOM = 50f
    private const val CMP_GAP_X = 40f
    private const val CMP_GAP_Y = 36f
    private const val CMP_COLS = 2
    private const val CMP_ROWS = 3
    private const val CMP_LABEL_H = 78f

    /** Most drivers one comparison sheet holds. */
    const val COMPARISON_SLOTS = CMP_COLS * CMP_ROWS

    private val cmpCellW = (CMP_W - CMP_SIDE * 2 - CMP_GAP_X * (CMP_COLS - 1)) / CMP_COLS
    private val cmpCellH = (CMP_H - CMP_TOP - CMP_BOTTOM - CMP_GAP_Y * (CMP_ROWS - 1)) / CMP_ROWS

    private fun cmpCell(i: Int): RectF {
        val x = CMP_SIDE + (i % CMP_COLS) * (cmpCellW + CMP_GAP_X)
        val y = CMP_TOP + (i / CMP_COLS) * (cmpCellH + CMP_GAP_Y)
        return RectF(x, y, x + cmpCellW, y + cmpCellH)
    }

    /** The reference picture for one box with [tone] already applied. Caller recycles it. */
    fun comparisonPanel(photo: Bitmap?, tone: PrintTone): Bitmap {
        val panel = panel(photo, cmpCellW.toInt(), (cmpCellH - CMP_LABEL_H).toInt())
        if (!tone.isIdentity) {
            val px = IntArray(panel.width * panel.height)
            panel.getPixels(px, 0, panel.width, 0, 0, panel.width, panel.height)
            for (k in px.indices) px[k] = (0xFF shl 24) or tone.apply(px[k])
            panel.setPixels(px, 0, panel.width, 0, 0, panel.width, panel.height)
        }
        return panel
    }

    /**
     * What one pass prints on the [tone] sheet: box [index] ([panel] with "series · driver" under
     * it) and, on the first pass only, the heading and a key to the boxes. Everything else is
     * left white so earlier and later passes on the same sheet aren't overprinted.
     */
    fun comparisonPass(
        panel: Bitmap,
        tone: PrintTone,
        drivers: List<CanonDriver>,
        index: Int,
        correction: ColorCorrect,
    ): Bitmap {
        val b = Bitmap.createBitmap(CMP_W, CMP_H, Bitmap.Config.ARGB_8888)
        val c = Canvas(b)
        c.drawColor(Color.WHITE)
        val text = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.BLACK }

        if (index == 0) {
            text.typeface = Typeface.DEFAULT_BOLD; text.textSize = 120f
            c.drawText(tone.letter, CMP_SIDE, 150f, text)
            val lx = CMP_SIDE + text.measureText(tone.letter) + 30f
            text.textSize = 46f
            c.drawText("Tone ${tone.letter} · ${tone.label}", lx, 95f, text)
            text.typeface = Typeface.DEFAULT; text.textSize = 26f
            c.drawText("Driver comparison · colour correction: ${correction.label}", lx, 140f, text)
            text.textSize = 22f
            c.drawText(
                "Each box is the same picture through a different Canon driver, added one pass at a time.",
                CMP_SIDE, 198f, text,
            )
            c.drawText("Pick the box closest to your phone, then choose that driver and tone ${tone.letter} in Settings.", CMP_SIDE, 226f, text)
            // A spare box (fewer drivers than slots) holds the key, so the sheet explains itself.
            if (drivers.size < COMPARISON_SLOTS) {
                val r = cmpCell(COMPARISON_SLOTS - 1)
                text.typeface = Typeface.DEFAULT_BOLD; text.textSize = 28f
                var y = r.top + 40f
                c.drawText("Boxes on this sheet", r.left, y, text)
                text.typeface = Typeface.DEFAULT; text.textSize = 23f
                drivers.forEachIndexed { k, d ->
                    y += 36f
                    c.drawText("${tone.letter}${k + 1}  ${d.label}", r.left, y, text)
                }
                y += 52f
                c.drawText("Every box's label starts with this sheet's", r.left, y, text)
                y += 30f
                c.drawText("letter (${tone.letter}). A different letter means the", r.left, y, text)
                y += 30f
                c.drawText("sheets were reloaded in the wrong order.", r.left, y, text)
            }
        }

        val r = cmpCell(index)
        c.drawBitmap(panel, r.left, r.top, null)
        val d = drivers[index]
        val ly = r.top + panel.height
        text.typeface = Typeface.DEFAULT_BOLD; text.textSize = 30f
        c.drawText("${tone.letter}${index + 1} · ${d.label}", r.left, ly + 36f, text)
        text.typeface = Typeface.DEFAULT; text.textSize = 22f
        c.drawText("Driver: ${d.id}", r.left, ly + 66f, text)
        return b
    }

    /** One panel: the photo (centre-cropped) above grey steps and colour patches. */
    private fun panel(photo: Bitmap?, w: Int, h: Int): Bitmap {
        val b = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888)
        val c = Canvas(b)
        c.drawColor(Color.WHITE)
        val chartH = (h * 0.28f).toInt()
        val picH = h - chartH - 8
        val p = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
        if (photo != null) {
            val scale = maxOf(w.toFloat() / photo.width, picH.toFloat() / photo.height)
            val sw = (w / scale).toInt(); val sh = (picH / scale).toInt()
            val sx = (photo.width - sw) / 2; val sy = (photo.height - sh) / 2
            c.drawBitmap(photo, Rect(sx, sy, sx + sw, sy + sh), Rect(0, 0, w, picH), p)
        } else {
            // No photo in the job: smooth colour gradients and a skin-tone ramp instead.
            val bh = picH / 2f
            for (xx in 0 until w) {
                val f = xx.toFloat() / (w - 1)
                val hue = f * 300f
                p.color = Color.HSVToColor(floatArrayOf(hue, 0.8f, 0.95f))
                c.drawRect(xx.toFloat(), 0f, xx + 1f, bh, p)
                val skin = Color.rgb((250 - 110 * f).toInt(), (215 - 135 * f).toInt(), (185 - 125 * f).toInt())
                p.color = skin
                c.drawRect(xx.toFloat(), bh, xx + 1f, picH.toFloat(), p)
            }
        }
        val y0 = picH + 8f
        val half = chartH / 2f - 2f
        val steps = 11
        val sw = w.toFloat() / steps
        for (k in 0 until steps) {
            val v = 255 - k * 255 / (steps - 1)
            p.color = Color.rgb(v, v, v)
            c.drawRect(RectF(k * sw, y0, (k + 1) * sw, y0 + half), p)
        }
        val patches = intArrayOf(
            Color.rgb(0, 160, 230), Color.rgb(230, 0, 125), Color.rgb(255, 230, 0), Color.rgb(200, 40, 40),
            Color.rgb(40, 150, 60), Color.rgb(40, 60, 170), Color.rgb(225, 175, 140), Color.rgb(120, 80, 50),
        )
        val pw = w.toFloat() / patches.size
        patches.forEachIndexed { k, col ->
            p.color = col
            c.drawRect(RectF(k * pw, y0 + half + 4f, (k + 1) * pw, y0 + chartH.toFloat()), p)
        }
        p.style = Paint.Style.STROKE; p.color = Color.LTGRAY; p.strokeWidth = 1f
        c.drawRect(0.5f, 0.5f, w - 0.5f, h - 0.5f, p)
        return b
    }
}
