using PrintPrep.Core;

namespace PrintPrep.Core.Tests;

public class LayoutEngineTests
{
    private static JobItem Photo(long id, int w = 4000, int h = 3000) =>
        new(id, $"photo{id}.jpg", ItemKind.Image, 0, w, h, $"photo{id}.jpg");

    private static List<JobItem> Photos(int n, int w = 4000, int h = 3000) =>
        Enumerable.Range(1, n).Select(i => Photo(i, w, h)).ToList();

    [Fact]
    public void OnePerSheetFillsThePrintableArea()
    {
        var s = new PrintSettings { Margin = MarginPreset.Default };
        var cells = LayoutEngine.Cells(s, landscape: false);
        var c = Assert.Single(cells);
        Assert.Equal(5, c.Left, 3);
        Assert.Equal(5, c.Top, 3);
        Assert.Equal(200, c.Width, 3);
        Assert.Equal(287, c.Height, 3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(9)]
    [InlineData(32)]
    public void GridPresetsMakeThatManyCells(int perSheet)
    {
        var preset = Presets.All.OfType<GridPreset>().Single(p => p.PerSheet == perSheet);
        var s = new PrintSettings { Layout = preset };
        Assert.Equal(perSheet, LayoutEngine.Cells(s, false).Count);
        Assert.Equal(perSheet, LayoutEngine.Cells(s, true).Count);
    }

    [Fact]
    public void LandscapeSwapsGridColumnsAndRows()
    {
        var s = new PrintSettings { Layout = Presets.Find("2"), Margin = MarginPreset.None, GapMm = 0 };
        var portrait = LayoutEngine.Cells(s, false);
        var landscape = LayoutEngine.Cells(s, true);
        // Portrait 1×2: stacked; landscape 2×1: side by side.
        Assert.Equal(portrait[0].Left, portrait[1].Left, 3);
        Assert.Equal(landscape[0].Top, landscape[1].Top, 3);
    }

    [Fact]
    public void PassportIsSixAcrossAtThirtyTwoByThirtySix()
    {
        // Choosing the passport layout sets a 3 mm page margin and 2 mm between photos.
        var s = new PrintSettings().WithLayout(Presets.Find("Passport 32×36 mm"));
        Assert.Equal(MarginPreset.Minimum, s.Margin);
        Assert.Equal(3, s.MarginMm, 3);
        Assert.Equal(2, s.GapMm, 3);
        Assert.Equal(FitMode.Fill, s.Fit);

        // A4 less 3 mm margins is 204 × 291: 6 columns of 32 mm (202 mm with 5 gaps) and 7 rows of 36 mm.
        var plan = LayoutEngine.Plan([Photo(1, 3000, 4000)], s with { RepeatToFill = true });
        Assert.False(plan.Landscape);
        var cells = LayoutEngine.Cells(s, false);
        Assert.Equal(42, cells.Count);
        Assert.All(cells, c =>
        {
            Assert.Equal(32, c.Width, 3);
            Assert.Equal(36, c.Height, 3);
            Assert.True(c.Left >= 3 && c.Top >= 3 && c.Right <= 207 && c.Bottom <= 294);
        });
        var firstRow = cells.Where(c => Math.Abs(c.Top - cells[0].Top) < 0.001).OrderBy(c => c.Left).ToList();
        Assert.Equal(6, firstRow.Count);
        for (var i = 1; i < firstRow.Count; i++) Assert.Equal(2, firstRow[i].Left - firstRow[i - 1].Right, 3);
        Assert.Equal(cells.Min(c => c.Left), 210 - cells.Max(c => c.Right), 3);
    }

    [Fact]
    public void StampKeepsItsSizeWithAThreeMillimetreMargin()
    {
        var s = new PrintSettings { Margin = MarginPreset.None }.WithLayout(Presets.Find("Stamp 25×30 mm"));
        Assert.Equal(3, s.MarginMm, 3);
        Assert.All(LayoutEngine.Cells(s, false), c =>
        {
            Assert.Equal(25, c.Width, 3);
            Assert.Equal(30, c.Height, 3);
            Assert.True(c.Left >= 3 && c.Top >= 3);
        });
    }

    [Fact]
    public void TheEarlierPassportNameFindsTheNewPreset() =>
        Assert.Equal("Passport 32×36 mm", Presets.Find("Passport 35×45 mm").Label);

    [Fact]
    public void LandscapePhotosOnTwoPerSheetStayPortraitPaper()
    {
        // Two landscape photos stack nicely on a portrait sheet (cells are landscape-shaped).
        var s = new PrintSettings { Layout = Presets.Find("2"), AutoRotate = false };
        var plan = LayoutEngine.Plan(Photos(2), s);
        Assert.False(plan.Landscape);
        Assert.Single(plan.Sheets);
    }

    [Fact]
    public void ALandscapePhotoAloneGoesOnLandscapePaperWithoutAutoRotate()
    {
        var s = new PrintSettings { AutoRotate = false };
        Assert.True(LayoutEngine.Plan(Photos(1), s).Landscape);
    }

    [Fact]
    public void AutoRotateTurnsLandscapePhotoInPortraitCell()
    {
        var s = new PrintSettings { Orientation = PaperOrientation.Portrait };
        var plan = LayoutEngine.Plan(Photos(1), s);
        Assert.Equal(90, plan.Sheets[0].Placements[0].Rotation);

        var manual = Photo(1) with { Edit = new ItemEdit { ManualRotation = true } };
        var plan2 = LayoutEngine.Plan([manual], s);
        Assert.Equal(0, plan2.Sheets[0].Placements[0].Rotation);
    }

    [Fact]
    public void CopiesCollatedAndUncollated()
    {
        var items = Photos(2);
        var collated = LayoutEngine.Plan(items, new PrintSettings { Copies = 2, Collate = true });
        Assert.Equal(new[] { 1L, 2L, 1L, 2L }, collated.Sheets.Select(x => x.Placements[0].Item.Id));

        var uncollated = LayoutEngine.Plan(items, new PrintSettings { Copies = 2, Collate = false });
        Assert.Equal(new[] { 1L, 1L, 2L, 2L }, uncollated.Sheets.Select(x => x.Placements[0].Item.Id));
        Assert.Equal(new[] { 1, 2, 3, 4 }, uncollated.Sheets.Select(x => x.Number));
    }

    [Fact]
    public void ItemCopiesAndRepeatToFill()
    {
        var item = Photo(1) with { Edit = new ItemEdit { Copies = 3 } };
        var s = new PrintSettings { Layout = Presets.Find("4") };
        Assert.Equal(3, LayoutEngine.Plan([item], s).Sheets[0].Placements.Count);

        var fill = LayoutEngine.Plan([Photo(1)], s with { RepeatToFill = true });
        Assert.Equal(4, fill.Sheets[0].Placements.Count);
    }

    [Fact]
    public void ItemsFlowOntoMoreSheets()
    {
        var plan = LayoutEngine.Plan(Photos(9), new PrintSettings { Layout = Presets.Find("4") });
        Assert.Equal(new[] { 4, 4, 1 }, plan.Sheets.Select(x => x.Placements.Count));
        Assert.Equal(3, plan.PaperCount);
    }

    [Fact]
    public void TwoSidedOddCountFeedsALastBlankBack()
    {
        var s = new PrintSettings { Duplex = Duplex.LongEdge };
        var t = LayoutEngine.TwoSided(5, s);
        Assert.Equal(new[] { 1, 3, 5 }, t.Pass1);
        Assert.Equal(new[] { 2, 4, TwoSidedPlan.BlankBack }, t.Pass2);
        Assert.Equal(3, t.BlankBackSheet);
        Assert.False(t.RotateBacks);

        var reversed = LayoutEngine.TwoSided(4, s with { Duplex = Duplex.ShortEdge, ReverseBackOrder = true });
        Assert.Equal(new[] { 4, 2 }, reversed.Pass2);
        Assert.Null(reversed.BlankBackSheet);
        Assert.True(reversed.RotateBacks);
    }

    [Fact]
    public void TwoSidedPlanCountsPaper()
    {
        var plan = LayoutEngine.Plan(Photos(5), new PrintSettings { Duplex = Duplex.LongEdge });
        Assert.NotNull(plan.TwoSided);
        Assert.Equal(5, plan.Sheets.Count);
        Assert.Equal(3, plan.PaperCount);
    }

    [Fact]
    public void PageSetsSelectItems()
    {
        var items = Photos(6);
        Assert.Equal(new[] { 1L, 3L, 5L }, LayoutEngine.Select(items, new PrintSettings { PageSet = PageSet.Odd }).Selected.Select(i => i.Id));
        Assert.Equal(new[] { 2L, 4L, 6L }, LayoutEngine.Select(items, new PrintSettings { PageSet = PageSet.Even }).Selected.Select(i => i.Id));
        var custom = LayoutEngine.Select(items, new PrintSettings { PageSet = PageSet.Custom, PageRange = "1-2, 5, 4-99" });
        Assert.Null(custom.Error);
        Assert.Equal(new[] { 1L, 2L, 4L, 5L, 6L }, custom.Selected.Select(i => i.Id));
    }

    [Theory]
    [InlineData("", "Enter pages")]
    [InlineData("abc", "isn't a page or a range")]
    [InlineData("3-1", "isn't a valid range")]
    [InlineData("9", "doesn't exist")]
    public void BadRangesExplainThemselves(string text, string message)
    {
        var (selected, error) = LayoutEngine.Select(Photos(6), new PrintSettings { PageSet = PageSet.Custom, PageRange = text });
        Assert.Equal(6, selected.Count);
        Assert.Contains(message, error);
    }

    [Fact]
    public void LastPageFirstReversesOneSidedOrder()
    {
        var plan = LayoutEngine.Plan(Photos(3), new PrintSettings());
        Assert.Equal(new[] { 3, 2, 1 }, LayoutEngine.OneSidedOrder(plan, new PrintSettings()).Select(x => x.Number));
        Assert.Equal(new[] { 1, 2, 3 }, LayoutEngine.OneSidedOrder(plan, new PrintSettings { LastPageFirst = false }).Select(x => x.Number));
    }

    [Fact]
    public void ColourAndPaperTypeMoveQualityLikeAndroid()
    {
        var s = new PrintSettings();
        Assert.Equal(Quality.InkSaver, s.WithColor(ColorMode.Grayscale).Quality);
        Assert.Equal(Quality.Photo, s.WithPaperType(PaperType.Glossy).Quality);
        Assert.Equal(Quality.Photo, s.WithPaperType(PaperType.Glossy).WithColor(ColorMode.Color).Quality);
        Assert.Equal(Quality.Standard, s.WithPaperType(PaperType.Glossy).WithPaperType(PaperType.Plain).Quality);
        Assert.Equal(FitMode.Fill, s.WithLayout(Presets.Find("Stamp 25×30 mm")).Fit);
    }
}
