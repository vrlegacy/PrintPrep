using PrintPrep.Core;
using PrintPrep.Core.Driver;

namespace PrintPrep.Core.Tests;

public class DriverCapabilitiesTests
{
    // A trimmed-down capabilities document in the shape Windows produces for an inkjet driver: standard
    // keywords (psk:) mixed with the driver's own private options (ns0000:), each with a display name.
    private const string Caps = """
        <?xml version="1.0" encoding="UTF-8"?>
        <psf:PrintCapabilities version="1"
            xmlns:psf="http://schemas.microsoft.com/windows/2003/08/printing/printschemaframework"
            xmlns:psk="http://schemas.microsoft.com/windows/2003/08/printing/printschemakeywords"
            xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
            xmlns:xsd="http://www.w3.org/2001/XMLSchema"
            xmlns:ns0000="http://schemas.canon.com/printing/test">
          <psf:Feature name="psk:PageMediaType">
            <psf:Option name="ns0000:PlainPaper" constrained="psk:None"><psf:Property name="psk:DisplayName"><psf:Value xsi:type="xsd:string">Plain Paper</psf:Value></psf:Property></psf:Option>
            <psf:Option name="ns0000:GlossyPhotoPaper"><psf:Property name="psk:DisplayName"><psf:Value xsi:type="xsd:string">Glossy Photo Paper</psf:Value></psf:Property></psf:Option>
            <psf:Option name="ns0000:PhotoPaperPlusGlossyII"><psf:Property name="psk:DisplayName"><psf:Value xsi:type="xsd:string">Photo Paper Plus Glossy II</psf:Value></psf:Property></psf:Option>
            <psf:Option name="ns0000:PhotoPaperPlusSemiGloss"><psf:Property name="psk:DisplayName"><psf:Value xsi:type="xsd:string">Photo Paper Plus Semi-gloss</psf:Value></psf:Property></psf:Option>
            <psf:Option name="ns0000:MattePhotoPaper"><psf:Property name="psk:DisplayName"><psf:Value xsi:type="xsd:string">Matte Photo Paper</psf:Value></psf:Property></psf:Option>
            <psf:Option name="ns0000:Envelope"><psf:Property name="psk:DisplayName"><psf:Value xsi:type="xsd:string">Envelope</psf:Value></psf:Property></psf:Option>
          </psf:Feature>
          <psf:Feature name="psk:PageOutputQuality">
            <psf:Option name="psk:High"><psf:Property name="psk:DisplayName"><psf:Value xsi:type="xsd:string">High</psf:Value></psf:Property></psf:Option>
            <psf:Option name="psk:Normal"><psf:Property name="psk:DisplayName"><psf:Value xsi:type="xsd:string">Standard</psf:Value></psf:Property></psf:Option>
            <psf:Option name="psk:Draft"><psf:Property name="psk:DisplayName"><psf:Value xsi:type="xsd:string">Draft</psf:Value></psf:Property></psf:Option>
          </psf:Feature>
          <psf:Feature name="psk:PageOutputColor">
            <psf:Option name="psk:Color"><psf:Property name="psk:DisplayName"><psf:Value xsi:type="xsd:string">Color</psf:Value></psf:Property></psf:Option>
            <psf:Option name="psk:Grayscale"><psf:Property name="psk:DisplayName"><psf:Value xsi:type="xsd:string">Grayscale</psf:Value></psf:Property></psf:Option>
          </psf:Feature>
          <psf:Feature name="psk:PageBorderless">
            <psf:Option name="psk:Borderless" />
            <psf:Option name="psk:None" />
          </psf:Feature>
          <psf:Feature name="psk:PageOrientation">
            <psf:Option name="psk:Portrait" />
            <psf:Option name="psk:Landscape" />
          </psf:Feature>
          <psf:Feature name="psk:PageMediaSize">
            <psf:Option name="psk:ISOA4" constrained="psk:None">
              <psf:Property name="psk:DisplayName"><psf:Value xsi:type="xsd:string">A4</psf:Value></psf:Property>
              <psf:ScoredProperty name="psk:MediaSizeWidth"><psf:Value xsi:type="xsd:integer">210000</psf:Value></psf:ScoredProperty>
              <psf:ScoredProperty name="psk:MediaSizeHeight"><psf:Value xsi:type="xsd:integer">297000</psf:Value></psf:ScoredProperty>
            </psf:Option>
            <psf:Option name="ns0000:Photo4x6">
              <psf:Property name="psk:DisplayName"><psf:Value xsi:type="xsd:string">4"x6" 10x15cm</psf:Value></psf:Property>
              <psf:ScoredProperty name="psk:MediaSizeWidth"><psf:Value xsi:type="xsd:integer">101600</psf:Value></psf:ScoredProperty>
              <psf:ScoredProperty name="psk:MediaSizeHeight"><psf:Value xsi:type="xsd:integer">152400</psf:Value></psf:ScoredProperty>
            </psf:Option>
            <psf:Option name="psk:CustomMediaSize">
              <psf:ScoredProperty name="psk:MediaSizeWidth"><psf:ParameterRef name="psk:PageMediaSizeMediaSizeWidth" /></psf:ScoredProperty>
            </psf:Option>
          </psf:Feature>
        </psf:PrintCapabilities>
        """;

