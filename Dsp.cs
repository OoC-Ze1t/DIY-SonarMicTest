namespace SonarMicLite;

/// <summary>
/// REINES DSP — keine Windows-Abhaengigkeit, keine Allokationen im Audio-Thread.
/// Das ist dein "volle Kontrolle"-File: Jede Stellschraube der Sonar-Mic-Kette
/// steht hier offen drin. Alles laeuft Mono (Mikrofone sind Mono) bei nativer
/// Samplerate des Eingangs, Sample fuer Sample per Biquad/Envelope.
/// Kosten: 5 Biquads + Gate + Compressor + Limiter bei 48 kHz =
/// ein paar hundert FLOP/Sample -> messbar ~0,1-0,4 % CPU. Daher FPS-neutral.
/// </summary>
public static class AudioMath
{
    public static float DbToLinear(float db) => (float)Math.Pow(10.0, db / 20.0);

    public static float LinearToDb(float linear) =>
        linear <= 1e-12f ? -120f : (float)(20.0 * Math.Log10(linear));
}

/// <summary>
/// RBJ-Audio-EQ-Cookbook Biquad. Normalisierte Koeffizienten, Double-State
/// gegen Drift bei tiefen Frequenzen. Set*()-Methoden werden nur bei
/// Parameterwechsel aufgerufen (siehe DspChain.UpdateEqIfNeeded).
/// </summary>
public sealed class BiquadFilter
{
    private double _b0 = 1.0, _b1, _b2, _a1, _a2;
    private double _x1, _x2, _y1, _y2;

    public void Reset() { _x1 = _x2 = _y1 = _y2 = 0.0; }

    private void Normalize(double b0, double b1, double b2, double a0, double a1, double a2)
    {
        if (Math.Abs(a0) < 1e-12) a0 = 1e-12;
        _b0 = b0 / a0; _b1 = b1 / a0; _b2 = b2 / a0;
        _a1 = a1 / a0; _a2 = a2 / a0;
    }

    public void SetHighPass(double frequencyHz, double sampleRate, double q = 0.7071)
    {
        double w0 = 2.0 * Math.PI * frequencyHz / sampleRate;
        double cos = Math.Cos(w0);
        double alpha = Math.Sin(w0) / (2.0 * q);
        Normalize(
            (1.0 + cos) / 2.0, -(1.0 + cos), (1.0 + cos) / 2.0,
            1.0 + alpha, -2.0 * cos, 1.0 - alpha);
    }

    public void SetLowShelf(double frequencyHz, double sampleRate, double gainDb)
    {
        double a = Math.Pow(10.0, gainDb / 40.0);
        double w0 = 2.0 * Math.PI * frequencyHz / sampleRate;
        double cos = Math.Cos(w0);
        double sin = Math.Sin(w0);
        double alpha = sin / 2.0 * Math.Sqrt(2.0); // Shelf-Slope S = 1
        double sqrtA = Math.Sqrt(a);
        Normalize(
            a * ((a + 1.0) - (a - 1.0) * cos + 2.0 * sqrtA * alpha),
            2.0 * a * ((a - 1.0) - (a + 1.0) * cos),
            a * ((a + 1.0) - (a - 1.0) * cos - 2.0 * sqrtA * alpha),
            (a + 1.0) + (a - 1.0) * cos + 2.0 * sqrtA * alpha,
            -2.0 * ((a - 1.0) + (a + 1.0) * cos),
            (a + 1.0) + (a - 1.0) * cos - 2.0 * sqrtA * alpha);
    }

