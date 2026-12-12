using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace SonarMicLite;

/// <summary>Geraete-Eintrag fuer die ComboBoxen (Windows-ID + Anzeigename).</summary>
public sealed record AudioDeviceInfo(string Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// WASAPI Engine, low-latency by design:
///  - Eingabe: WasapiCapture im Event-Sync-Modus mit 10 ms, native Samplerate
///  - Verarbeitung: Mono-Float, wiederverwendete Buffer, null Allokationen im
///    Callback (ausser dem unvermeidbaren ersten Resize)
///  - Ausgabe: PCM16 Stereo (L=R=Mono-Signal) an VB-CABLE Input. Stereo-16
///    wird von praktisch jedem Endpunkt/Driver akzeptiert, float-mono nicht.
///    VB-CABLE liefert das in Discord/Ingame-Voice als "CABLE Output" wieder.
/// CPU-Ziel: unter 0,5 % eines Kerns. Kein Hooking ins Spiel -> Anti-Cheat-safe.
/// </summary>
public sealed class AudioEngine : IDisposable
{
    private readonly AppSettings _settings;
    private readonly DspChain _dsp = new();

    private MMDeviceEnumerator? _enumerator;
    private WasapiCapture? _capture;
    private WasapiOut? _output;
    private WasapiOut? _monitorOutput;
    private BufferedWaveProvider? _outputProvider;
    private BufferedWaveProvider? _monitorProvider;

    // Wiederverwendete Arbeitsbuffer (nur Capture-Thread fasst sie an -> kein Lock noetig)
    private float[] _workBuffer = new float[8192];
    private byte[] _byteBuffer = new byte[8192 * 4]; // Stereo int16

    private volatile float _inputPeak;
    private volatile float _outputPeak;

    public bool IsRunning { get; private set; }
    public string StatusText { get; private set; } = "Gestoppt";

    public float InputPeakDb => AudioMath.LinearToDb(_inputPeak);
    public float OutputPeakDb => AudioMath.LinearToDb(_outputPeak);

    public event EventHandler<string>? ErrorOccurred;

    public AudioEngine(AppSettings settings) => _settings = settings;

    // ---------- Geraete auflisten ----------

    public static List<AudioDeviceInfo> GetCaptureDevices() => GetDevices(DataFlow.Capture);
    public static List<AudioDeviceInfo> GetRenderDevices() => GetDevices(DataFlow.Render);

    private static List<AudioDeviceInfo> GetDevices(DataFlow flow)
    {
        var result = new List<AudioDeviceInfo>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (MMDevice device in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
            {
                result.Add(new AudioDeviceInfo(device.ID, device.FriendlyName));
            }
        }
        catch
        {
            // Keine Geraete / COM-Problem -> leere Liste, UI zeigt dann nichts an.
        }
        return result;
    }

    private MMDevice? FindDevice(DataFlow flow, string id)
    {
        _enumerator ??= new MMDeviceEnumerator();
        if (string.IsNullOrWhiteSpace(id)) return null;
        foreach (MMDevice device in _enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
        {
            if (device.ID == id) return device;
        }
        return null;
    }

    // ---------- Start / Stop ----------

    public void Start()
    {
        if (IsRunning) return;

        try
        {
            MMDevice? input = FindDevice(DataFlow.Capture, _settings.InputDeviceId)
                           ?? _enumerator?.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia);
            MMDevice? output = FindDevice(DataFlow.Render, _settings.OutputDeviceId);

            if (input == null)
                throw new InvalidOperationException("Kein Mikrofon gefunden. In Windows unter Einstellungen > Sound ein Standard-Mikrofon festlegen.");
            if (output == null)
                throw new InvalidOperationException("Kein Ausgabegeraet gewaehlt. Bitte 'CABLE Input (VB-Audio Virtual Cable)' als Ziel waehlen (VB-CABLE installiert?).");

            _capture = new WasapiCapture(input, true, 10); // (Geraet, EventSync, 10 ms) — hier fuer mehr Puffer auf 20 stellen
            int sampleRate = _capture.WaveFormat.SampleRate;
            _dsp.Configure(sampleRate);

            var providerFormat = new WaveFormat(sampleRate, 16, 2); // Stereo PCM16, L=R
            _outputProvider = new BufferedWaveProvider(providerFormat)
            {
                DiscardOnBufferOverflow = true,
                BufferLength = sampleRate * 4 * 2 // 2 Sekunden Puffer in Bytes
            };
            _output = new WasapiOut(output, AudioClientShareMode.Shared, true, 10);
            _output.Init(_outputProvider);

            // Optional: Monitoring auf ein separates, echtes Wiedergabegeraet
            if (_settings.MonitorEnabled &&
                !string.IsNullOrWhiteSpace(_settings.MonitorDeviceId) &&
                _settings.MonitorDeviceId != _settings.OutputDeviceId)
            {
                MMDevice? monitor = FindDevice(DataFlow.Render, _settings.MonitorDeviceId);
                if (monitor != null)
                {
                    _monitorProvider = new BufferedWaveProvider(providerFormat)
                    {
                        DiscardOnBufferOverflow = true,
                        BufferLength = sampleRate * 4 // 1 Sekunde
                    };
                    _monitorOutput = new WasapiOut(monitor, AudioClientShareMode.Shared, true, 10);
                    _monitorOutput.Init(_monitorProvider);
                }
            }

            _capture.DataAvailable += OnDataAvailable;
            _capture.RecordingStopped += OnRecordingStopped;

            _output.Play();
            _monitorOutput?.Play();
            _inputPeak = 0f; _outputPeak = 0f;
            _capture.StartRecording();

            IsRunning = true;
            StatusText = $"Laeuft   {sampleRate} Hz   Mono-Kette   Ziel: {output.FriendlyName}";
        }
        catch (Exception ex)
        {
            StopInternal();
            StatusText = "Fehler: " + ex.Message;
            throw;
        }
    }

    public void Stop()
    {
        StopInternal();
        StatusText = "Gestoppt";
    }

    private void StopInternal()
    {
        IsRunning = false;
        try { _capture?.StopRecording(); } catch { /* schon gestoppt */ }

        if (_capture != null)
        {
            _capture.DataAvailable -= OnDataAvailable;
            _capture.RecordingStopped -= OnRecordingStopped;
            _capture.Dispose(); _capture = null;
        }
        try { _output?.Stop(); } catch { }
        _output?.Dispose(); _output = null;
        try { _monitorOutput?.Stop(); } catch { }
        _monitorOutput?.Dispose(); _monitorOutput = null;

        _outputProvider = null;
        _monitorProvider = null;
        _enumerator?.Dispose(); _enumerator = null;
        _inputPeak = 0f; _outputPeak = 0f;
    }

    public void Dispose()
    {
        StopInternal();
        GC.SuppressFinalize(this);
    }

    // Von der UI (10 Hz) aufgerufen, damit die Pegelanzeige faellt statt klebt.
    public void DecayPeaks()
    {
        _inputPeak *= 0.82f;
        _outputPeak *= 0.82f;
    }

    // ---------- Audio-Callback ----------

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (IsRunning && e.Exception != null)
        {
            ErrorOccurred?.Invoke(this, e.Exception.Message);
        }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        try
        {
            WaveFormat format = _capture!.WaveFormat;
            int channels = Math.Max(1, format.Channels);
            int bytesPerSample = Math.Max(1, format.BitsPerSample / 8);
            int frameSize = bytesPerSample * channels;
            int frames = e.BytesRecorded / frameSize;
            if (frames <= 0) return;

            EnsureCapacity(frames);

            float inPeak = 0f;
            for (int f = 0; f < frames; f++)
            {
                int frameOffset = f * frameSize;
                float sample = 0f;

                for (int ch = 0; ch < channels; ch++)
                {
                    int pos = frameOffset + ch * bytesPerSample;
                    float v = 0f;

                    if (format.BitsPerSample == 32 && format.Encoding == WaveFormatEncoding.IeeeFloat)
                    {
                        if (pos + 4 <= e.Buffer.Length) v = BitConverter.ToSingle(e.Buffer, pos);
                    }
                    else if (format.BitsPerSample == 32)
                    {
                        if (pos + 4 <= e.Buffer.Length) v = BitConverter.ToInt32(e.Buffer, pos) / 2147483648f;
                    }
                    else if (format.BitsPerSample == 24 && pos + 3 <= e.Buffer.Length)
                    {
                        int val = e.Buffer[pos] | (e.Buffer[pos + 1] << 8) | (e.Buffer[pos + 2] << 16);
                        if ((val & 0x800000) != 0) val -= 0x1000000;
                        v = val / 8388608f;
                    }
                    else if (format.BitsPerSample == 16)
                    {
                        if (pos + 2 <= e.Buffer.Length) v = BitConverter.ToInt16(e.Buffer, pos) / 32768f;
                    }
                    // Andere Formate: Beitrag 0 (in der Praxis 16/24/32-float durch WASAPI abgedeckt)

                    sample += v;
                }

                sample /= channels; // Stereo-Mic -> Mono
                _workBuffer[f] = sample;
                float a = Math.Abs(sample);
                if (a > inPeak) inPeak = a;
            }
            if (inPeak > _inputPeak) _inputPeak = inPeak;

            // DSP-Kette: Gain -> HP -> Gate -> EQ -> Comp -> Limiter -> Output
            _dsp.Process(_workBuffer, frames, _settings);

            // Mono -> Stereo PCM16 verdoppeln (L=R) fuer VB-CABLE / Monitor
            float outPeak = 0f;
            for (int f = 0; f < frames; f++)
            {
                float v = _workBuffer[f];
                float a = Math.Abs(v);
                if (a > outPeak) outPeak = a;

                int clamped = (int)Math.Round(v * 32767f);
                if (clamped > short.MaxValue) clamped = short.MaxValue;
                else if (clamped < short.MinValue) clamped = short.MinValue;
                short s16 = (short)clamped;

                BitConverter.TryWriteBytes(_byteBuffer.AsSpan(f * 4, 2), s16);
                BitConverter.TryWriteBytes(_byteBuffer.AsSpan(f * 4 + 2, 2), s16);
            }
            if (outPeak > _outputPeak) _outputPeak = outPeak;

            int byteCount = frames * 4;
            _outputProvider?.AddSamples(_byteBuffer, 0, byteCount);
            if (_settings.MonitorEnabled)
                _monitorProvider?.AddSamples(_byteBuffer, 0, byteCount);
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke(this, ex.Message);
        }
    }

    private void EnsureCapacity(int frames)
    {
        if (_workBuffer.Length < frames)
            Array.Resize(ref _workBuffer, frames);
        int neededBytes = frames * 4;
        if (_byteBuffer.Length < neededBytes)
            Array.Resize(ref _byteBuffer, neededBytes);
    }
}
