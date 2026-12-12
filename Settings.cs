using System.Text.Json;
using System.Text.Json.Serialization;

namespace SonarMicLite;

/// <summary>
/// Alle Parameter der Mic-Kette. Diese Klasse wird 1:1 als settings.json
/// neben der .exe gespeichert — du hast volle Kontrolle, kannst Werte
/// auch von Hand editieren (App dafuer vorher stoppen).
/// Alle dB-Werte sind Floats, alles andere ist boolsches An/Aus.
/// </summary>
public sealed class AppSettings
{
    // Geraete-IDs (Windows Endpunkt-IDs). Leer = Standard-Auswahl beim Start.
    public string InputDeviceId { get; set; } = "";
    public string OutputDeviceId { get; set; } = "";   // <- hier VB-CABLE Input waehlen
    public string MonitorDeviceId { get; set; } = "";
    public string SelectedPreset { get; set; } = "Clear Voice";

    // Pegel
    public float InputGainDb { get; set; } = 8f;
    public float OutputGainDb { get; set; } = 0f;

    // Filter / Noise Gate (Ersatz fuer Sonars AI-Denoise, aber fast gratis an CPU)
    public bool HighPassEnabled { get; set; } = true;       // 80 Hz, entfernt Brummen/Tastatur-Thump
    public bool GateEnabled { get; set; } = true;
    public float GateThresholdDb { get; set; } = -50f;      // unter diesem Pegel wird zugemacht

    // Compressor (wie Sonars "Compression"-Slider, hier aufgeschluesselt)
    public bool CompressorEnabled { get; set; } = true;
    public float CompressorAmount { get; set; } = 50f;      // 0..100, bildet Ratio + Threshold ab (s.u.)
    public float MakeupGainDb { get; set; } = 6f;           // holt Pegel nach der Kompression wieder hoch

    // Limiter (letzte Stufe vor dem Ausgang, verhindert Clipping im virtuellen Kabel)
    public bool LimiterEnabled { get; set; } = true;
    public float LimiterCeilingDb { get; set; } = -1f;

    // Monitoring: verarbeitetes Signal an echte Kopfhoerer/Kopfhoerer ausgeben.
    // Standard AUS, weil es bei offenen Lautsprechern Rueckkopplung gibt.
    public bool MonitorEnabled { get; set; } = false;

    // 5-Band EQ (RBJ-Biquads, siehe Dsp.cs)
    public float EqLowShelfDb { get; set; } = 0f;    // 100 Hz  Shelf
    public float EqBodyDb { get; set; } = -2f;       // 250 Hz  Peaking
    public float EqMidDb { get; set; } = 0f;         // 1000 Hz Peaking
    public float EqPresenceDb { get; set; } = 4f;    // 4000 Hz Peaking -> Verstaendlichkeit
    public float EqHighShelfDb { get; set; } = 2f;   // 8000 Hz Shelf

    /// Komfort-Mapping fuer den einen Regler wie in Sonar:
    /// Amount 0  -> Ratio 1:1 (aus), Threshold -8 dB
    /// Amount 100-> Ratio 10:1,     Threshold -30 dB
    [JsonIgnore]
    public float CompressorRatio =>
        CompressorEnabled ? 1f + (CompressorAmount / 100f) * 9f : 1f;

    [JsonIgnore]
    public float CompressorThresholdDb =>
        -8f - (CompressorAmount / 100f) * 22f;

    public static string FilePath =>
        Path.Combine(AppContext.BaseDirectory, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                string json = File.ReadAllText(FilePath);
                AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded != null) return loaded;
            }
        }
        catch
        {
            // Kaputte settings.json -> einfach mit Defaults starten statt Crash.
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            string json = JsonSerializer.Serialize(this,
                new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(FilePath, json);
        }
        catch
        {
            // Speichern ist Komfort, kein Muss. Niemals wegen settings.json abstuerzen.
        }
    }
}
