Fully Build with Artificial Inteligence!


# SonarMic Lite — nur Mikrofon, kein SteelSeries GG-Bloat

Eine schlanke Copycat der **Mikrofon-Sektion** von SteelSeries Sonar:
Mikrofon rein, verarbeitet als virtuelles Mikrofon raus — für Discord,
TeamSpeak und Ingame-Voice (CS2, Valorant, Rust, Apex …).

**Was diese Version NICHT ist:** Kein Mixer für Game/Chat/Media, keine
7.1-Virtualisierung, kein Overlay, kein RGB, kein Login, kein Auto-Updater,
keine Telemetrie, keine Hooks in dein Spiel. Dadurch praktisch
FPS-neutral (Ziel: < 0,5 % CPU, < 50 MB RAM) und Anti-Cheat-safe.

> Dies ist ein Eigenbau nach dem Funktionsprinzip (Gain → Noise-Gate →
> EQ → Compressor → Limiter → virtuelles Gerät), kein SteelSeries-Code.

---

## Signal-Kette (identisch aufgebaut wie bei Sonar)

```
Dein Mikrofon (WASAPI, nativ, meist 48 kHz, 10-ms-Blöcke)
  → Input Gain
  → Highpass 80 Hz        (entfernt Brummen / Tastatur-Thump)
  → Noise Gate            (Tastatur & Lüfter in Sprechpausen weg)
  → EQ 5 Bänder           (100 / 250 / 1k / 4k Presence / 8k Shelf)
  → Compressor            (gleiche Lautstärke, kein Clipping bei Ansagen)
  → Limiter               (Brickwall bei -1 dB)
  → Output Gain
  → VB-CABLE Input        (virtuelles Kabel)
        ↓
  Discord / Spiel hört "CABLE Output" als dein Mikrofon
```

Intern wird alles **mono** gerechnet (Mikrofone sind mono) und erst am
Ausgang als Stereo (L=R) an VB-CABLE übergeben — das akzeptiert jeder
Treiber. Es werden **keine Buffer pro Block allokiert** (Wiederverwendung),
der Audio-Callback ist nur DSP-Mathe.

---

## Voraussetzungen

1. **Windows 10/11 (x64)**
2. **VB-CABLE** (einmalig installieren, danach ist es ein normales
   Windows-Audiogerät): https://vb-audio.com/Cable/
   - Nach der Installation erscheint `CABLE Input` (das füttern wir)
     und `CABLE Output` (das wählen Apps als Mikrofon).
   - Für private Nutzung kostenlos. Wenn du die fertige .exe öffentlich
     verteilen willst, beachte die Lizenz von VB-Audio.
3. **.NET 8 SDK** zum Bauen: https://dotnet.microsoft.com/download
   (oder Visual Studio 2022 mit Workload „Desktopentwicklung mit .NET“)

## Bauen

Einfachste Variante (im Projektordner):

```bat
build.bat
```

Das erzeugt unter `publish\` eine eigenständige `SonarMicLite.exe`
(kein .NET musst du am Ziel-PC installieren — self-contained).

Manuell geht es auch:

```bat
dotnet publish SonarMicLite.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

Zum Debuggen in Visual Studio / VS Code einfach F5 — Projekt ist eine
normale `net8.0-windows` WinForms-App mit einer NuGet-Abhängigkeit
(NAudio 2.2.1, nur für WASAPI-Gerätezugriff).

## Benutzung

1. **Mikrofon in Windows auf 48 kHz stellen** (optional, aber empfohlen):
   Einstellungen → System → Sound → Mikrofon → Eigenschaften →
   Erweitert → `2 Kanäle, 16 Bit, 48000 Hz`. VB-CABLE-Geräte ebenfalls
   auf 48000 Hz. Dann bleibt die Latenz minimal und stabil.
2. **SonarMic Lite starten.**
3. Oben einstellen:
   - **Mikrofon (Eingang):** dein echtes Mikrofon
   - **Ziel:** `CABLE Input (VB-Audio Virtual Cable)` ← wichtig!
   - Monitor nur einschalten, wenn du dich selbst hören willst
     (echtes Wiedergabegerät wählen, sonst Rückkopplung!)
4. Preset wählen (z. B. *Competitive (FPS)* für harten Calls-Sound,
   *Clear Voice* als Allround) — danach jeden Regler frei nachziehen,
   Regler wirken **live** beim Sprechen.
5. **Start drücken.**
6. **In Discord / im Spiel** als Mikrofon `CABLE Output` wählen.
7. **Doppelklick auf das Tray-Icon** holt das Fenster zurück;
   Fenster minimieren = läuft im Tray weiter (UI-Timer aus → 0 % extra).
   Mit `X` beenden. Einstellungen landen in `settings.json` neben der .exe.

### Wichtig: Doppel-Verarbeitung vermeiden

In Discord unter *Sprache → Audioverarbeitung* alles ausschalten
(Krisp, Auto-Gain, Echo-Unterdrückung) — sonst verarbeitest du doppelt
und die Latenz steigt. Die Kette hier macht EQ/Compressor/Gate schon.

