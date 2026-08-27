using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Xaml;
using Serilog;
using System;
using System.IO;
using MyResearchAssistant.Services;

namespace MyResearchAssistant;

public partial class App : Application
{
    private Window? _window;
    public IHost Host { get; }

    public App()
    {
        // Global exception logging
        this.UnhandledException += (s, e) =>
        {
            try
            {
                var msg = $"[App.UnhandledException] {e.Message}\n{e.Exception}\n{e.Exception?.StackTrace}";
                Log.Error(e.Exception, "Unhandled XAML exception: {Message}", e.Message);
                File.AppendAllText("crash_log.txt", $"{DateTime.Now}: {msg}\n\n");
            }
            catch { }
            e.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            try
            {
                var ex = e.ExceptionObject as Exception;
                var msg = $"[AppDomain.UnhandledException] {ex?.Message}\n{ex?.StackTrace}";
                Log.Error(ex, "Unhandled AppDomain exception");
                File.AppendAllText("crash_log.txt", $"{DateTime.Now}: {msg}\n\n");
            }
            catch { }
        };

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
                services.AddHttpClient<IScholarlyEnrichmentService, ScholarlyEnrichmentService>();
                services.AddHttpClient<IAcademicDiscoveryService, AcademicDiscoveryService>();
                services.AddSingleton<ISynthesisService, SynthesisService>();
                services.AddSingleton<ITextToSpeechService, TextToSpeechService>();
            })
            .Build();
    }

    public static Window? MainWindowInstance { get; private set; }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        try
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
        catch (Exception ex)
        {
            File.AppendAllText("crash_log.txt", $"{DateTime.Now}: [OnLaunched Exception] {ex.Message}\n{ex.StackTrace}\n\n");
            throw;
        }
    }
}
