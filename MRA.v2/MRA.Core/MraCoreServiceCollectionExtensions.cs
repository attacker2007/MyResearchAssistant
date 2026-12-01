using Microsoft.Extensions.DependencyInjection;
using MRA.Core.AI;
using MRA.Core.Analysis;
using MRA.Core.Background;
using MRA.Core.Documents;
using MRA.Core.Online;
using MRA.Core.Plugins;
using MRA.Core.Storage;
using MRA.Core.Updates;

namespace MRA.Core;

public static class MraCoreServiceCollectionExtensions
{
    public static IServiceCollection AddMraCore(this IServiceCollection services, string databasePath, int maxBackgroundConcurrency = 4)
    {
        services.AddSingleton(_ => new MraDatabase(databasePath));
        services.AddSingleton(_ =>
        {
            var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("MyResearchAssistant/2.3 (mailto:research@mra.local)");
            return client;
        });
        services.AddSingleton<IAiClient, UnifiedAiClient>();
        services.AddSingleton<OfflineFolderService>();
        services.AddSingleton<FolderWatcherService>();
        services.AddSingleton<DocumentContextBuilder>();
        services.AddSingleton<OnlineResearchService>();
        services.AddSingleton<BasicAnalysisService>();
        services.AddSingleton<AppUpdateService>();
        services.AddSingleton<IBackgroundActivityManager>(_ => new BackgroundActivityManager(maxBackgroundConcurrency));
        services.AddSingleton<PluginHost>();
        return services;
    }
}
