using System.Text.RegularExpressions;

namespace PrintPrep.Core;

/// <summary>A rectangle on the sheet, in millimetres from the top-left corner.</summary>
public readonly record struct MmRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
    public bool Contains(double x, double y) => x >= Left && x <= Right && y >= Top && y <= Bottom;
}

/// <summary>One item drawn in one cell. <see cref="Rotation"/> already includes auto-rotate.</summary>
public sealed record Placement(JobItem Item, MmRect Cell, int Rotation);

/// <summary>One printed side of paper. <see cref="Number"/> is 1-based in print order.</summary>
public sealed record Sheet(int Number, double PaperW, double PaperH, IReadOnlyList<Placement> Placements);

/// <summary>
/// Manual two-sided printing: <see cref="Pass1"/> and <see cref="Pass2"/> are sheet numbers in the order they are sent.
/// With an odd page count the last front has no back: instead of asking the user to pull that sheet
/// out, pass 2 feeds it through blank (<see cref="BlankBack"/>) so the whole stack goes back in untouched.
/// <see cref="BlankBackSheet"/> is that physical sheet (1-based), for the explanation in the UI.
/// </summary>
public sealed record TwoSidedPlan(
    IReadOnlyList<int> Pass1,
    IReadOnlyList<int> Pass2,
    int? BlankBackSheet,
    bool RotateBacks)
{
    /// <summary>Pass-2 entry meaning "feed this sheet through without printing".</summary>
    public const int BlankBack = 0;
}

public sealed record PrintPlan(
    IReadOnlyList<Sheet> Sheets,
    bool Landscape,
    int CellsPerSheet,
    int SelectedCount,
    string? RangeError,
    TwoSidedPlan? TwoSided)
{
    /// <summary>Sheets of paper used.</summary>
    public int PaperCount => TwoSided != null ? (Sheets.Count + 1) / 2 : Sheets.Count;
}

/// <summary>
/// Pure layout maths, ported line for line from the Android app's LayoutEngine.kt, so the same job
/// lays out the same on phone and PC. No drawing here, so it is easy to test.
/// </summary>
public static class LayoutEngine
{
    public static PrintPlan Plan(IReadOnlyList<JobItem> items, PrintSettings s)
    {
        var (selected, rangeError) = Select(items, s);
        var landscape = ChooseLandscape(selected.Count > 0 ? selected : items, s);
        var paperW = landscape ? s.Paper.HeightMm() : s.Paper.WidthMm();
        var paperH = landscape ? s.Paper.WidthMm() : s.Paper.HeightMm();
        var cells = Cells(s, landscape);
        if (cells.Count == 0 || selected.Count == 0)
        {
            return new PrintPlan([], landscape, cells.Count, selected.Count, rangeError, null);
        }

        // 1. each item repeated by its own copies
        var slots = selected.SelectMany(item => Enumerable.Repeat(item, Math.Max(1, item.Edit.Copies))).ToList();
        // 2. one photo repeated to fill the whole sheet
        if (s.RepeatToFill && selected.Count == 1) slots = Enumerable.Repeat(selected[0], cells.Count).ToList();

        // 3. into sheets
        var once = slots.Chunk(cells.Count)
            .Select(chunk => (IReadOnlyList<Placement>)chunk
                .Select((item, i) => new Placement(item, cells[i], EffectiveRotation(item, cells[i], s)))
                .ToList())
            .ToList();

        // 4. job copies, collated or not
        var copies = Math.Clamp(s.Copies, 1, 99);
        List<IReadOnlyList<Placement>> ordered =
            copies == 1 ? once
            : s.Collate ? Enumerable.Range(0, copies).SelectMany(_ => once).ToList()
            : once.SelectMany(sheet => Enumerable.Repeat(sheet, copies)).ToList();
        var sheets = ordered.Select((p, i) => new Sheet(i + 1, paperW, paperH, p)).ToList();

        var twoSided = s.Duplex == Duplex.Off ? null : TwoSided(sheets.Count, s);
        return new PrintPlan(sheets, landscape, cells.Count, selected.Count, rangeError, twoSided);
    }

