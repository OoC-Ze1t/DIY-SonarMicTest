using System.Windows.Forms;

namespace SonarMicLite;

/// <summary>
/// WinForms-Oberflaeche — bewusst das Gegenteil von SteelSeries GG:
/// kein Electron/Chromium, kein Rendern im Hintergrund, Timer laeuft nur
/// bei sichtbarem Fenster (wird beim Minimieren ins Tray gestoppt).
/// Layout/Manual-Controls statt Designer-Datei, damit du jeden Regler
/// im Source-Code direkt siehst und aendern kannst.
/// Alle Regler schreiben live in AppSettings -> AudioEngine/DspChain
/// lesen sie pro 10-ms-Block neu. Kein Neustart zum Tweaken noetig.
/// </summary>
public sealed class MainForm : Form
{
    private readonly AppSettings _settings;
    private readonly AudioEngine _engine;
    private bool _updatingUi;

    private ComboBox _inputCombo = new();
    private ComboBox _outputCombo = new();
    private ComboBox _monitorCombo = new();
    private ComboBox _presetCombo = new();

    private CheckBox _highPassCheck = new();
    private CheckBox _gateCheck = new();
    private CheckBox _compressorCheck = new();
    private CheckBox _limiterCheck = new();
    private CheckBox _monitorCheck = new();

    private ProgressBar _inputMeter = new();
    private ProgressBar _outputMeter = new();
    private Label _inputDbLabel = new();
    private Label _outputDbLabel = new();
    private Label _statusLabel = new();
    private Button _startButton = new();

    private readonly System.Windows.Forms.Timer _uiTimer = new();
    private readonly NotifyIcon _trayIcon = new();
    private readonly List<SliderRow> _sliders = new();

    private sealed class SliderRow
    {
        public TrackBar Track = new();
        public Label ValueLabel = new();
        public Func<float> GetValue = () => 0f;
        public string Unit = "";
    }

