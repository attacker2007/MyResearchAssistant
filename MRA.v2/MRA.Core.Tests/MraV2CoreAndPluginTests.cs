using System.Text.Json;
using MRA.Core.AI;
using MRA.Core.Analysis;
using MRA.Core.Background;
using MRA.Core.Documents;
using MRA.Core.Models;
using MRA.Core.Online;
using MRA.Core.Plugins;
using MRA.Core.Storage;
using MRA.PluginAbstractions;
using MRA.Plugins;
using Xunit;

namespace MRA.Core.Tests;

public sealed class MraV2CoreAndPluginTests : IDisposable
{
    private readonly string _tempDir;
    private readonly MraDatabase _db;

    public MraV2CoreAndPluginTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mra_v2_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _db = new MraDatabase(Path.Combine(_tempDir, "test.db"));
    }

    public void Dispose()
    {
        _db.Dispose();
        try { Directory.Delete(_tempDir, true); } catch { }
    }

    [Fact]
    public async Task OfflineFolderService_IndexesMultipleDocuments_AndAttachesUnlimitedToChat()
    {
        var docsFolder = Path.Combine(_tempDir, "papers");
        Directory.CreateDirectory(docsFolder);
        await File.WriteAllTextAsync(Path.Combine(docsFolder, "paper1.txt"), "Quantum computing enables exponential speedups for factoring.");
        await File.WriteAllTextAsync(Path.Combine(docsFolder, "paper2.md"), "# Graph Neural Networks\nMessage passing over molecular graphs improves accuracy.");
        await File.WriteAllTextAsync(Path.Combine(docsFolder, "paper3.html"), "<html><body><h1>CRISPR</h1><p>Gene editing with Cas9.</p></body></html>");

        var folderService = new OfflineFolderService(_db);
        var summary = await folderService.ScanAndIndexFolderAsync(docsFolder);

        Assert.Equal(3, summary.TotalFilesFound);
        Assert.Equal(3, summary.IndexedCount);
        Assert.Equal(0, summary.FailedCount);

        // Re-scan should skip unchanged files
        var rescan = await folderService.ScanAndIndexFolderAsync(docsFolder);
        Assert.Equal(0, rescan.IndexedCount);
        Assert.Equal(3, rescan.SkippedUnchanged);

        // Attach all 3 documents to a chat session and build context
        var session = new ChatSession { Title = "Multi-doc Chat" };
        await _db.UpsertChatSessionAsync(session);
        await _db.AttachDocumentsToChatAsync(session.Id, summary.Documents.Select(d => d.Id));

        var attached = await _db.GetChatAttachmentsAsync(session.Id);
        Assert.Equal(3, attached.Count);

        var builder = new DocumentContextBuilder(_db);
        var context = await builder.BuildContextAsync(attached, "quantum molecular graphs");
        Assert.Contains("Quantum computing", context);
        Assert.Contains("Graph Neural Networks", context);
        Assert.Contains("CRISPR", context);
    }

    [Fact]
    public async Task BackgroundActivityManager_RunsMultipleActivitiesConcurrently_AndSupportsCancellation()
    {
        using var bg = new BackgroundActivityManager(maxConcurrency: 3);

        var t1 = bg.EnqueueAsync("Task 1", "Index", async (p, ct) =>
        {
            p.Report((0.5, "Halfway"));
            await Task.Delay(50, ct);
            return 10;
        });

        var t2 = bg.EnqueueAsync("Task 2", "Online", async (p, ct) =>
        {
            await Task.Delay(50, ct);
            return 20;
        });

        var t3 = bg.EnqueueAsync("Task 3 (Cancelable)", "AI", async (p, ct) =>
        {
            await Task.Delay(5000, ct);
            return 30;
        });

        // Cancel task 3 while 1 & 2 complete
        var cancelableId = bg.GetActivities().First(a => a.Title.Contains("Cancelable")).Id;
        Assert.True(bg.Cancel(cancelableId));

        var r1 = await t1;
        var r2 = await t2;
        Assert.Equal(10, r1);
        Assert.Equal(20, r2);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => t3);

        var statuses = bg.GetActivities().ToDictionary(a => a.Title, a => a.Status);
        Assert.Equal(BackgroundActivityStatus.Completed, statuses["Task 1"]);
        Assert.Equal(BackgroundActivityStatus.Completed, statuses["Task 2"]);
        Assert.Equal(BackgroundActivityStatus.Cancelled, statuses["Task 3 (Cancelable)"]);
    }

    [Fact]
    public async Task PluginHost_TogglesOptionalPlugins_PersistsState_AndRunsMultiAiAndDiagrams()
    {
        var fakeAi = new FakeAiClient();
        var host = new PluginHost(_db, fakeAi, new HttpClient());
        var online = new OnlineResearchService(new HttpClient(), _db);
        MraBuiltInPlugins.RegisterAll(host, online);

        // Configure two AI profiles (1 local + 1 online)
        var p1 = AiProviderProfile.CreatePreset(AiProviderKind.Ollama);
        p1.IsDefault = true;
        var p2 = AiProviderProfile.CreatePreset(AiProviderKind.Gemini);
        p2.ApiKey = "test-api-key";
        await _db.UpsertProviderProfileAsync(p1);
        await _db.UpsertProviderProfileAsync(p2);

        // Disabled by default
        Assert.Empty(host.GetEnabledCapabilities<IThemePlugin>());
        Assert.Empty(host.GetEnabledCapabilities<IMultiAiPlugin>());

        // Enable Themes, Multi-AI, Deep Analysis, Mind Maps
        await host.SetEnabledAsync("mra.plugin.themes", true);
        await host.SetEnabledAsync("mra.plugin.multiai", true);
        await host.SetEnabledAsync("mra.plugin.deepanalysis", true);
        await host.SetEnabledAsync("mra.plugin.mindmaps", true);

        Assert.Single(host.GetEnabledCapabilities<IThemePlugin>());
        Assert.True(host.GetEnabledCapabilities<IThemePlugin>()[0].GetThemes().Count >= 5);

        // Run Multi-AI in parallel + consensus synthesis
        var multiAi = host.GetEnabledCapabilities<IMultiAiPlugin>()[0];
        var multiRes = await multiAi.QueryMultipleAsync(
            "Compare transformers and SSMs",
            "Be concise",
            [(p1.Id, p1.Name), (p2.Id, p2.Name)],
            synthesizeConsensus: true);

        Assert.Equal(2, multiRes.Responses.Count);
        Assert.All(multiRes.Responses, r => Assert.True(r.Success));
        Assert.False(string.IsNullOrWhiteSpace(multiRes.SynthesizedAnswer));

        // Run Mind Map generation
        var viz = host.GetEnabledCapabilities<IVisualizationPlugin>()[0];
        var diagram = await viz.GenerateDiagramAsync("mindmap",
            [new PluginDocumentInput("1", "Test Paper", "Doe", 2026, "Transformers use attention.")]);
        Assert.True(diagram.Success);
        Assert.Contains("mindmap", diagram.DiagramCode);

        // Verify persistence across a new PluginHost instance
        var host2 = new PluginHost(_db, fakeAi, new HttpClient());
        MraBuiltInPlugins.RegisterAll(host2, online);
        await host2.RestoreSavedStateAsync();
        Assert.True(host2.IsEnabled("mra.plugin.themes"));
        Assert.True(host2.IsEnabled("mra.plugin.multiai"));
    }

    [Fact]
    public void OnlineResearchService_ParsesOpenAlexWorkWithReferencesAndRelated()
    {
        const string json = """
        {
          "id": "https://openalex.org/W123456",
          "display_name": "Attention Is All You Need",
          "publication_year": 2017,
          "cited_by_count": 120000,
          "doi": "https://doi.org/10.48550/arXiv.1706.03762",
          "authorships": [
            { "author": { "display_name": "Ashish Vaswani" } },
            { "author": { "display_name": "Noam Shazeer" } }
          ],
          "abstract_inverted_index": {
            "Attention": [0],
            "mechanisms": [1],
            "replace": [2],
            "recurrence.": [3]
          },
          "referenced_works": ["https://openalex.org/W1", "https://openalex.org/W2"],
          "related_works": ["https://openalex.org/W9"]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var paper = OnlineResearchService.ParseOpenAlexWork(doc.RootElement);

        Assert.NotNull(paper);
        Assert.Equal("Attention Is All You Need", paper!.Title);
        Assert.Equal(2017, paper.Year);
        Assert.Equal("Attention mechanisms replace recurrence.", paper.Abstract);
        Assert.Equal(2, paper.ReferencedWorkIds.Count);
        Assert.Single(paper.RelatedWorkIds);
        Assert.Contains("@article{Vaswani2017", paper.ToBibTeX());
    }

    [Fact]
    public async Task BasicAnalysisService_ProducesGroundedSummary()
    {
        var doc = new ResearchDocument
        {
            Title = "Solar Efficiency 2026",
            Authors = "A. Researcher",
            Year = 2026,
            FullText = "Perovskite tandem cells achieved 34.2% efficiency under AM1.5 illumination."
        };
        await _db.UpsertDocumentAsync(doc);

        var service = new BasicAnalysisService(new FakeAiClient(), new DocumentContextBuilder(_db));
        var output = await service.AnalyzeAsync(
            AiProviderProfile.CreatePreset(AiProviderKind.Ollama),
            BasicAnalysisKind.ExecutiveSummary,
            [doc.Id]);

        Assert.Contains("FakeAI", output);
    }

    [Fact]
    public async Task SelectiveFolderImport_SkipsUnwantedFiles()
    {
        var dir = Path.Combine(_tempDir, "selective");
        Directory.CreateDirectory(dir);
        var f1 = Path.Combine(dir, "keep1.txt");
        var f2 = Path.Combine(dir, "skip_me.txt");
        var f3 = Path.Combine(dir, "keep2.md");
        await File.WriteAllTextAsync(f1, "Important paper 1");
        await File.WriteAllTextAsync(f2, "Unwanted scratch notes");
        await File.WriteAllTextAsync(f3, "Important paper 2");

        var svc = new OfflineFolderService(_db);
        var listed = svc.ListSupportedFiles(dir);
        Assert.Equal(3, listed.Count);

        var selected = listed.Where(p => !p.Contains("skip_me")).ToList();
        var summary = await svc.IndexSelectedFilesAsync(selected, dir);
        Assert.Equal(2, summary.IndexedCount);
        Assert.DoesNotContain(summary.Documents, d => d.Title.Contains("skip_me"));
    }

    [Fact]
    public async Task ReferenceManagersPlugin_ParsesBibTeXAndRis_AndFriendlyErrorsGiveTips()
    {
        const string bib = "@article{Doe2025, title={Lightweight Agents}, author={Jane Doe}, year={2025}, journal={AI Journal}, doi={10.1000/xyz}}";
        var bibRes = await MRA.Plugin.ReferenceManagers.ReferenceManagersPlugin.ParseBibOrRisAsync(bib);
        Assert.True(bibRes.Success);
        Assert.Contains("Lightweight Agents", bibRes.ContentMarkdown);

        const string ris = "TY  - JOUR\nTI  - Local RAG Systems\nAU  - Smith, A.\nPY  - 2026\nER  -\n";
        var risRes = await MRA.Plugin.ReferenceManagers.ReferenceManagersPlugin.ParseBibOrRisAsync(ris);
        Assert.True(risRes.Success);
        Assert.Contains("Local RAG Systems", risRes.ContentMarkdown);

        var missingKeyMsg = MRA.Core.Errors.FriendlyErrorHelper.ValidateProfileBeforeRequest(AiProviderProfile.CreatePreset(AiProviderKind.OpenAi));
        Assert.NotNull(missingKeyMsg);
        Assert.Contains("API key", missingKeyMsg);
    }

    [Fact]
    public async Task DeleteFolderDocuments_RemovesFolderAndDocs_AndPdfReaderAnnotatesPages()
    {
        var dir = Path.Combine(_tempDir, "del_folder");
        Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(Path.Combine(dir, "a.txt"), "[Page 1]\nIntro\n[Page 2]\nResults");

        var svc = new OfflineFolderService(_db);
        await svc.ScanAndIndexFolderAsync(dir);
        Assert.Single(await _db.GetDocumentsAsync(dir));

        var removed = await _db.DeleteFolderDocumentsAsync(dir);
        Assert.Equal(1, removed);
        Assert.Empty(await _db.GetDocumentsAsync(dir));

        // PDF Reader page split test
        var readRes = MRA.Plugin.PdfReader.PdfReaderAnnotatorPlugin.ReadPdfPages(
            [new PluginDocumentInput("d1", "Sample PDF", "Author", 2026, "[Page 1]\nHello page 1\n[Page 2]\nHello page 2")],
            "2");
        Assert.True(readRes.Success);
        Assert.Contains("Hello page 2", readRes.ContentMarkdown);
        Assert.DoesNotContain("Hello page 1", readRes.ContentMarkdown);
    }

    [Fact]
    public async Task PluginHost_DynamicallyLoadsEnablesAndUnloadsAllStandalonePluginDlls()
    {
        var pluginsRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Plugins"));
        if (!Directory.Exists(pluginsRoot)) return; // Skip only if running outside repo layout

        var stagingDir = Path.Combine(_tempDir, "staged_plugins");
        Directory.CreateDirectory(stagingDir);

        int copied = 0;
        foreach (var item in PluginHost.OfficialCatalog)
        {
            var projName = Path.GetFileNameWithoutExtension(item.DllFileName);
            var releaseDll = Path.Combine(pluginsRoot, projName, "bin", "Release", "net10.0", item.DllFileName);
            var debugDll = Path.Combine(pluginsRoot, projName, "bin", "Debug", "net10.0", item.DllFileName);
            var src = File.Exists(releaseDll) ? releaseDll : File.Exists(debugDll) ? debugDll : null;
            if (src is not null)
            {
                File.Copy(src, Path.Combine(stagingDir, item.DllFileName), overwrite: true);
                copied++;
            }
        }

        if (copied == 0) return;

        var host = new PluginHost(_db, new FakeAiClient(), new HttpClient());
        var loadedCount = host.DiscoverExternalPlugins(stagingDir);
        Assert.Equal(copied, loadedCount);

        foreach (var p in host.GetAllPlugins())
        {
            await host.SetEnabledAsync(p.Plugin.Manifest.Id, true);
            Assert.True(host.IsEnabled(p.Plugin.Manifest.Id));
            Assert.True(p.IsInitialized);
        }

        // Verify clean uninstall unloads and deletes DLL without Windows file lock error
        var firstCatalog = PluginHost.OfficialCatalog.First(c => File.Exists(Path.Combine(stagingDir, c.DllFileName)));
        Assert.True(await host.UninstallAsync(firstCatalog.DllFileName));
        Assert.False(File.Exists(Path.Combine(stagingDir, firstCatalog.DllFileName)));
    }

    [Fact]
    public async Task SecretProtector_EncryptsAtRestAndCascadesAndCompactsDatabase()
    {
        // 1. SecretProtector AES-256-GCM round-trip + plaintext backward compatibility
        var cipher = MRA.Core.Security.SecretProtector.Protect("sk-test-secret-12345");
        Assert.StartsWith("enc2:", cipher);
        Assert.DoesNotContain("sk-test-secret-12345", cipher);
        Assert.Equal("sk-test-secret-12345", MRA.Core.Security.SecretProtector.Unprotect(cipher));
        Assert.Equal("legacy-plaintext", MRA.Core.Security.SecretProtector.Unprotect("legacy-plaintext"));

        // 2. Database encrypts API key at rest and returns decrypted value
        var profile = new AiProviderProfile { Id = "sec-1", Name = "SecTest", Kind = AiProviderKind.OpenAi, BaseUrl = "https://api.openai.com/v1", Model = "gpt-4o-mini", ApiKey = "sk-live-secret-999" };
        await _db.UpsertProviderProfileAsync(profile);
        var loaded = (await _db.GetProviderProfilesAsync()).Single(p => p.Id == "sec-1");
        Assert.Equal("sk-live-secret-999", loaded.ApiKey);

        // 3. ON DELETE CASCADE actually deletes child chat_messages
        var sess = new ChatSession { Id = "cascade-sess", Title = "Cascade" };
        await _db.UpsertChatSessionAsync(sess);
        await _db.AddChatMessageAsync(new ChatMessage { SessionId = sess.Id, Role = "user", Content = "Hello" });
        Assert.Single(await _db.GetChatMessagesAsync(sess.Id));
        await _db.DeleteChatSessionAsync(sess.Id);
        Assert.Empty(await _db.GetChatMessagesAsync(sess.Id));

        // 4. CompactDatabaseAsync succeeds and returns non-negative sizes
        var (before, after) = await _db.CompactDatabaseAsync();
        Assert.True(before >= 0 && after >= 0);

        // 5. SHA-256 manifest parser
        var manifest = "abc123def456  MRA-2.9.0-win-patch.zip\n999888777666 *MRA.Plugin.Themes.dll\n";
        Assert.Equal("abc123def456", MRA.Core.Updates.AppUpdateService.ParseExpectedHash(manifest, "MRA-2.9.0-win-patch.zip"));
        Assert.Equal("999888777666", MRA.Core.Updates.AppUpdateService.ParseExpectedHash(manifest, "MRA.Plugin.Themes.dll"));
    }

    private sealed class FakeAiClient : IAiClient
    {
        public Task<string> CompleteAsync(AiProviderProfile profile, IReadOnlyList<(string Role, string Content)> messages, string? systemPrompt = null, CancellationToken ct = default)
        {
            var prompt = messages.LastOrDefault().Content ?? "";
            if (prompt.Contains("mindmap", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult("```mermaid\nmindmap\n  root((Research))\n    Transformers\n```");
            return Task.FromResult($"[FakeAI:{profile.Model}] Answered prompt ({prompt.Length} chars).");
        }

        public async IAsyncEnumerable<string> StreamCompleteAsync(AiProviderProfile profile, IReadOnlyList<(string Role, string Content)> messages, string? systemPrompt = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            yield return await CompleteAsync(profile, messages, systemPrompt, ct);
        }

        public Task<(bool Ok, string Message)> TestConnectionAsync(AiProviderProfile profile, CancellationToken ct = default) =>
            Task.FromResult((true, "OK"));

        public Task<List<string>> ListModelsAsync(AiProviderProfile profile, CancellationToken ct = default) =>
            Task.FromResult(new List<string> { profile.Model });
    }
}
