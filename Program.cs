using System.Windows.Forms;

namespace SonarMicLite;

/// <summary>
/// Einstiegspunkt. Bewusst minimal: kein Installer-Service, kein Auto-Updater,
/// kein Hintergrund-Polling. Die App laeuft nur, wenn du auf Start drueckst
/// (bzw. im Tray minimiert ist) — das ist der FPS-Vorteil gegenueber GG/Sonar.
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
