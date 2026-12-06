using PrintPrep.Core;
using PrintPrep.Core.Driver;

namespace PrintPrep.App.Views;

/// <summary>
/// The print-prep option tabs, matching the Android editor's tabs (Quick, Layout, Fit, Paper &amp; quality,
/// Colour, Pages) and their wording, adjusted for printing through the Windows driver.
/// </summary>
public static class SettingsPanels
{
    public static IReadOnlyList<(string Title, Form Form)> Build(AppState state) =>
    [
        ("Quick", Quick(state)),
        ("Layout", Layout(state)),
        ("Fit", Fit(state)),
        ("Paper & quality", Paper(state)),
        ("Colour", Colour(state)),
        ("Pages", Pages(state)),
    ];

    private static PrintSettings S(AppState state) => state.Settings;

    private static void LayoutChoice(Form f, AppState state) =>
        f.Choice("Photos / pages per sheet", Presets.All, p => p.Label, () => S(state).Layout,
            p => state.Update(s => s.WithLayout(p)));

    private static void OrientationChoice(Form f, AppState state) =>
        f.Choice("Orientation", Enum.GetValues<PaperOrientation>(), o => o.Label(), () => S(state).Orientation,
            o => state.Update(s => s with { Orientation = o }));

    private static void FitChoice(Form f, AppState state) =>
        f.Choice("Fit", Enum.GetValues<FitMode>(), m => m.Label(), () => S(state).Fit,
            m => state.Update(s => s with { Fit = m }));

    private static void Margins(Form f, AppState state)
    {
        f.Choice("Margins", Enum.GetValues<MarginPreset>(), m => m.Label(), () => S(state).Margin,
            m => state.Update(s => s with { Margin = m }));
        f.Slider("Custom margin", 0, 25, 1, () => S(state).CustomMarginMm,
            v => state.Update(s => s with { CustomMarginMm = Math.Round(v) }), v => $"{v:0} mm",
            visible: () => S(state).Margin == MarginPreset.Custom);
    }

    private static void QualityChoice(Form f, AppState state, string label) =>
        f.Choice(label, Enum.GetValues<Quality>(), q => q.Label(), () => S(state).Quality,
            q => state.Update(s => s with { Quality = q }));

    private static void CopiesStepper(Form f, AppState state) =>
        f.Stepper("Copies", 1, 99, () => S(state).Copies, v => state.Update(s => s with { Copies = v }));

    // ------------------------------------------------------------------ tabs

    private static Form Quick(AppState state)
    {
        var f = new Form();
        f.Choice<ColorMode>("Colour", [ColorMode.Color, ColorMode.Grayscale], c => c.Label(),
            () => S(state).Color == ColorMode.Color ? ColorMode.Color : ColorMode.Grayscale, state.SetColor);
        LayoutChoice(f, state);
        OrientationChoice(f, state);
        f.Choice<bool>("Sides", [false, true], both => both ? "Both sides" : "One side", () => S(state).Duplex != Duplex.Off,
            both => state.Update(s => s with
            {
                Duplex = !both ? Duplex.Off : s.Duplex == Duplex.Off ? Duplex.LongEdge : s.Duplex,
            }));
        f.Hint("The G2010 can't print both sides by itself: PrintPrep prints the fronts, then shows you how to flip the stack for the backs. Flip direction (long or short edge) is in the Pages tab.",
            visible: () => S(state).Duplex != Duplex.Off);
        FitChoice(f, state);
        Margins(f, state);
        QualityChoice(f, state, "Print quality");
        f.Hint("Follows colour: Standard for colour, Ink saver for black and white. You can change it.");
        CopiesStepper(f, state);
        DriverSummary(f, state);
        return f;
    }

    /// <summary>What Canon's driver will be told, in its own words, so the app and Canon's dialog can be compared.</summary>
    private static void DriverSummary(Form f, AppState state) =>
        f.DynamicHint(() => state.Driver.Summary(S(state), state.Plan.Landscape) is { } line
            ? $"Canon driver settings for this job:\n{line}"
            : null, boxed: true);

    private static Form Layout(AppState state)
    {
        var f = new Form();
        LayoutChoice(f, state);
        OrientationChoice(f, state);
        f.Switch("Repeat one photo to fill the sheet", () => S(state).RepeatToFill,
            v => state.Update(s => s with { RepeatToFill = v }),
            hint: "For passport photos or stickers: add one photo, get a full sheet");
        f.Slider("Gap between photos", 0, 10, 1, () => S(state).GapMm,
            v => state.Update(s => s with { GapMm = Math.Round(v) }), v => $"{v:0} mm");
        f.Switch("Border around each item", () => S(state).Border, v => state.Update(s => s with { Border = v }));
        f.Switch("Cut lines", () => S(state).CutLines, v => state.Update(s => s with { CutLines = v }),
            hint: "Light dashed lines to cut along");
        return f;
    }

    private static Form Fit(AppState state)
    {
        var f = new Form();
        FitChoice(f, state);
        f.Hint("Fit shows the whole photo. Fill covers the frame and crops the edges.");
        f.Switch("Auto-rotate to match the frame", () => S(state).AutoRotate,
            v => state.Update(s => s with { AutoRotate = v }),
            hint: "Turns landscape photos sideways in portrait frames, and the reverse");
        f.Slider("Scale", 25, 200, 5, () => S(state).ScalePercent,
            v => state.Update(s => s with { ScalePercent = (int)(Math.Round(v / 5) * 5) }), v => $"{v:0}%");
        Margins(f, state);
        f.Hint("Borderless needs photo paper; most printers still leave a tiny edge on plain paper. PrintPrep turns on Canon's Borderless Printing for this.",
            visible: () => S(state).Margin == MarginPreset.None);
        return f;
    }