    private static readonly DriverCapabilities Driver = DriverCapabilities.Parse(Caps.Trim());

    private static string Ticket(params (string Feature, string Option)[] picks) =>
        $"""
        <psf:PrintTicket version="1"
            xmlns:psf="http://schemas.microsoft.com/windows/2003/08/printing/printschemaframework"
            xmlns:psk="http://schemas.microsoft.com/windows/2003/08/printing/printschemakeywords"
            xmlns:ns0001="http://schemas.canon.com/printing/test">
          {string.Concat(picks.Select(p => $"<psf:Feature name=\"{p.Feature}\"><psf:Option name=\"{p.Option}\" /></psf:Feature>"))}
        </psf:PrintTicket>
        """;

    [Fact]
    public void ReadsTheDriversOwnOptionsAndSkipsCustomSizes()
    {
        Assert.Equal(6, Driver.Options(DriverCapabilities.MediaType).Count);
        Assert.Equal("Photo Paper Plus Glossy II", Driver.Options(DriverCapabilities.MediaType)[2].DisplayName);
        Assert.Equal(2, Driver.Options(DriverCapabilities.MediaSize).Count);
    }

    [Theory]
    [InlineData(PaperType.Plain, "Plain Paper")]
    [InlineData(PaperType.Glossy, "Photo Paper Plus Glossy II")]
    [InlineData(PaperType.Matte, "Matte Photo Paper")]
    [InlineData(PaperType.OtherPhoto, "Photo Paper Plus Semi-gloss")]
    public void PaperTypesPickTheClosestCanonMediaType(PaperType type, string expected)
    {
        var choice = Driver.Choose(new PrintSettings().WithPaperType(type), landscape: false);
        Assert.Equal(expected, choice.MediaType?.DisplayName);
    }

    [Fact]
    public void AnExactCanonMediaTypeWins()
    {
        var s = new PrintSettings().WithDriverMediaType("Envelope", PaperType.Plain);
        Assert.Equal("Envelope", Driver.Choose(s, false).MediaType?.DisplayName);
        Assert.Null(s.WithPaperType(PaperType.Glossy).DriverMediaType);
    }

