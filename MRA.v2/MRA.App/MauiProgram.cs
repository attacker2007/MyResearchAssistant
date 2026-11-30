using Microsoft.Extensions.Logging;
using MRA.App.Pages;
using MRA.App.Services;
using MRA.Core;
using MRA.Core.Online;
using MRA.Core.Plugins;
using MRA.Plugins;

namespace MRA.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>();

#if DEBUG
        builder.Logging.AddDebug();
#endif

        var dbPath = Path.Combine(FileSystem.AppDataDirectory, "mra_v2.db");
        builder.Services.AddMraCore(dbPath, maxBackgroundConcurrency: 4);

        builder.Services.AddSingleton<LocalizationService>();
        builder.Services.AddSingleton<ThemeService>();
        builder.Services.AddSingleton<AppStateService>();

        builder.Services.AddSingleton<ChatPage>();
        builder.Services.AddSingleton<DocumentsPage>();
        builder.Services.AddSingleton<PluginsPage>();
        builder.Services.AddSingleton<SettingsPage>();
        builder.Services.AddSingleton<AppShell>();

        var app = builder.Build();

        // Register optional built-in plugins + scan user plugins folder for external .dll plugins
        var pluginHost = app.Services.GetRequiredService<PluginHost>();
        var online = app.Services.GetRequiredService<OnlineResearchService>();
        MraBuiltInPlugins.RegisterAll(pluginHost, online);

        var externalPluginsDir = Path.Combine(FileSystem.AppDataDirectory, "plugins");
        pluginHost.DiscoverExternalPlugins(externalPluginsDir);

        return app;
    }
}
