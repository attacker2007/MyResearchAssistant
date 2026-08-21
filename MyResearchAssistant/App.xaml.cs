using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Xaml;
using Serilog;
using System;
using MyResearchAssistant.Services;

namespace MyResearchAssistant;

public partial class App : Application
{
    private Window? _window;
    public IHost Host { get; }

    public App()
    {
        // Configure dedicated WebView2 user data folder for unpackaged WinUI 3
        try
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var webViewFolder = System.IO.Path.Combine(localAppData, "MyResearchAssistant", "WebView2Data");
            System.IO.Directory.CreateDirectory(webViewFolder);
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", webViewFolder);
        }
        catch { }

        InitializeComponent();

        Log.Logger = new LoggerConfiguration()
            .WriteTo.Debug()
            .WriteTo.File("logs/research_assistant.txt", rollingInterval: RollingInterval.Day)
            .CreateLogger();

        Host = Microsoft.Extensions.Hosting.Host.CreateDefaultBuilder()
            .UseSerilog()
            .ConfigureServices((context, services) =>
            {
                services.AddSingleton<IDocumentExtractorService, DocumentExtractorService>();
                services.AddSingleton<ICustomPaperService, CustomPaperService>();
                services.AddSingleton<IProjectService, ProjectService>();
                services.AddSingleton<IChatHistoryService, ChatHistoryService>();
                services.AddHttpClient<IZoteroApiService, ZoteroApiService>();
                services.AddSingleton<IZoteroSyncService, ZoteroSyncService>();
                services.AddSingleton<IPdfParserService, PdfParserService>();
                services.AddSingleton<ITextChunkerService, TextChunkerService>();
                services.AddSingleton<ILanceDbService, LanceDbService>();

                // Concrete AI provider implementations
                services.AddHttpClient<LocalEmbeddingService>();
                services.AddHttpClient<OllamaLlmProvider>();
                services.AddHttpClient<LmStudioEmbeddingService>();
                services.AddHttpClient<LmStudioLlmProvider>();
                services.AddHttpClient<OnlineLlmProvider>();

                // Manager singleton
                services.AddSingleton<AiProviderManager>();

                // Register manager as ILLMProvider and IEmbeddingService interface implementations
                services.AddSingleton<ILLMProvider>(sp => sp.GetRequiredService<AiProviderManager>());
                services.AddSingleton<IEmbeddingService>(sp => sp.GetRequiredService<AiProviderManager>());

                services.AddSingleton<IRagPipelineService, RagPipelineService>();
                services.AddSingleton<IKnowledgeGraphService, KnowledgeGraphService>();
                services.AddSingleton<IAssistantToolsService, AssistantToolsService>();
                services.AddSingleton<ISourceMiniChatService, SourceMiniChatService>();
            })
            .Build();
    }

    public static Window? MainWindowInstance { get; private set; }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        MainWindowInstance = _window;
        _window.Activate();

        // Background pre-load of persisted vector chunks
        System.Threading.Tasks.Task.Run(async () =>
        {
            try
            {
                var lanceDb = Host.Services.GetRequiredService<ILanceDbService>();
                await lanceDb.InitializeAsync();
            }
            catch { }
        });
    }
}