    [Fact]
    public void QualityColourBorderlessSizeAndOrientation()
    {
        var s = new PrintSettings { Quality = Quality.InkSaver, Color = ColorMode.Grayscale, Margin = MarginPreset.None, Paper = PaperSize.Photo4x6 };
        var c = Driver.Choose(s, landscape: true);
        Assert.Equal("Draft", c.Quality?.DisplayName);
        Assert.Equal("Grayscale", c.Color?.DisplayName);
        Assert.Equal("Borderless", c.Borderless?.Key.LocalName);
        Assert.Equal("Photo4x6", c.MediaSize?.Key.LocalName);
        Assert.Equal("Landscape", c.Orientation?.Key.LocalName);

        var photo = Driver.Choose(new PrintSettings { Quality = Quality.BestPhoto, Margin = MarginPreset.Default }, false);
        Assert.Equal("High", photo.Quality?.DisplayName);
        Assert.Equal("None", photo.Borderless?.Key.LocalName);
        Assert.Equal("ISOA4", photo.MediaSize?.Key.LocalName);
    }

    [Fact]
    public void DeltaTicketNamesTheDriversOptions()
    {
        var xml = Driver.DeltaTicketXml(Driver.Choose(new PrintSettings().WithPaperType(PaperType.Glossy), false).All);
        var selected = Driver.Selected(xml);
        Assert.Equal("PhotoPaperPlusGlossyII", selected[DriverCapabilities.MediaType].Key.LocalName);
        Assert.Contains("xmlns:ns0000=", xml);
        Assert.Contains("210000", xml);
    }

    [Fact]
    public void DeltaTicketOptionsCarryOnlyTheirName()
    {
        // Canon's capabilities mark options with constrained="…"; a ticket allows only name on an Option,
        // and Windows refuses the whole ticket otherwise ("PrintTicket XML is not well-formed").
        var xml = Driver.DeltaTicketXml(Driver.Choose(new PrintSettings().WithPaperType(PaperType.Plain), false).All);
        var options = System.Xml.Linq.XDocument.Parse(xml).Descendants()
            .Where(e => e.Name.LocalName is "Option" or "ScoredProperty" or "Feature").ToList();
        Assert.NotEmpty(options);
        Assert.All(options, e => Assert.Equal(new[] { "name" }, e.Attributes().Select(a => a.Name.LocalName)));
        Assert.DoesNotContain("constrained", xml);
        Assert.Contains("210000", xml);
    }

    [Fact]
    public void PullTakesWhatWasChangedInTheDriver()
    {
        var app = new PrintSettings { Margin = MarginPreset.None, Quality = Quality.Standard };
        var ticket = Ticket(
            ("psk:PageMediaType", "ns0001:MattePhotoPaper"),
            ("psk:PageOutputQuality", "psk:High"),
            ("psk:PageOutputColor", "psk:Grayscale"),
            ("psk:PageBorderless", "psk:None"),
            ("psk:PageMediaSize", "ns0001:Photo4x6"),
            ("psk:PageOrientation", "psk:Landscape"));

        var pulled = Driver.Pull(app, ticket, landscape: false, takeOrientation: false);
        Assert.Equal(PaperType.Matte, pulled.PaperType);
        Assert.Equal("Matte Photo Paper", pulled.DriverMediaType);
        Assert.Equal(Quality.High, pulled.Quality);
        Assert.Equal(ColorMode.Grayscale, pulled.Color);
        Assert.Equal(MarginPreset.Default, pulled.Margin);
        Assert.Equal(PaperSize.Photo4x6, pulled.Paper);
        Assert.Equal(PaperOrientation.Auto, pulled.Orientation);

        Assert.Equal(PaperOrientation.Landscape, Driver.Pull(app, ticket, false, takeOrientation: true).Orientation);
    }

    [Fact]
    public void PullKeepsSettingsTheDriverCantTellApart()
    {
        // Best photo and High both become the driver's "High": reading "High" back keeps Best photo.
        var app = new PrintSettings { Quality = Quality.BestPhoto };
        var ticket = Ticket(("psk:PageOutputQuality", "psk:High"), ("psk:PageMediaType", "ns0001:PlainPaper"));
        Assert.Equal(app, Driver.Pull(app, ticket, false, false));
    }
}
