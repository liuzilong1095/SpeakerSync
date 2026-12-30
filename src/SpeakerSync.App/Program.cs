using SpeakerSync.Core.Localization;

namespace SpeakerSync.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        AppSettings settings = AppSettings.Load();
        Loc.SetLanguage(LanguagePrefs.Resolve(settings.Language));

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetDefaultFont(Theme.Font(12f));
        Application.ThreadException += (_, e) =>
        {
            MessageBox.Show(Loc.UnhandledError(e.Exception.Message), Loc.AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        Application.Run(new MainForm());
    }
}