    public void SetHighShelf(double frequencyHz, double sampleRate, double gainDb)
    {
        double a = Math.Pow(10.0, gainDb / 40.0);
        double w0 = 2.0 * Math.PI * frequencyHz / sampleRate;
        double cos = Math.Cos(w0);
        double sin = Math.Sin(w0);
        double alpha = sin / 2.0 * Math.Sqrt(2.0); // Shelf-Slope S = 1
        double sqrtA = Math.Sqrt(a);
        Normalize(
            a * ((a + 1.0) + (a - 1.0) * cos + 2.0 * sqrtA * alpha),
            -2.0 * a * ((a - 1.0) + (a + 1.0) * cos),
            a * ((a + 1.0) + (a - 1.0) * cos - 2.0 * sqrtA * alpha),
            (a + 1.0) - (a - 1.0) * cos + 2.0 * sqrtA * alpha,
            2.0 * ((a - 1.0) - (a + 1.0) * cos),
            (a + 1.0) - (a - 1.0) * cos - 2.0 * sqrtA * alpha);
    }

    public void SetPeaking(double frequencyHz, double sampleRate, double gainDb, double q = 1.0)
    {
        double a = Math.Pow(10.0, gainDb / 40.0);
        double w0 = 2.0 * Math.PI * frequencyHz / sampleRate;
        double cos = Math.Cos(w0);
        double alpha = Math.Sin(w0) / (2.0 * q);
        Normalize(
            1.0 + alpha * a, -2.0 * cos, 1.0 - alpha * a,
            1.0 + alpha / a, -2.0 * cos, 1.0 - alpha / a);
    }

    public float Process(float input)
    {
        double x = input;
        double y = _b0 * x + _b1 * _x1 + _b2 * _x2 - _a1 * _y1 - _a2 * _y2;
        _x2 = _x1; _x1 = x;
        _y2 = _y1; _y1 = y;
        return (float)y;
    }

    public void ProcessInPlace(float[] buffer, int count)
    {
        for (int i = 0; i < count; i++) buffer[i] = Process(buffer[i]);
    }
}

/// <summary>
/// Schnittstelle fuer Noise-Suppression. V1 nutzt NoiseGate darunter.
/// Wenn du spaeter RNNoise (Mozilla, externe rnnoise.dll per P/Invoke,
/// 480-Sample-Frames) einbauen willst, implementiere nur diese
/// Schnittstelle neu und tausche sie in DspChain aus — Rest bleibt gleich.
/// </summary>
public interface INoiseSuppression
{
    void ProcessInPlace(float[] buffer, int count, int sampleRate, AppSettings settings);
    void Reset();
}

/// <summary>
/// Downward-Expander/Gate: unter dem Threshold wird das Signal auf -24 dB
/// abgesenkt (nicht hart auf 0 -> keine Klicks, kein gepumpter Raumhall),
/// beim Sprechen oeffnet es in ~1 ms, schliesst in ~80 ms. Killt Tastatur,
/// Maus und Luefter in den Pausen praktisch gratis. Waehrend du sprichst,
/// macht ein Gate nichts gegen Geraeusche — das kann nur ein (teureres)
/// neuronales Denoise wie Sonars AI bzw. RNNoise. Fuer FPS-Comms ist das
/// Gate in der Praxis der beste Kompromiss CPU/Wirkung.
/// </summary>
public sealed class NoiseGate : INoiseSuppression
{
    private double _envelope;
    private double _gain = 1.0;

    public void Reset() { _envelope = 0.0; _gain = 1.0; }

    public void ProcessInPlace(float[] buffer, int count, int sampleRate, AppSettings settings)
    {
        if (!settings.GateEnabled) { _gain = 1.0; return; }

        double envAttack = Math.Exp(-1.0 / Math.Max(1.0, 0.005 * sampleRate));  // 5 ms
        double envRelease = Math.Exp(-1.0 / Math.Max(1.0, 0.120 * sampleRate)); // 120 ms
        double openCoeff = Math.Exp(-1.0 / Math.Max(1.0, 0.001 * sampleRate));  // 1 ms oeffnen
        double closeCoeff = Math.Exp(-1.0 / Math.Max(1.0, 0.080 * sampleRate)); // 80 ms schliessen
        const double floor = 0.06; // -24.4 dB

        for (int i = 0; i < count; i++)
        {
            double abs = Math.Abs(buffer[i]);
            double ec = abs > _envelope ? envAttack : envRelease;
            _envelope = ec * _envelope + (1.0 - ec) * abs;

            float envDb = AudioMath.LinearToDb((float)Math.Max(_envelope, 1e-12));
            double target = envDb >= settings.GateThresholdDb ? 1.0 : floor;
            double gc = target > _gain ? openCoeff : closeCoeff;
            _gain = gc * _gain + (1.0 - gc) * target;

            buffer[i] = (float)(buffer[i] * _gain);
        }
    }
}

