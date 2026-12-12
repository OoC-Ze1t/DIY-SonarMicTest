namespace SonarMicLite;

/// <summary>
/// Presets als reine Werte-Saetze auf AppSettings. Kein verstecktes DSP-Magic:
/// Du kannst ein Preset laden und danach jeden Regler einzeln nachziehen.
/// Die Werte sind an die Sonar-Mic-Presets angelehnt (Presence-Boost etc.),
/// aber bewusst fuer FPS-Comms (Valorant/CS2/Rust) abgestimmt.
/// </summary>
public static class Presets
{
    public static readonly string[] Names =
    {
        "Flat",
        "Clear Voice",
        "Bass Boost",
        "Treble Boost",
        "Competitive (FPS)",
        "Streamer Warm",
    };

    public static bool Apply(string name, AppSettings s)
    {
        switch (name)
        {
            case "Flat":
                s.InputGainDb = 0f; s.OutputGainDb = 0f;
                s.HighPassEnabled = false;
                s.GateEnabled = false; s.GateThresholdDb = -50f;
                s.CompressorEnabled = false; s.CompressorAmount = 0f; s.MakeupGainDb = 0f;
                s.LimiterEnabled = true; s.LimiterCeilingDb = -1f;
                s.EqLowShelfDb = 0f; s.EqBodyDb = 0f; s.EqMidDb = 0f;
                s.EqPresenceDb = 0f; s.EqHighShelfDb = 0f;
                break;

            case "Clear Voice":
                s.InputGainDb = 8f; s.OutputGainDb = 0f;
                s.HighPassEnabled = true;
                s.GateEnabled = true; s.GateThresholdDb = -50f;
                s.CompressorEnabled = true; s.CompressorAmount = 50f; s.MakeupGainDb = 6f;
                s.LimiterEnabled = true; s.LimiterCeilingDb = -1f;
                s.EqLowShelfDb = 0f; s.EqBodyDb = -2f; s.EqMidDb = 0f;
                s.EqPresenceDb = 4f; s.EqHighShelfDb = 2f;
                break;

            case "Bass Boost":
                s.InputGainDb = 6f; s.OutputGainDb = 0f;
                s.HighPassEnabled = true;
                s.GateEnabled = true; s.GateThresholdDb = -52f;
                s.CompressorEnabled = true; s.CompressorAmount = 45f; s.MakeupGainDb = 5f;
                s.LimiterEnabled = true; s.LimiterCeilingDb = -1f;
                s.EqLowShelfDb = 6f; s.EqBodyDb = 3f; s.EqMidDb = 0f;
                s.EqPresenceDb = 2f; s.EqHighShelfDb = 0f;
                break;

            case "Treble Boost":
                s.InputGainDb = 8f; s.OutputGainDb = 0f;
                s.HighPassEnabled = true;
                s.GateEnabled = true; s.GateThresholdDb = -50f;
                s.CompressorEnabled = true; s.CompressorAmount = 50f; s.MakeupGainDb = 6f;
                s.LimiterEnabled = true; s.LimiterCeilingDb = -1f;
                s.EqLowShelfDb = -2f; s.EqBodyDb = -1f; s.EqMidDb = 2f;
                s.EqPresenceDb = 6f; s.EqHighShelfDb = 5f;
                break;

            case "Competitive (FPS)":
                // Hartes Gate gegen Tastatur/Maus, maximale Presence fuer Calls,
                // staerkere Kompression -> Stimme bleibt auch bei lauten Ansagen gleich laut.
                s.InputGainDb = 10f; s.OutputGainDb = 0f;
                s.HighPassEnabled = true;
                s.GateEnabled = true; s.GateThresholdDb = -42f;
                s.CompressorEnabled = true; s.CompressorAmount = 70f; s.MakeupGainDb = 8f;
                s.LimiterEnabled = true; s.LimiterCeilingDb = -1f;
                s.EqLowShelfDb = -4f; s.EqBodyDb = -3f; s.EqMidDb = 2f;
                s.EqPresenceDb = 7f; s.EqHighShelfDb = 3f;
                break;

            case "Streamer Warm":
                s.InputGainDb = 4f; s.OutputGainDb = 0f;
                s.HighPassEnabled = true;
                s.GateEnabled = true; s.GateThresholdDb = -56f; // weich, laesst Raumhall durch
                s.CompressorEnabled = true; s.CompressorAmount = 60f; s.MakeupGainDb = 7f;
                s.LimiterEnabled = true; s.LimiterCeilingDb = -1f;
                s.EqLowShelfDb = 3f; s.EqBodyDb = 2f; s.EqMidDb = 0f;
                s.EqPresenceDb = 3f; s.EqHighShelfDb = 0f;
                break;

            default:
                return false;
        }

        s.SelectedPreset = name;
        return true;
    }
}