### Pegel-Richtwerte (wie bei Sonar)

- Eingangsdämpfung: Eingang sollte beim Sprechen auf etwa **-12 bis -6 dB**
  anzeigen (nicht im Roten). Falls zu leise → Mic Gain hoch,
  falls er clippt → Mic Gain runter (Compressor kann Pegelspitzen
  erst NACH dem Gain fixen, Clipping am Mikrofon selbst nicht).
- Ausgang: etwa **-6 bis -3 dB** ist ein gesunder Discord-Pegel.
- Gate-Threshold: langsam hochdrehen, bis Tastatur in Pausen verschwindet,
  aber Satzanfänge noch sauber durchkommen. -50 dB ist ein guter Start,
  -42 dB (Competitive-Preset) ist aggressiv gegen Tastatur.

## Dateien — wo ist was (deine volle Kontrolle)

| Datei | Inhalt |
|---|---|
| `Dsp.cs` | **Das Herz.** Biquad-EQ (RBJ), Noise-Gate, Compressor, Limiter, Kette-Reihenfolge. Reine Mathe, null Windows-Abhängigkeit. |
| `AudioEngine.cs` | WASAPI rein/raus (NAudio), 10-ms-Blöcke, Mono→Stereo, Pegelmessung. Latenz-Werte hier änderbar. |
| `MainForm.cs` | WinForms-UI (Geräte, Regler, Presets, Meter, Tray). Kein Designer-Kauderwelsch. |
| `Settings.cs` | Alle Parameter + `settings.json` laden/speichern. |
| `Presets.cs` | Die 6 Presets als offene Werte-Sätze — eigene Presets = einfach hier ergänzen. |
| `Program.cs` | Einstiegspunkt, sonst nichts. |

### Latenz / Knacken selbst tunen

In `AudioEngine.cs` stehen zwei `latency: 10`-Werte (Eingang, Ausgang).
Knackt es bei dir, auf `20` erhöhen (mehr Puffer, ~10 ms mehr Latenz).
Buffer des `BufferedWaveProvider`s ist bewusst 2 Sekunden groß, damit
ein kurzer UI-Ruckler am Ausgang keine Lücke reißt.

### Eigene Noise-Cancellation (RNNoise) nachrüsten

In `Dsp.cs` gibt es die Schnittstelle `INoiseSuppression`. V1 nutzt
`NoiseGate` (fast gratis). RNNoise (Mozilla) läuft in 480-Sample-Frames
bei 48 kHz über eine native `rnnoise.dll` (P/Invoke) und würde das Gate
stärker ersetzen — nur diese Schnittstelle neu implementieren und in
`DspChain` austauschen, Rest des Codes bleibt unverändert. Das ist der
bewusste Trade-off: Gate = ~0 % CPU, behandelt aber nur Pausen;
neuronales Denoise = behandelt auch Geräusche während du sprichst,
kostet etwas mehr CPU und Latenz.

### Compressor-Mapping (der eine Sonar-Slider)

`CompressorAmount` 0–100 % bildet Ratio (1:1 bis 10:1) und Threshold
(-8 bis -30 dB) in `Settings.cs` ab. Attack 10 ms / Release 120 ms
stehen fest in `Dsp.cs` (`DspChain.Process`) — auch dort änderbar.

## Troubleshooting

- **Kein Ton in Discord:** Ziel oben muss `CABLE Input` sein,
  in Discord `CABLE Output` als Mikrofon. Das ist der häufigste Fehler.
- **Nur Rauschen, obwohl Gate an ist:** Gate-Threshold schrittweise
  Richtung -40 dB, bis es in Pausen verschwinden sollte. Mikrofon-
  Verstärkung in Windows prüfen (dort nicht auf 100 % stellen).
- **Knacken / Aussetzer:** Latenz auf 20 ms (`AudioEngine.cs`),
  Mikrofon + VB-CABLE beide auf 48000 Hz stellen, USB-Mikrofon möglichst
  direkt am Rechner (kein Hub mit anderen Audiogeräten).
- **Zu leise Gesamt:** Output Gain hoch oder Makeup Gain hoch —
  nicht beides extrem, Limiter schluckt sonst Dynamik.
- **Hall/Echo bei anderen:** Die hören dein Monitoring. Monitor nur
  mit Kopfhörern nutzen, nie mit offenen Lautsprechern.
- **`settings.json` zurücksetzen:** App beenden, Datei löschen,
  neu starten — Defaults werden gesetzt.

## Warum das FPS besser ist als Sonar/GG

GG/Sonar ist eine Electron-App (Chromium rendert dauernd) plus
Overlay-, RGB-, Moments- und Sensor-Dienste, die auch ohne Spiel
laufen. Hier: native WinForms-App, kein Rendering im Tray (Timer stoppt
beim Minimieren), Audio nur auf einem WASAPI-Callback mit ~10 ms
Blöcken, kein Hooking/Injection im Spielprozess. Wenn kein Mikrofon
aktiv aufgenommen wird, wird auch nichts verarbeitet.