/// <summary>
/// Feedforward-Compressor mit Peak-Envelope und geglaetteter Gain-Reduktion.
/// Wird zweimal instanziiert: einmal als Stimme-Compressor, einmal als
/// Brickwall-Limiter (Ratio 20:1, Attack 1 ms) ganz am Ende der Kette.
/// </summary>
public sealed class DynamicsProcessor
{
    private double _envelope;
    private double _gainSmooth = 1.0;

    public void Reset() { _envelope = 0.0; _gainSmooth = 1.0; }

    public void ProcessInPlace(float[] buffer, int count, int sampleRate,
        float thresholdDb, float ratio, float attackMs, float releaseMs,
        float makeupDb, bool enabled)
    {
        if (!enabled || ratio <= 1.0001f) return;

        double attackCoeff = Math.Exp(-1.0 / Math.Max(1.0, attackMs * 0.001 * sampleRate));
        double releaseCoeff = Math.Exp(-1.0 / Math.Max(1.0, releaseMs * 0.001 * sampleRate));
        double makeup = AudioMath.DbToLinear(makeupDb);
        double invRatioTerm = 1.0 - 1.0 / ratio; // Vorfaktor der Gain-Reduction

        for (int i = 0; i < count; i++)
        {
            double abs = Math.Abs(buffer[i]);
            double ec = abs > _envelope ? attackCoeff : releaseCoeff;
            _envelope = ec * _envelope + (1.0 - ec) * abs;

            float envDb = AudioMath.LinearToDb((float)Math.Max(_envelope, 1e-12));
            double gainDb = 0.0;
            if (envDb > thresholdDb)
            {
                double over = envDb - thresholdDb;
                gainDb = -over * invRatioTerm;
            }

            double targetGain = Math.Pow(10.0, gainDb / 20.0);
            double gc = targetGain < _gainSmooth ? attackCoeff : releaseCoeff;
            _gainSmooth = gc * _gainSmooth + (1.0 - gc) * targetGain;

            buffer[i] = (float)(buffer[i] * _gainSmooth * makeup);
        }
    }
}

/// <summary>
/// Die Kette in Sonar-Reihenfolge:
/// InputGain -> Highpass 80 Hz -> NoiseGate -> EQ(5) -> Compressor -> Limiter -> OutputGain -> Safety-Clamp
/// Haelt Zustand (Filter-Speicher, Envelopes) zwischen Bloecken.
/// Liest AppSettings pro Block neu ein -> Regler wirken live, ohne Neustart.
/// </summary>
public sealed class DspChain
{
    private readonly BiquadFilter _highPass = new();
    private readonly BiquadFilter _eqLow = new();
    private readonly BiquadFilter _eqBody = new();
    private readonly BiquadFilter _eqMid = new();
    private readonly BiquadFilter _eqPresence = new();
    private readonly BiquadFilter _eqHigh = new();

    private readonly INoiseSuppression _gate = new NoiseGate();
    private readonly DynamicsProcessor _compressor = new();
    private readonly DynamicsProcessor _limiter = new();

    private int _sampleRate = 48000;
    private int _lastSampleRate = -1;
    private bool _lastHighPass = false;
    private float _lastLow = float.NaN, _lastBody = float.NaN, _lastMid = float.NaN;
    private float _lastPresence = float.NaN, _lastHigh = float.NaN;

    public int SampleRate => _sampleRate;

