using System.Collections.ObjectModel;
using Microsoft.Maui.Controls.Shapes;
using MRA.App.Services;
using MRA.App.Views;
using MRA.Core.Background;
using MRA.Core.Documents;
using MRA.Core.Models;
using MRA.Core.Online;
using MRA.Core.Storage;

namespace MRA.App.Pages;

/// <summary>
/// Unified Documents hub: Offline Folder scanner/attacher + Online Paper, References, Citations & Related Material search.
/// </summary>
public sealed class DocumentsPage : ContentPage
{
    private readonly MraDatabase _db;
    private readonly OfflineFolderService _folderService;
    private readonly OnlineResearchService _onlineService;
    private readonly IBackgroundActivityManager _bg;
    private readonly AppStateService _state;
    private readonly LocalizationService _loc;

    private readonly ObservableCollection<ResearchDocument> _offlineDocs = [];
    private readonly ObservableCollection<OnlinePaperResult> _onlineResults = [];
    private readonly HashSet<string> _selectedOfflineIds = [];

    private readonly Button _offlineTabBtn = new();
    private readonly Button _onlineTabBtn = new();
    private readonly VerticalStackLayout _offlinePanel = new() { Spacing = 8 };
    private readonly VerticalStackLayout _onlinePanel = new() { Spacing = 8 };

    private readonly Entry _folderEntry = new();
    private readonly Button _scanBtn = new();
    private readonly Button _attachSelectedBtn = new();
    private readonly Button _attachAllBtn = new();
    private readonly Entry _searchEntry = new();
    private readonly Button _searchBtn = new();
    private readonly Label _statusLabel = new() { FontSize = 12 };

    public DocumentsPage(
        MraDatabase db,
        OfflineFolderService folderService,
        OnlineResearchService onlineService,
        IBackgroundActivityManager bg,
        AppStateService state,
        LocalizationService loc)
    {
        _db = db;
        _folderService = folderService;
        _onlineService = onlineService;
        _bg = bg;
        _state = state;
        _loc = loc;

        _statusLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");

        _offlineTabBtn.Clicked += (_, _) => SwitchTab(offline: true);
        _onlineTabBtn.Clicked += (_, _) => SwitchTab(offline: false);

        // Offline Panel
        _scanBtn.Clicked += async (_, _) => await ScanFolderAsync();
        _attachSelectedBtn.Clicked += async (_, _) => await AttachSelectedOfflineAsync();
        _attachAllBtn.Clicked += async (_, _) => await AttachAllOfflineAsync();

        var folderBar = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8
        };
        folderBar.Add(_folderEntry, 0, 0);
        folderBar.Add(_scanBtn, 1, 0);

        var offlineActions = new HorizontalStackLayout { Spacing = 8, Children = { _attachSelectedBtn, _attachAllBtn } };

        var offlineList = new CollectionView
        {
            ItemsSource = _offlineDocs,
            HeightRequest = 420,
            ItemTemplate = new DataTemplate(() =>
            {
                var card = new Border { StrokeShape = new RoundRectangle { CornerRadius = 10 }, StrokeThickness = 1, Padding = new Thickness(10), Margin = new Thickness(0, 4) };
                card.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceColor");
                card.SetDynamicResource(Border.StrokeProperty, "BorderColor");

                var check = new CheckBox();
                check.CheckedChanged += (s, e) =>
                {
                    if ((s as CheckBox)?.BindingContext is ResearchDocument d)
                    {
                        if (e.Value) _selectedOfflineIds.Add(d.Id);
                        else _selectedOfflineIds.Remove(d.Id);
                    }
                };

                var title = new Label { FontAttributes = FontAttributes.Bold, FontSize = 14 };
                title.SetBinding(Label.TextProperty, nameof(ResearchDocument.Title));
                var meta = new Label { FontSize = 11 };
                meta.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");
                meta.SetBinding(Label.TextProperty, nameof(ResearchDocument.FileType));

                var row = new Grid
                {
                    ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
                    ColumnSpacing = 8
                };
                row.Add(check, 0, 0);
                row.Add(new VerticalStackLayout { Children = { title, meta } }, 1, 0);
                card.Content = row;
                return card;
            })
        };