    public static TwoSidedPlan TwoSided(int sheetCount, PrintSettings s)
    {
        var fronts = Step(1, sheetCount).ToList();
        var odd = sheetCount % 2 == 1 && sheetCount > 1;
        var backs = Step(2, sheetCount).ToList();
        if (odd) backs.Add(TwoSidedPlan.BlankBack);
        if (s.ReverseBackOrder) backs.Reverse();
        return new TwoSidedPlan(
            Pass1: fronts,
            Pass2: backs,
            BlankBackSheet: odd ? (sheetCount + 1) / 2 : null,
            RotateBacks: (s.Duplex == Duplex.ShortEdge) != s.RotateBack180);

        static IEnumerable<int> Step(int from, int to)
        {
            for (var i = from; i <= to; i += 2) yield return i;
        }
    }

    /// <summary>Filters items by the page set / custom range. Numbers refer to the order in the job.</summary>
    public static (List<JobItem> Selected, string? Error) Select(IReadOnlyList<JobItem> items, PrintSettings s)
    {
        switch (s.PageSet)
        {
            case PageSet.Odd: return (items.Where((_, i) => i % 2 == 0).ToList(), null);
            case PageSet.Even: return (items.Where((_, i) => i % 2 == 1).ToList(), null);
            case PageSet.Custom:
                try
                {
                    var set = ParseRange(s.PageRange, items.Count);
                    return (items.Where((_, i) => set.Contains(i + 1)).ToList(), null);
                }
                catch (FormatException e)
                {
                    return (items.ToList(), e.Message);
                }
            default: return (items.ToList(), null);
        }
    }

    private static readonly Regex RangePart = new(@"^(\d+)\s*(?:-\s*(\d+))?$");

