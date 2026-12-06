using PrintPrep.Core;
using PrintPrep.Core.Storage;

namespace PrintPrep.Core.Tests;

public class AppPrefsTests
{
    [Fact]
    public void SettingsSurviveASaveAndLoad()
    {
        var path = Path.Combine(Path.GetTempPath(), $"printprep-test-{Guid.NewGuid():N}", "settings.json");
        try
        {
            var print = new PrintSettings
            {
                Layout = Presets.Find("Passport 32×36 mm"),
                Paper = PaperSize.Photo4x6,
                Duplex = Duplex.ShortEdge,
                Brightness = 0.2,
                PageRange = "1-3",
            };
            new AppPrefs { PrinterName = "Canon G2010 series", Print = print }.Save(path);
            var loaded = AppPrefs.Load(path);
            Assert.Equal("Canon G2010 series", loaded.PrinterName);
            Assert.Equal(print, loaded.Print);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [Fact]
    public void NotRememberingSavesDefaults()
    {
        var path = Path.Combine(Path.GetTempPath(), $"printprep-test-{Guid.NewGuid():N}", "settings.json");
        try
        {
            new AppPrefs { RememberSettings = false, Print = new PrintSettings { Copies = 7 } }.Save(path);
            Assert.Equal(new PrintSettings(), AppPrefs.Load(path).Print);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [Fact]
    public void ADamagedFileGivesDefaults()
    {
        var path = Path.Combine(Path.GetTempPath(), $"printprep-test-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{ not json");
        try
        {
            Assert.Equal(new PrintSettings(), AppPrefs.Load(path).Print);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task LocalStoreSkipsWhatIsNotAPhotoOrPdf()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"printprep-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var jpg = Path.Combine(dir, "a.JPG");
            var pdf = Path.Combine(dir, "b.pdf");
            var txt = Path.Combine(dir, "c.txt");
            foreach (var f in new[] { jpg, pdf, txt }) File.WriteAllText(f, "x");

            var result = await new LocalFileStore().AddFilesAsync([jpg, pdf, txt]);
            Assert.Equal(new[] { MediaKind.Image, MediaKind.Pdf }, result.Added.Select(a => a.Kind));
            Assert.Equal(new[] { "c.txt" }, result.Skipped);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