    private static Form Paper(AppState state)
    {
        var f = new Form();
        f.Choice("Paper size", Enum.GetValues<PaperSize>(), p => p.Label(), () => S(state).Paper,
            p => state.Update(s => s with { Paper = p }));
        f.Choice("Paper type", Enum.GetValues<PaperType>(), t => t.Label(), () => S(state).PaperType,
            t => state.Update(s => s.WithPaperType(t)));
        f.DynamicChoice("Canon Media Type", () => MediaTypeNames(state),
            () => state.Driver.Caps?.Choose(S(state), state.Plan.Landscape).MediaType?.DisplayName,
            name =>
            {
                var option = state.Driver.Caps?.Options(DriverCapabilities.MediaType).FirstOrDefault(o => o.DisplayName == name);
                if (option != null) state.Update(s => s.WithDriverMediaType(name, DriverCapabilities.InferPaperType(option)));
            },
            visible: () => MediaTypeNames(state).Count > 0);
        f.Hint("The paper list from Canon's own driver. Picking a paper type above chooses the closest one here; pick here for an exact Canon paper.",
            visible: () => MediaTypeNames(state).Count > 0);
        QualityChoice(f, state, "Quality");
        f.DynamicHint(() => $"Ink use: {S(state).Quality.InkHint()}.");
        DriverSummary(f, state);
        return f;
    }

    private static IReadOnlyList<string> MediaTypeNames(AppState state) =>
        state.Driver.Caps?.Options(DriverCapabilities.MediaType).Select(o => o.DisplayName).ToList() ?? [];

    private static Form Colour(AppState state)
    {
        var f = new Form();
        f.Choice("Colour", Enum.GetValues<ColorMode>(), c => c.Label(), () => S(state).Color, state.SetColor);
        f.Hint("Previews in black and white. When printing, Canon's driver is set to grayscale/black.",
            visible: () => S(state).Color == ColorMode.BlackOnly);
        f.Slider("Brightness", -0.5, 0.5, 0.05, () => S(state).Brightness,
            v => state.Update(s => s with { Brightness = Math.Round(v, 2) }), v => $"{v * 100:0}");
        f.Slider("Contrast", 0.5, 2, 0.05, () => S(state).Contrast,
            v => state.Update(s => s with { Contrast = Math.Round(v, 2) }), v => $"{v:0.00}×");
        f.Button("Reset brightness & contrast", () => state.Update(s => s with { Brightness = 0, Contrast = 1 }));
        return f;
    }

    private static Form Pages(AppState state)
    {
        var f = new Form();
        f.Choice("Pages", Enum.GetValues<PageSet>(), p => p.Label(), () => S(state).PageSet,
            p => state.Update(s => s with { PageSet = p }));
        f.Text("Pages, e.g. 1-5, 8, 11-13", () => S(state).PageRange, v => state.Update(s => s with { PageRange = v }),
            () => state.Plan.RangeError, "Numbers are the items in the order on the Media screen",
            visible: () => S(state).PageSet == PageSet.Custom);
        CopiesStepper(f, state);
        f.Switch("Collate", () => S(state).Collate, v => state.Update(s => s with { Collate = v }),
            hint: "On: 1-2-3, 1-2-3. Off: 1-1, 2-2, 3-3", enabled: () => S(state).Copies > 1);
        f.Switch("Print last page first", () => S(state).LastPageFirst, v => state.Update(s => s with { LastPageFirst = v }),
            hint: "The G2010 stacks pages face up: this leaves page 1 on top. Remembered for next time.");
        f.Choice("Two-sided", Enum.GetValues<Duplex>(), d => d.Label(), () => S(state).Duplex,
            d => state.Update(s => s with { Duplex = d }));
        f.Switch("Reverse order of back sides", () => S(state).ReverseBackOrder,
            v => state.Update(s => s with { ReverseBackOrder = v }),
            hint: "Turn on if the backs come out in the wrong order after you reload the stack",
            visible: () => S(state).Duplex != Duplex.Off);
        f.Switch("Rotate back sides 180°", () => S(state).RotateBack180, v => state.Update(s => s with { RotateBack180 = v }),
            visible: () => S(state).Duplex != Duplex.Off);
        f.DynamicHint(() => TwoSidedText(state.Plan.TwoSided), boxed: true);
        return f;
    }

    /// <summary>The Android app's "How two-sided printing will run" card, as text.</summary>
    public static string? TwoSidedText(TwoSidedPlan? t)
    {
        if (t == null) return null;
        var lines = new List<string>
        {
            "How two-sided printing will run",
            $"Pass 1 (fronts): pages {string.Join(", ", t.Pass1)}",
            "Then flip the stack and reload it in the rear tray.",
        };
        lines.Add(t.Pass2.Count == 0
            ? "Pass 2: nothing (only one page)."
            : $"Pass 2 (backs): pages {string.Join(", ", t.Pass2.Select(n => n == TwoSidedPlan.BlankBack ? "blank" : n.ToString()))}{(t.RotateBacks ? " — rotated 180°" : "")}");
        if (t.BlankBackSheet is { } b) lines.Add($"Odd page count: put the whole stack back — sheet {b} just passes through blank.");
        return string.Join("\n", lines);
    }
}