    /// <summary>Parses "1-5, 8, 11-13". Throws <see cref="FormatException"/> with a readable message.</summary>
    public static HashSet<int> ParseRange(string text, int max)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new FormatException("Enter pages, e.g. 1-5, 8");
        var result = new HashSet<int>();
        foreach (var p in text.Split(',').Select(t => t.Trim()).Where(t => t.Length > 0))
        {
            var m = RangePart.Match(p);
            if (!m.Success) throw new FormatException($"\"{p}\" isn't a page or a range");
            if (!int.TryParse(m.Groups[1].Value, out var a)) throw new FormatException($"\"{p}\" isn't a valid range");
            var b = a;
            if (m.Groups[2].Success && !int.TryParse(m.Groups[2].Value, out b)) throw new FormatException($"\"{p}\" isn't a valid range");
            if (a < 1 || b < a) throw new FormatException($"\"{p}\" isn't a valid range");
            if (a > max) throw new FormatException($"Page {a} doesn't exist (there are {max})");
            for (var i = a; i <= Math.Min(b, max); i++) result.Add(i);
        }
        return result;
    }

    /// <summary>Cell rectangles for one sheet.</summary>
    public static List<MmRect> Cells(PrintSettings s, bool landscape)
    {
        var pw = landscape ? s.Paper.HeightMm() : s.Paper.WidthMm();
        var ph = landscape ? s.Paper.WidthMm() : s.Paper.HeightMm();
        var m = Math.Clamp(s.MarginMm, 0, Math.Min(pw, ph) / 4);
        var uw = pw - 2 * m;
        var uh = ph - 2 * m;
        var list = new List<MmRect>();

        switch (s.Layout)
        {
            case GridPreset l:
            {
                var cols = landscape ? l.Rows : l.Cols;
                var rows = landscape ? l.Cols : l.Rows;
                var gap = l.PerSheet == 1 ? 0 : Math.Max(0, s.GapMm);
                var cw = (uw - gap * (cols - 1)) / cols;
                var ch = (uh - gap * (rows - 1)) / rows;
                if (cw <= 1 || ch <= 1) return list;
                for (var r = 0; r < rows; r++)
                for (var c = 0; c < cols; c++)
                    list.Add(new MmRect(m + c * (cw + gap), m + r * (ch + gap), cw, ch));
                break;
            }
            case FixedSizePreset l:
            {
                var gap = Math.Max(0, s.GapMm);
                var cw = Math.Min(l.CellWidthMm, uw);
                var ch = Math.Min(l.CellHeightMm, uh);
                var cols = Math.Max(1, (int)((uw + gap) / (cw + gap)));
                var rows = Math.Max(1, (int)((uh + gap) / (ch + gap)));
                var ox = m + (uw - (cols * cw + (cols - 1) * gap)) / 2;
                var oy = m + (uh - (rows * ch + (rows - 1) * gap)) / 2;
                for (var r = 0; r < rows; r++)
                for (var c = 0; c < cols; c++)
                    list.Add(new MmRect(ox + c * (cw + gap), oy + r * (ch + gap), cw, ch));
                break;
            }
        }
        return list;
    }

    public static bool ChooseLandscape(IReadOnlyList<JobItem> items, PrintSettings s) => s.Orientation switch
    {
        PaperOrientation.Portrait => false,
        PaperOrientation.Landscape => true,
        _ when s.Layout is FixedSizePreset => Cells(s, true).Count > Cells(s, false).Count,
        _ when items.Count == 0 => false,
        _ => Score(items.Take(64).ToList(), s, true) > Score(items.Take(64).ToList(), s, false) + 0.01,
    };

    /// <summary>Average share of each cell covered by its item when fitted: higher is better.</summary>
    private static double Score(List<JobItem> items, PrintSettings s, bool landscape)
    {
        var cells = Cells(s, landscape);
        if (cells.Count == 0) return 0;
        var cell = cells[0];
        return items.Select(it => Coverage(it, cell, EffectiveRotation(it, cell, s))).Average();
    }

    private static double Coverage(JobItem item, MmRect cell, int rotation)
    {
        var (w, h) = RotatedSize(item, rotation);
        if (w <= 0 || h <= 0) return 0;
        var k = Math.Min(cell.Width / w, cell.Height / h);
        return w * k * h * k / (cell.Width * cell.Height);
    }

    /// <summary>Size of the (cropped) item after rotation; only the ratio matters.</summary>
    public static (double W, double H) RotatedSize(JobItem item, int rotation)
    {
        var w = item.WidthPx * item.Edit.CropWidth;
        var h = item.HeightPx * item.Edit.CropHeight;
        return rotation % 180 != 0 ? (h, w) : (w, h);
    }

    /// <summary>User rotation, plus 90° when auto-rotate is on and the item's shape doesn't match the cell's.</summary>
    public static int EffectiveRotation(JobItem item, MmRect cell, PrintSettings s)
    {
        var r = ((item.Edit.Rotation % 360) + 360) % 360;
        if (s.AutoRotate && !item.Edit.ManualRotation)
        {
            var (w, h) = RotatedSize(item, r);
            var itemLandscape = w > h * 1.02;
            var itemPortrait = h > w * 1.02;
            var cellLandscape = cell.Width > cell.Height * 1.02;
            var cellPortrait = cell.Height > cell.Width * 1.02;
            if ((itemLandscape && cellPortrait) || (itemPortrait && cellLandscape)) r = (r + 90) % 360;
        }
        return r;
    }

    /// <summary>
    /// The order sheets go to the printer for a one-sided job. The G2010 stacks face up, so
    /// "last page first" leaves page 1 on top of the stack.
    /// </summary>
    public static IReadOnlyList<Sheet> OneSidedOrder(PrintPlan plan, PrintSettings s) =>
        s.LastPageFirst ? plan.Sheets.Reverse().ToList() : plan.Sheets;
}
