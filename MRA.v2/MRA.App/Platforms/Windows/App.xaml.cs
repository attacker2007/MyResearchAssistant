using Microsoft.UI.Xaml;

namespace MRA.App.WinUI;

public partial class App : MauiWinUIApplication
{
    public App()
    {
        this.InitializeComponent();
        this.UnhandledException += (_, e) =>
        {
            LogCrash("WinUI.UnhandledException", e.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) LogCrash("AppDomain.UnhandledException", ex);
        };
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    private static void LogCrash(string source, Exception? ex)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyResearchAssistant");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.log"), $"[{DateTime.Now:O}] {source}: {ex}\n\n");
        }
        catch { }
    }
}
