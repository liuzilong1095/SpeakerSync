namespace SpeakerSync.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetDefaultFont(Theme.Font(12f));
        Application.ThreadException += (_, e) =>
        {
            MessageBox.Show("程序遇到未处理的错误：\n" + e.Exception.Message, "声聚 SpeakerSync",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        Application.Run(new MainForm());
    }
}