    public MainForm()
    {
        _settings = AppSettings.Load();
        _engine = new AudioEngine(_settings);
        _engine.ErrorOccurred += (_, msg) =>
        {
            if (IsHandleCreated && !IsDisposed)
                BeginInvoke((Action)(() => _statusLabel.Text = "Fehler: " + msg));
        };

        Text = "SonarMic Lite - nur Mikrofon";
        ClientSize = new Size(800, 920);
        MinimumSize = new Size(720, 520);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(28, 28, 30);
        ForeColor = Color.FromArgb(235, 235, 235);
        Font = new Font("Segoe UI", 9.5f);
        AutoScroll = true;

        int y = 14;
        AddLabel("SonarMic Lite", 20, y, 500, true, 16);
        y += 30;
        var subtitle = AddLabel("Die Mic-Kette von Sonar, ohne GG-Bloat: Gain -> Gate -> EQ -> Compressor -> Limiter -> VB-CABLE.  FPS-neutral, Tray-faehig, volle Kontrolle im Source.", 20, y, 760);
        subtitle.Height = 36;
        y += 46;

        // ---------- Geraete ----------
        y = AddSection(y, "GERAETE");
        AddLabel("Mikrofon (Eingang)", 20, y + 3, 180);
        _inputCombo = AddCombo(210, y, 430);
        _inputCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_updatingUi) return;
            _settings.InputDeviceId = GetSelectedId(_inputCombo);
            _settings.Save();
        };
        y += 32;

        AddLabel("Ziel: VB-CABLE Input", 20, y + 3, 180);
        _outputCombo = AddCombo(210, y, 430);
        _outputCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_updatingUi) return;
            _settings.OutputDeviceId = GetSelectedId(_outputCombo);
            _settings.Save();
        };
        var refreshButton = new Button
        {
            Text = "Aktualisieren",
            Location = new Point(650, y),
            Size = new Size(125, 26),
            BackColor = Color.FromArgb(55, 55, 60),
            ForeColor = Color.WhiteSmoke,
            FlatStyle = FlatStyle.Flat
        };
        refreshButton.Click += (_, _) => { LoadDevices(); RefreshUiFromSettings(); };
        Controls.Add(refreshButton);
        y += 32;

        AddLabel("Monitor (optional)", 20, y + 3, 180);
        _monitorCombo = AddCombo(210, y, 430);
        _monitorCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_updatingUi) return;
            _settings.MonitorDeviceId = GetSelectedId(_monitorCombo);
            _settings.Save();
        };
        y += 36;

        // ---------- Preset ----------
        y = AddSection(y, "PRESET (danach alles frei nachregeln)");
        _presetCombo = AddCombo(20, y, 320);
        _presetCombo.Items.AddRange(Presets.Names);
        _presetCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_updatingUi) return;
            if (_presetCombo.SelectedItem is string name)
            {
                Presets.Apply(name, _settings);
                RefreshUiFromSettings();
                _settings.Save();
            }
        };
        y += 38;

        // ---------- Pegel ----------
        y = AddSection(y, "PEGEL");
        AddSlider(ref y, "Mic Gain", -12, 36, "dB",
            () => _settings.InputGainDb, v => _settings.InputGainDb = v);
        AddSlider(ref y, "Output Gain", -20, 12, "dB",
            () => _settings.OutputGainDb, v => _settings.OutputGainDb = v);

        // ---------- Dynamik / Noise ----------
        y = AddSection(y, "NOISE GATE + COMPRESSOR + LIMITER");
        AddSlider(ref y, "Gate Threshold", -70, -25, "dB",
            () => _settings.GateThresholdDb, v => _settings.GateThresholdDb = v);
        AddSlider(ref y, "Compression (wie Sonar)", 0, 100, "%",
            () => _settings.CompressorAmount, v => _settings.CompressorAmount = v);
        AddSlider(ref y, "Makeup Gain", 0, 18, "dB",
            () => _settings.MakeupGainDb, v => _settings.MakeupGainDb = v);
        AddSlider(ref y, "Limiter Ceiling", -6, 0, "dB",
            () => _settings.LimiterCeilingDb, v => _settings.LimiterCeilingDb = v);

        // ---------- EQ ----------
        y = AddSection(y, "EQUALIZER (5 BAENDER)");
        AddSlider(ref y, "Low Shelf · 100 Hz", -12, 12, "dB",
            () => _settings.EqLowShelfDb, v => _settings.EqLowShelfDb = v);
        AddSlider(ref y, "Body · 250 Hz", -12, 12, "dB",
            () => _settings.EqBodyDb, v => _settings.EqBodyDb = v);
        AddSlider(ref y, "Mid · 1 kHz", -12, 12, "dB",
            () => _settings.EqMidDb, v => _settings.EqMidDb = v);
        AddSlider(ref y, "Presence · 4 kHz", -12, 12, "dB",
            () => _settings.EqPresenceDb, v => _settings.EqPresenceDb = v);
        AddSlider(ref y, "High Shelf · 8 kHz", -12, 12, "dB",
            () => _settings.EqHighShelfDb, v => _settings.EqHighShelfDb = v);

        // ---------- Schalter ----------
        y = AddSection(y, "SCHALTER");
        _highPassCheck = AddCheck("Highpass 80 Hz", 20, y,
            () => _settings.HighPassEnabled, v => _settings.HighPassEnabled = v);
        _gateCheck = AddCheck("Noise Gate", 220, y,
            () => _settings.GateEnabled, v => _settings.GateEnabled = v);
        _compressorCheck = AddCheck("Compressor", 400, y,
            () => _settings.CompressorEnabled, v => _settings.CompressorEnabled = v);
        _limiterCheck = AddCheck("Limiter", 590, y,
            () => _settings.LimiterEnabled, v => _settings.LimiterEnabled = v);
        y += 28;
        _monitorCheck = AddCheck("Monitoring an (nur mit Kopfhoerern!)", 20, y,
            () => _settings.MonitorEnabled, v => _settings.MonitorEnabled = v);
        y += 38;

        // ---------- Pegelanzeige ----------
        y = AddSection(y, "PEGELANZEIGE");
        AddLabel("Eingang", 20, y + 2, 80);
        _inputMeter = AddMeter(110, y);
        _inputDbLabel = AddLabel("-60 dB", 530, y + 2, 90);
        y += 28;
        AddLabel("Ausgang", 20, y + 2, 80);
        _outputMeter = AddMeter(110, y);
        _outputDbLabel = AddLabel("-60 dB", 530, y + 2, 90);
        y += 40;

        // ---------- Start / Status ----------
        _startButton = new Button
        {
            Text = "▶  Verarbeitung starten",
            Location = new Point(20, y),
            Size = new Size(320, 38),
            BackColor = Color.FromArgb(0, 110, 190),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            FlatStyle = FlatStyle.Flat
        };
        _startButton.Click += (_, _) => ToggleEngine();
        Controls.Add(_startButton);

        _statusLabel = AddLabel("Bereit.", 360, y + 8, 420);
        y += 52;

        var info = AddLabel(
            "Setup: Als Ausgabegeraet oben 'CABLE Input' waehlen. In Discord / im Spiel als Mikrofon 'CABLE Output' waehlen. " +
            "Discord-Audioverarbeitung (Krisp, Auto-Gain) ausschalten, sonst wird doppelt prozessiert. " +
            "Fenster minimieren = Tray (Timer aus, praktisch 0 % CPU). X = beenden, Einstellungen werden in settings.json gespeichert.",
            20, y, 760);
        info.Height = 58;

        // ---------- Timer fuer Meter (nur bei sichtbarem Fenster) ----------
        _uiTimer.Interval = 100;
        _uiTimer.Tick += OnUiTimerTick;
        _uiTimer.Start();

        // ---------- Tray ----------
        var trayMenu = new ContextMenuStrip();
        var openItem = new ToolStripMenuItem("Fenster oeffnen", null, (_, _) => RestoreFromTray());
        var toggleItem = new ToolStripMenuItem("Start / Stop", null, (_, _) => ToggleEngine());
        var exitItem = new ToolStripMenuItem("Beenden", null, (_, _) => Close());
        trayMenu.Items.AddRange(new ToolStripItem[] { openItem, toggleItem, exitItem });
        _trayIcon.Icon = SystemIcons.Application;
        _trayIcon.Text = "SonarMic Lite";
        _trayIcon.ContextMenuStrip = trayMenu;
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();

        // ---------- Fenster-Verhalten ----------
        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized)
            {
                Hide();
                _trayIcon.Visible = true;
                _uiTimer.Stop(); // im Tray kein UI-Rendering, kein Polling -> FPS frei
            }
        };

        FormClosing += (_, _) =>
        {
            _settings.Save();
            _uiTimer.Stop();
            _engine.Dispose();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        };

        LoadDevices();
        RefreshUiFromSettings();
        _statusLabel.Text = "Bereit. VB-CABLE als Ziel waehlen, dann Start druecken.";
    }

    // ---------- UI-Helfer ----------

    private Label AddLabel(string text, int x, int y, int width, bool bold = false, int fontSize = 10)
    {
        var label = new Label
        {
            AutoSize = false,
            Text = text,
            Location = new Point(x, y),
            Size = new Size(width, fontSize + 10),
            ForeColor = Color.FromArgb(235, 235, 235),
            Font = bold && fontSize > 10
                ? new Font("Segoe UI", fontSize, FontStyle.Bold)
                : bold
                    ? new Font("Segoe UI", 10f, FontStyle.Bold)
                    : new Font("Segoe UI", 9.5f)
        };
        Controls.Add(label);
        return label;
    }

    private int AddSection(int y, string title)
    {
        var label = AddLabel(title, 20, y, 720, true, 10);
        label.ForeColor = Color.FromArgb(245, 170, 60);
        return y + 26;
    }

    private ComboBox AddCombo(int x, int y, int width)
    {
        var combo = new ComboBox
        {
            Location = new Point(x, y),
            Size = new Size(width, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Color.FromArgb(45, 45, 50),
            ForeColor = Color.WhiteSmoke
        };
        Controls.Add(combo);
        return combo;
    }

    private ProgressBar AddMeter(int x, int y)
    {
        var meter = new ProgressBar
        {
            Location = new Point(x, y),
            Size = new Size(400, 18),
            Minimum = 0,
            Maximum = 100,
            Value = 0
        };
        Controls.Add(meter);
        return meter;
    }

    private void AddSlider(ref int y, string labelText, int min, int max, string unit,
        Func<float> getValue, Action<float> setValue)
    {
        AddLabel(labelText, 20, y + 3, 190);

        var track = new TrackBar
        {
            Location = new Point(220, y),
            Size = new Size(360, 30),
            Minimum = min,
            Maximum = max,
            TickStyle = TickStyle.None,
            SmallChange = 1,
            LargeChange = 5
        };
        var valueLabel = AddLabel("", 595, y + 3, 110);
        Controls.Add(track);

        var row = new SliderRow { Track = track, ValueLabel = valueLabel, GetValue = getValue, Unit = unit };
        _sliders.Add(row);

        track.Scroll += (_, _) =>
        {
            if (_updatingUi) return;
            setValue(track.Value);
            valueLabel.Text = unit.Length > 0 ? $"{track.Value} {unit}" : $"{track.Value}";
        };
        track.MouseUp += (_, _) => { if (!_updatingUi) _settings.Save(); };

        y += 30;
    }

    private CheckBox AddCheck(string text, int x, int y, Func<bool> getValue, Action<bool> setValue)
    {
        var check = new CheckBox
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(360, 22),
            ForeColor = Color.FromArgb(235, 235, 235),
            Checked = getValue()
        };
        check.CheckedChanged += (_, _) =>
        {
            if (_updatingUi) return;
            setValue(check.Checked);
            _settings.Save();
        };
        Controls.Add(check);
        return check;
    }

    // ---------- Geraete laden / UI aus Settings ----------

    private static string GetSelectedId(ComboBox combo) =>
        (combo.SelectedItem as AudioDeviceInfo)?.Id ?? "";

    private static void SelectDevice(ComboBox combo, string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        foreach (object item in combo.Items)
        {
            if (item is AudioDeviceInfo info && info.Id == id)
            {
                combo.SelectedItem = item;
                return;
            }
        }
    }

    private void LoadDevices()
    {
        bool wasUpdating = _updatingUi;
        _updatingUi = true;
        try
        {
            // Eingang
            string wantedInput = GetSelectedId(_inputCombo);
            if (string.IsNullOrEmpty(wantedInput)) wantedInput = _settings.InputDeviceId;
            _inputCombo.Items.Clear();
            foreach (AudioDeviceInfo d in AudioEngine.GetCaptureDevices()) _inputCombo.Items.Add(d);
            SelectDevice(_inputCombo, wantedInput);
            if (_inputCombo.SelectedIndex < 0 && _inputCombo.Items.Count > 0) _inputCombo.SelectedIndex = 0;
            _settings.InputDeviceId = GetSelectedId(_inputCombo);

            // Ausgang (Ziel fuer VB-CABLE)
            string wantedOutput = GetSelectedId(_outputCombo);
            if (string.IsNullOrEmpty(wantedOutput)) wantedOutput = _settings.OutputDeviceId;
            _outputCombo.Items.Clear();
            foreach (AudioDeviceInfo d in AudioEngine.GetRenderDevices()) _outputCombo.Items.Add(d);
            SelectDevice(_outputCombo, wantedOutput);
            if (_outputCombo.SelectedIndex < 0)
            {
                // Bequemlichkeit beim allerersten Start: CABLE Input vorwaehlen, falls vorhanden.
                for (int i = 0; i < _outputCombo.Items.Count; i++)
                {
                    if (_outputCombo.Items[i] is AudioDeviceInfo info &&
                        info.Name.Contains("CABLE", StringComparison.OrdinalIgnoreCase) &&
                        info.Name.Contains("Input", StringComparison.OrdinalIgnoreCase))
                    {
                        _outputCombo.SelectedIndex = i;
                        break;
                    }
                }
                if (_outputCombo.SelectedIndex < 0 && _outputCombo.Items.Count > 0)
                    _outputCombo.SelectedIndex = 0;
            }
            _settings.OutputDeviceId = GetSelectedId(_outputCombo);

            // Monitor (erste Zeile = aus)
            string wantedMonitor = GetSelectedId(_monitorCombo);
            if (string.IsNullOrEmpty(wantedMonitor)) wantedMonitor = _settings.MonitorDeviceId;
            _monitorCombo.Items.Clear();
            _monitorCombo.Items.Add(new AudioDeviceInfo("", "(kein Monitor)"));
            foreach (AudioDeviceInfo d in AudioEngine.GetRenderDevices()) _monitorCombo.Items.Add(d);
            SelectDevice(_monitorCombo, wantedMonitor);
            if (_monitorCombo.SelectedIndex < 0) _monitorCombo.SelectedIndex = 0;
            _settings.MonitorDeviceId = GetSelectedId(_monitorCombo);
        }
        finally
        {
            _updatingUi = wasUpdating;
        }
    }

    private void RefreshUiFromSettings()
    {
        _updatingUi = true;
        try
        {
            SelectDevice(_inputCombo, _settings.InputDeviceId);
            SelectDevice(_outputCombo, _settings.OutputDeviceId);
            SelectDevice(_monitorCombo, _settings.MonitorDeviceId);

            int presetIndex = Array.IndexOf(Presets.Names, _settings.SelectedPreset);
            _presetCombo.SelectedIndex = presetIndex; // -1 = leer bei "Custom nach Settings-Datei"

            foreach (SliderRow row in _sliders)
            {
                int v = (int)Math.Round(row.GetValue());
                v = Math.Clamp(v, row.Track.Minimum, row.Track.Maximum);
                row.Track.Value = v;
                row.ValueLabel.Text = row.Unit.Length > 0 ? $"{v} {row.Unit}" : $"{v}";
            }

            _highPassCheck.Checked = _settings.HighPassEnabled;
            _gateCheck.Checked = _settings.GateEnabled;
            _compressorCheck.Checked = _settings.CompressorEnabled;
            _limiterCheck.Checked = _settings.LimiterEnabled;
            _monitorCheck.Checked = _settings.MonitorEnabled;
        }
        finally
        {
            _updatingUi = false;
        }
    }

    // ---------- Start / Stop / Timer / Tray ----------

    private void ToggleEngine()
    {
        if (_engine.IsRunning)
        {
            _engine.Stop();
            _startButton.Text = "▶  Verarbeitung starten";
            _statusLabel.Text = "Gestoppt.";
            return;
        }

        _settings.InputDeviceId = GetSelectedId(_inputCombo);
        _settings.OutputDeviceId = GetSelectedId(_outputCombo);
        _settings.MonitorDeviceId = GetSelectedId(_monitorCombo);
        _settings.Save();

        try
        {
            _engine.Start();
            _startButton.Text = "■  Verarbeitung stoppen";
            _statusLabel.Text = _engine.StatusText;
        }
        catch (Exception ex)
        {
            _startButton.Text = "▶  Verarbeitung starten";
            _statusLabel.Text = "Fehler: " + ex.Message;
            MessageBox.Show(this,
                ex.Message + "\n\nTipp: VB-CABLE installiert? Oben 'CABLE Input' als Ziel waehlen, " +
                "in Discord/dem Spiel 'CABLE Output' als Mikrofon, Mikrofon in Windows auf 48 kHz stellen.",
                "SonarMic Lite", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void OnUiTimerTick(object? sender, EventArgs e)
    {
        if (IsDisposed) return;
        float inDb = _engine.InputPeakDb;
        float outDb = _engine.OutputPeakDb;
        _inputMeter.Value = DbToMeter(inDb);
        _outputMeter.Value = DbToMeter(outDb);
        _inputDbLabel.Text = $"{Math.Round(inDb)} dB";
        _outputDbLabel.Text = $"{Math.Round(outDb)} dB";
        _engine.DecayPeaks();
        if (_engine.IsRunning) _statusLabel.Text = _engine.StatusText;
    }

    private static int DbToMeter(float db)
    {
        if (db <= -60f) return 0;
        if (db >= 0f) return 100;
        return (int)((db + 60f) / 60f * 100f);
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        _trayIcon.Visible = false;
        _uiTimer.Start();
        Activate();
    }
}
