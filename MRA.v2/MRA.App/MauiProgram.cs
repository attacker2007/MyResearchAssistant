using Microsoft.Extensions.Logging;
using MRA.App.Pages;
using MRA.App.Services;
using MRA.Core;
using MRA.Core.Plugins;

namespace MRA.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();

#if DEBUG
        builder.Logging.AddDebug();
#endif

        var dbPath = Path.Combine(FileSystem.AppDataDirectory, "mra_v2.db");
        // Max concurrency 2 keeps low-end Windows 10 laptops and budget Android devices responsive
        builder.Services.AddMraCore(dbPath, maxBackgroundConcurrency: 2);

        builder.Services.AddSingleton<LocalizationService>();
        builder.Services.AddSingleton<ThemeService>();
        builder.Services.AddSingleton<AppStateService>();
        builder.Services.AddSingleton<NaturalTtsService>();

        builder.Services.AddSingleton<ChatPage>();
        builder.Services.AddSingleton<DocumentsPage>();
        builder.Services.AddSingleton<PluginsPage>();
        builder.Services.AddSingleton<SettingsPage>();
        builder.Services.AddSingleton<AppShell>();

        var app = builder.Build();

        // Zero plugins bundled by default: only discover user-installed plugins from AppData/plugins
        var pluginHost = app.Services.GetRequiredService<PluginHost>();
        var externalPluginsDir = Path.Combine(FileSystem.AppDataDirectory, "plugins");
        pluginHost.DiscoverExternalPlugins(externalPluginsDir);

        return app;
    }
}