        _offlinePanel.Children.Add(folderBar);
        _offlinePanel.Children.Add(offlineActions);
        _offlinePanel.Children.Add(offlineList);

        // Online Panel
        _searchBtn.Clicked += async (_, _) => await SearchOnlineAsync();
        _searchEntry.Completed += async (_, _) => await SearchOnlineAsync();

        var searchBar = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8
        };
        searchBar.Add(_searchEntry, 0, 0);
        searchBar.Add(_searchBtn, 1, 0);

        var onlineList = new CollectionView
        {
            ItemsSource = _onlineResults,
            HeightRequest = 440,
            ItemTemplate = new DataTemplate(() =>
            {
                var card = new Border { StrokeShape = new RoundRectangle { CornerRadius = 10 }, StrokeThickness = 1, Padding = new Thickness(12), Margin = new Thickness(0, 4) };
                card.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceColor");
                card.SetDynamicResource(Border.StrokeProperty, "BorderColor");

                var title = new Label { FontAttributes = FontAttributes.Bold, FontSize = 14 };
                title.SetBinding(Label.TextProperty, nameof(OnlinePaperResult.Title));

                var authors = new Label { FontSize = 12 };
                authors.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");
                authors.SetBinding(Label.TextProperty, nameof(OnlinePaperResult.AuthorsDisplay));

                var saveBtn = MakeSmallActionBtn("Docs_DownloadAttach", async p => await SaveAndAttachOnlineAsync(p));
                var refsBtn = MakeSmallActionBtn("Docs_References", async p => await LoadRelatedListAsync(p, "refs"));
                var citesBtn = MakeSmallActionBtn("Docs_CitedBy", async p => await LoadRelatedListAsync(p, "cites"));
                var relBtn = MakeSmallActionBtn("Docs_Related", async p => await LoadRelatedListAsync(p, "related"));
                var bibBtn = MakeSmallActionBtn("Docs_CopyBibTeX", async p =>
                {
                    await Clipboard.Default.SetTextAsync(p.ToBibTeX());
                    _statusLabel.Text = "BibTeX copied to clipboard.";
                });

                var actions = new FlexLayout
                {
                    Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap,
                    Children = { saveBtn, refsBtn, citesBtn, relBtn, bibBtn }
                };

                card.Content = new VerticalStackLayout { Spacing = 6, Children = { title, authors, actions } };
                return card;
            })
        };

        _onlinePanel.Children.Add(searchBar);
        _onlinePanel.Children.Add(onlineList);

        var tabHeader = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)],
            ColumnSpacing = 8
        };
        tabHeader.Add(_offlineTabBtn, 0, 0);
        tabHeader.Add(_onlineTabBtn, 1, 0);

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(12),
                Spacing = 10,
                Children =
                {
                    tabHeader,
                    new BackgroundActivityBanner(_bg, _loc),
                    _statusLabel,
                    _offlinePanel,
                    _onlinePanel
                }
            }
        };

        SwitchTab(offline: true);
        _loc.PropertyChanged += (_, _) => MainThread.BeginInvokeOnMainThread(ApplyLocalization);
        ApplyLocalization();
    }

    private Button MakeSmallActionBtn(string locKey, Func<OnlinePaperResult, Task> handler)
    {
        var btn = new Button
        {
            Text = _loc[locKey],
            FontSize = 11,
            Padding = new Thickness(8, 4),
            Margin = new Thickness(0, 0, 6, 4),
            CornerRadius = 8
        };
        btn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        btn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        btn.Clicked += async (s, _) =>
        {
            if ((s as Button)?.BindingContext is OnlinePaperResult p)
                await handler(p);
        };
        return btn;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await ReloadOfflineDocsAsync();
    }

    private void SwitchTab(bool offline)
    {
        _offlinePanel.IsVisible = offline;
        _onlinePanel.IsVisible = !offline;
    }

    private void ApplyLocalization()
    {
        FlowDirection = _loc.FlowDirection;
        Title = _loc["Nav_Documents"];
        _offlineTabBtn.Text = _loc["Docs_OfflineTab"];
        _onlineTabBtn.Text = _loc["Docs_OnlineTab"];
        _folderEntry.Placeholder = _loc["Docs_FolderPlaceholder"];
        _scanBtn.Text = _loc["Docs_ScanFolder"];
        _attachSelectedBtn.Text = _loc["Docs_AddSelectedToChat"];
        _attachAllBtn.Text = _loc["Docs_AttachAll"];
        _searchEntry.Placeholder = _loc["Docs_SearchPlaceholder"];
        _searchBtn.Text = _loc["Docs_Search"];
    }

    private async Task ReloadOfflineDocsAsync()
    {
        var docs = await _db.GetDocumentsAsync();
        _offlineDocs.Clear();
        foreach (var d in docs) _offlineDocs.Add(d);
    }

    private async Task ScanFolderAsync()
    {
        var path = _folderEntry.Text?.Trim();
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            var summary = await _bg.EnqueueAsync(
                $"Scan folder: {System.IO.Path.GetFileName(path)}",
                "Indexing",
                (progress, ct) => _folderService.ScanAndIndexFolderAsync(path, true, progress, ct));

            _statusLabel.Text = $"Indexed {summary.IndexedCount} files ({summary.SkippedUnchanged} unchanged).";
            await ReloadOfflineDocsAsync();
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], ex.Message, _loc["Common_Close"]);
        }
    }

    private async Task AttachSelectedOfflineAsync()
    {
        if (_selectedOfflineIds.Count == 0) return;
        await _state.AttachDocumentsAsync(_selectedOfflineIds);
        _statusLabel.Text = $"Attached {_selectedOfflineIds.Count} document(s) to chat.";
    }

    private async Task AttachAllOfflineAsync()
    {
        if (_offlineDocs.Count == 0) return;
        await _state.AttachDocumentsAsync(_offlineDocs.Select(d => d.Id));
        _statusLabel.Text = $"Attached all {_offlineDocs.Count} document(s) to chat.";
    }

    private async Task SearchOnlineAsync()
    {
        var q = _searchEntry.Text?.Trim();
        if (string.IsNullOrWhiteSpace(q)) return;

        try
        {
            var hits = await _bg.EnqueueAsync(
                $"Online search: {q}",
                "Online",
                async (progress, ct) =>
                {
                    progress.Report((0.4, "Querying OpenAlex, arXiv & CrossRef..."));
                    return await _onlineService.SearchAsync(q, new OnlineSearchOptions { Limit = 15 }, ct);
                });

            _onlineResults.Clear();
            foreach (var h in hits) _onlineResults.Add(h);
            _statusLabel.Text = $"Found {hits.Count} online documents.";
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], ex.Message, _loc["Common_Close"]);
        }
    }

    private async Task LoadRelatedListAsync(OnlinePaperResult paper, string mode)
    {
        try
        {
            var label = mode switch { "refs" => "References", "cites" => "Citations", _ => "Related Papers" };
            var list = await _bg.EnqueueAsync(
                $"{label}: {paper.Title}",
                "Online",
                (progress, ct) => mode switch
                {
                    "refs" => _onlineService.GetReferencesAsync(paper, 15, ct),
                    "cites" => _onlineService.GetCitationsAsync(paper, 15, ct),
                    _ => _onlineService.GetRelatedPapersAsync(paper, 15, ct)
                });

            _onlineResults.Clear();
            foreach (var item in list) _onlineResults.Add(item);
            _statusLabel.Text = $"{label} for '{paper.Title}': {list.Count} items.";
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], ex.Message, _loc["Common_Close"]);
        }
    }

    private async Task SaveAndAttachOnlineAsync(OnlinePaperResult paper)
    {
        try
        {
            var downloadDir = System.IO.Path.Combine(FileSystem.AppDataDirectory, "downloads");
            var doc = await _bg.EnqueueAsync(
                $"Save: {paper.Title}",
                "Download",
                (progress, ct) => _onlineService.ImportToLibraryAsync(paper, downloadDir, progress, ct));

            await _state.AttachDocumentsAsync([doc.Id]);
            await ReloadOfflineDocsAsync();
            _statusLabel.Text = $"Saved & attached '{doc.Title}' to chat.";
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], ex.Message, _loc["Common_Close"]);
        }
    }
}
