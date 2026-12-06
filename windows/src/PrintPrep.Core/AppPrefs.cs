using System.Text.Json;
using System.Text.Json.Serialization;

namespace PrintPrep.Core;

/// <summary>App settings kept between runs, in %APPDATA%\PrintPrep\settings.json.</summary>
public sealed record AppPrefs
{
    /// <summary>Printer the print dialog opens on; null = the one whose name has "G2010", else the Windows default.</summary>
    public string? PrinterName { get; init; }

    /// <summary>Keep the print options from the last job; off = start from the defaults each time.</summary>
    public bool RememberSettings { get; init; } = true;

    public PrintSettings Print { get; init; } = new();

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppPrefs Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new AppPrefs();
            return JsonSerializer.Deserialize<AppPrefs>(File.ReadAllText(path), Json) ?? new AppPrefs();
        }
        catch (Exception)
        {
            // A damaged or older file is not worth failing over: start from the defaults.
            return new AppPrefs();
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var toSave = RememberSettings ? this : this with { Print = new PrintSettings() };
        File.WriteAllText(path, JsonSerializer.Serialize(toSave, Json));
    }
}