    public void Configure(int sampleRate)
    {
        _sampleRate = Math.Max(8000, sampleRate);
        _lastSampleRate = -1; // erzwingt Neuberechnung der EQ-Koeffizienten
        Reset();
    }

    public void Reset()
    {
        _highPass.Reset(); _eqLow.Reset(); _eqBody.Reset();
        _eqMid.Reset(); _eqPresence.Reset(); _eqHigh.Reset();
        _gate.Reset(); _compressor.Reset(); _limiter.Reset();
    }

    private void UpdateEqIfNeeded(AppSettings s)
    {
        bool changed =
            _sampleRate != _lastSampleRate ||
            s.HighPassEnabled != _lastHighPass ||
            s.EqLowShelfDb != _lastLow || s.EqBodyDb != _lastBody ||
            s.EqMidDb != _lastMid || s.EqPresenceDb != _lastPresence ||
            s.EqHighShelfDb != _lastHigh;
        if (!changed) return;

        _highPass.SetHighPass(80.0, _sampleRate, 0.7071);
        _eqLow.SetLowShelf(100.0, _sampleRate, s.EqLowShelfDb);
        _eqBody.SetPeaking(250.0, _sampleRate, s.EqBodyDb, 1.0);
        _eqMid.SetPeaking(1000.0, _sampleRate, s.EqMidDb, 1.0);
        _eqPresence.SetPeaking(4000.0, _sampleRate, s.EqPresenceDb, 1.0);
        _eqHigh.SetHighShelf(8000.0, _sampleRate, s.EqHighShelfDb);

        _lastSampleRate = _sampleRate;
        _lastHighPass = s.HighPassEnabled;
        _lastLow = s.EqLowShelfDb; _lastBody = s.EqBodyDb; _lastMid = s.EqMidDb;
        _lastPresence = s.EqPresenceDb; _lastHigh = s.EqHighShelfDb;
    }

    public void Process(float[] buffer, int count, AppSettings s)
    {
        if (count <= 0) return;
        UpdateEqIfNeeded(s);

        // 1) Input Gain
        float inGain = AudioMath.DbToLinear(s.InputGainDb);
        if (Math.Abs(inGain - 1f) > 1e-4f)
            for (int i = 0; i < count; i++) buffer[i] *= inGain;

        // 2) Highpass 80 Hz
        if (s.HighPassEnabled) _highPass.ProcessInPlace(buffer, count);

        // 3) Noise Gate / Suppression
        _gate.ProcessInPlace(buffer, count, _sampleRate, s);

        // 4) EQ
        _eqLow.ProcessInPlace(buffer, count);
        _eqBody.ProcessInPlace(buffer, count);
        _eqMid.ProcessInPlace(buffer, count);
        _eqPresence.ProcessInPlace(buffer, count);
        _eqHigh.ProcessInPlace(buffer, count);

        // 5) Compressor (Ratio/Threshold aus CompressorAmount gemappt)
        _compressor.ProcessInPlace(buffer, count, _sampleRate,
            s.CompressorThresholdDb, s.CompressorRatio,
            attackMs: 10f, releaseMs: 120f,
            makeupDb: s.CompressorEnabled ? s.MakeupGainDb : 0f,
            enabled: s.CompressorEnabled);

        // 6) Limiter als zweite Dynamics-Stufe mit 20:1
        _limiter.ProcessInPlace(buffer, count, _sampleRate,
            s.LimiterCeilingDb, ratio: 20f,
            attackMs: 1f, releaseMs: 80f,
            makeupDb: 0f, enabled: s.LimiterEnabled);

        // 7) Output Gain + harte Safety-Grenze (verhindert Knacken am virtuellen Kabel)
        float outGain = AudioMath.DbToLinear(s.OutputGainDb);
        for (int i = 0; i < count; i++)
        {
            float v = buffer[i] * outGain;
            if (v > 0.999f) v = 0.999f;
            else if (v < -0.999f) v = -0.999f;
            buffer[i] = v;
        }
    }
}
