using System.Collections.ObjectModel;
using Microsoft.Maui.Controls.Shapes;
using MRA.App.Services;
using MRA.App.Views;
using MRA.Core.Background;
using MRA.Core.Documents;
using MRA.Core.Errors;
using MRA.Core.Models;
using MRA.Core.Online;
using MRA.Core.Storage;

namespace MRA.App.Pages;

public sealed class SelectableFileItem
{
    public string FullPath { get; init; } = string.Empty;
    public string FileName => System.IO.Path.GetFileName(FullPath);
    public string Extension => System.IO.Path.GetExtension(FullPath).TrimStart('.').ToUpperInvariant();
    public bool IsSelected { get; set; } = true;
}

/// <summary>
/// Virtualized Documents hub: selective multi-file folder import, native multi-file picker,
/// and paginated online scholarly search with filters (source, sort, year range, OA, load more).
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
    private readonly ObservableCollection<SelectableFileItem> _previewFiles = [];
    private readonly ObservableCollection<OnlinePaperResult> _onlineResults = [];
    private readonly HashSet<string> _selectedOfflineIds = [];

    private readonly Button _offlineTabBtn = new();
    private readonly Button _onlineTabBtn = new();
    private readonly Grid _offlinePanel = new() { RowSpacing = 8 };
    private readonly Grid _onlinePanel = new() { RowSpacing = 8 };

    // Offline controls
    private readonly Entry _folderEntry = new();
    private readonly Button _previewFolderBtn = new() { Text = "Preview Folder", FontSize = 12, Padding = new Thickness(10, 6) };
    private readonly Button _pickFilesBtn = new() { Text = "Pick Files...", FontSize = 12, Padding = new Thickness(10, 6) };
    private readonly Button _importSelectedFilesBtn = new() { Text = "Import Selected Files", FontSize = 12, Padding = new Thickness(10, 6), IsVisible = false };
    private readonly Button _attachSelectedBtn = new() { FontSize = 12, Padding = new Thickness(10, 6) };
    private readonly Button _attachAllBtn = new() { FontSize = 12, Padding = new Thickness(10, 6) };
    private readonly CollectionView _previewList;
    private readonly CollectionView _offlineList;

    // Online controls + filters + pagination
    private readonly Entry _searchEntry = new();
    private readonly Button _searchBtn = new();
    private readonly Picker _sourcePicker = new() { Title = "Source" };
    private readonly Picker _sortPicker = new() { Title = "Sort" };
    private readonly Entry _fromYearEntry = new() { Placeholder = "From Yr", Keyboard = Keyboard.Numeric, WidthRequest = 78 };
    private readonly Entry _toYearEntry = new() { Placeholder = "To Yr", Keyboard = Keyboard.Numeric, WidthRequest = 78 };
    private readonly CheckBox _oaCheck = new();
    private readonly Button _loadMoreBtn = new() { Text = "Load More Papers", IsVisible = false, FontSize = 12, Padding = new Thickness(12, 8) };
    private readonly Label _statusLabel = new() { FontSize = 12 };

    private int _currentPage = 1;
    private long _estimatedTotal;
    private string _lastQuery = string.Empty;
    private bool _offlineLoadedOnce;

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

        // ── Offline Panel (Virtualized Grid — NO outer ScrollView!) ───────────
        _previewFolderBtn.Clicked += async (_, _) => await PreviewFolderAsync();
        _pickFilesBtn.Clicked += async (_, _) => await PickMultipleFilesAsync();
        _importSelectedFilesBtn.Clicked += async (_, _) => await ImportSelectedPreviewFilesAsync();
        _attachSelectedBtn.Clicked += async (_, _) => await AttachSelectedOfflineAsync();
        _attachAllBtn.Clicked += async (_, _) => await AttachAllOfflineAsync();

        var folderBar = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 6
        };
        folderBar.Add(_folderEntry, 0, 0);
        folderBar.Add(_previewFolderBtn, 1, 0);
        folderBar.Add(_pickFilesBtn, 2, 0);

        var offlineActions = new HorizontalStackLayout
        {
            Spacing = 6,
            Children = { _importSelectedFilesBtn, _attachSelectedBtn, _attachAllBtn }
        };

        _previewList = new CollectionView
        {
            ItemsSource = _previewFiles,
            IsVisible = false,
            MaximumHeightRequest = 180,
            ItemTemplate = new DataTemplate(() =>
            {
                var check = new CheckBox { IsChecked = true };
                check.CheckedChanged += (s, e) =>
                {
                    if ((s as CheckBox)?.BindingContext is SelectableFileItem f)
                        f.IsSelected = e.Value;
                };
                var lbl = new Label { FontSize = 12, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
                lbl.SetBinding(Label.TextProperty, nameof(SelectableFileItem.FileName));
                var row = new Grid
                {
                    ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
                    ColumnSpacing = 6,
                    Padding = new Thickness(4, 2)
                };
                row.Add(check, 0, 0);
                row.Add(lbl, 1, 0);
                return row;
            })
        };

        _offlineList = new CollectionView
        {
            ItemsSource = _offlineDocs,
            EmptyView = new Label { Text = _loc["Docs_EmptyOffline"], FontSize = 13, Margin = new Thickness(16), HorizontalTextAlignment = TextAlignment.Center },
            ItemTemplate = new DataTemplate(() =>
            {
                var card = new Border { StrokeShape = new RoundRectangle { CornerRadius = 10 }, StrokeThickness = 1, Padding = new Thickness(10), Margin = new Thickness(0, 3) };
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

                var title = new Label { FontAttributes = FontAttributes.Bold, FontSize = 13, LineBreakMode = LineBreakMode.TailTruncation };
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

        _offlinePanel.RowDefinitions =
        [
            new RowDefinition(GridLength.Auto),
            new RowDefinition(GridLength.Auto),
            new RowDefinition(GridLength.Auto),
            new RowDefinition(GridLength.Star)
        ];
        _offlinePanel.Add(folderBar, 0, 0);
        _offlinePanel.Add(offlineActions, 0, 1);
        _offlinePanel.Add(_previewList, 0, 2);
        _offlinePanel.Add(_offlineList, 0, 3);

        // ── Online Panel (Virtualized Grid + Filters + Pagination) ────────────
        _sourcePicker.ItemsSource = new List<string> { "All", "OpenAlex", "arXiv", "CrossRef" };
        _sourcePicker.SelectedIndex = 0;
        _sortPicker.ItemsSource = new List<string> { "Relevance", "Citations", "Newest", "Oldest" };
        _sortPicker.SelectedIndex = 0;

        _searchBtn.Clicked += async (_, _) => await SearchOnlineAsync(reset: true);
        _searchEntry.Completed += async (_, _) => await SearchOnlineAsync(reset: true);
        _loadMoreBtn.Clicked += async (_, _) => await SearchOnlineAsync(reset: false);

        var searchBar = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8
        };
        searchBar.Add(_searchEntry, 0, 0);
        searchBar.Add(_searchBtn, 1, 0);

        var oaRow = new HorizontalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children = { _oaCheck, new Label { Text = "OA PDF", FontSize = 12, VerticalOptions = LayoutOptions.Center } }
        };

        var filtersBar = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = new HorizontalStackLayout
            {
                Spacing = 8,
                Children = { _sourcePicker, _sortPicker, _fromYearEntry, _toYearEntry, oaRow }
            }
        };

        var onlineList = new CollectionView
        {
            ItemsSource = _onlineResults,
            EmptyView = new Label { Text = _loc["Docs_EmptyOnline"], FontSize = 13, Margin = new Thickness(16), HorizontalTextAlignment = TextAlignment.Center },
            ItemTemplate = new DataTemplate(() =>
            {
                var card = new Border { StrokeShape = new RoundRectangle { CornerRadius = 10 }, StrokeThickness = 1, Padding = new Thickness(10), Margin = new Thickness(0, 3) };
                card.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceColor");
                card.SetDynamicResource(Border.StrokeProperty, "BorderColor");

                var title = new Label { FontAttributes = FontAttributes.Bold, FontSize = 13, LineBreakMode = LineBreakMode.WordWrap };
                title.SetBinding(Label.TextProperty, nameof(OnlinePaperResult.Title));

                var authors = new Label { FontSize = 11 };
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

                card.Content = new VerticalStackLayout { Spacing = 5, Children = { title, authors, actions } };
                return card;
            })
        };

        _onlinePanel.RowDefinitions =
        [
            new RowDefinition(GridLength.Auto),
            new RowDefinition(GridLength.Auto),
            new RowDefinition(GridLength.Star),
            new RowDefinition(GridLength.Auto)
        ];
        _onlinePanel.Add(searchBar, 0, 0);
        _onlinePanel.Add(filtersBar, 0, 1);
        _onlinePanel.Add(onlineList, 0, 2);
        _onlinePanel.Add(_loadMoreBtn, 0, 3);

        var tabHeader = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)],
            ColumnSpacing = 8
        };
        tabHeader.Add(_offlineTabBtn, 0, 0);
        tabHeader.Add(_onlineTabBtn, 1, 0);

        var root = new Grid
        {
            Padding = new Thickness(12),
            RowSpacing = 8,
            RowDefinitions =
            [
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star)
            ]
        };
        root.Add(tabHeader, 0, 0);
        root.Add(new BackgroundActivityBanner(_bg, _loc), 0, 1);
        root.Add(_statusLabel, 0, 2);
        root.Add(_offlinePanel, 0, 3);
        root.Add(_onlinePanel, 0, 3);

        Content = root;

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
        if (!_offlineLoadedOnce)
        {
            _offlineLoadedOnce = true;
            await ReloadOfflineDocsAsync();
        }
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
        _attachSelectedBtn.Text = _loc["Docs_AddSelectedToChat"];
        _attachAllBtn.Text = _loc["Docs_AttachAll"];
        _searchEntry.Placeholder = _loc["Docs_SearchPlaceholder"];
        _searchBtn.Text = _loc["Docs_Search"];
    }

    private async Task ReloadOfflineDocsAsync()
    {
        var docs = await Task.Run(() => _db.GetDocumentsAsync());
        _offlineDocs.Clear();
        foreach (var d in docs) _offlineDocs.Add(d);
    }

    private async Task PreviewFolderAsync()
    {
        var path = _folderEntry.Text?.Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            _statusLabel.Text = "Enter a folder path first, or click 'Pick Files...' to select files directly.";
            return;
        }

        try
        {
            var files = await Task.Run(() => _folderService.ListSupportedFiles(path, recursive: true));
            _previewFiles.Clear();
            foreach (var f in files)
                _previewFiles.Add(new SelectableFileItem { FullPath = f, IsSelected = true });

            if (_previewFiles.Count == 0)
            {
                _previewList.IsVisible = false;
                _importSelectedFilesBtn.IsVisible = false;
                _statusLabel.Text = "No supported documents (.pdf, .docx, .txt, .md, .html, .csv) found in that folder.";
                return;
            }

            _previewList.IsVisible = true;
            _importSelectedFilesBtn.IsVisible = true;
            _statusLabel.Text = $"Found {_previewFiles.Count} file(s). Uncheck any unwanted files, then click 'Import Selected Files'.";
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], FriendlyErrorHelper.FormatFileError(ex, path), _loc["Common_Close"]);
        }
    }

    private async Task ImportSelectedPreviewFilesAsync()
    {
        var selected = _previewFiles.Where(f => f.IsSelected).Select(f => f.FullPath).ToList();
        if (selected.Count == 0)
        {
            _statusLabel.Text = "No files selected to import.";
            return;
        }

        try
        {
            var folderRoot = _folderEntry.Text?.Trim();
            var summary = await _bg.EnqueueAsync(
                $"Import {selected.Count} selected file(s)",
                "Indexing",
                (progress, ct) => _folderService.IndexSelectedFilesAsync(selected, folderRoot, progress, ct));

            _previewList.IsVisible = false;
            _importSelectedFilesBtn.IsVisible = false;
            _statusLabel.Text = $"Imported {summary.IndexedCount} file(s) ({summary.SkippedUnchanged} unchanged, {summary.FailedCount} failed).";
            await ReloadOfflineDocsAsync();
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], FriendlyErrorHelper.FormatFileError(ex), _loc["Common_Close"]);
        }
    }

    private async Task PickMultipleFilesAsync()
    {
        try
        {
            var picked = await FilePicker.Default.PickMultipleAsync(new PickOptions
            {
                PickerTitle = "Select research documents (PDF, DOCX, TXT, MD, HTML, CSV)"
            });

            var paths = picked?.Select(f => f.FullPath).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
            if (paths is null || paths.Count == 0) return;

            var summary = await _bg.EnqueueAsync(
                $"Import {paths.Count} picked file(s)",
                "Indexing",
                (progress, ct) => _folderService.IndexSelectedFilesAsync(paths, null, progress, ct));

            _statusLabel.Text = $"Imported {summary.IndexedCount} file(s) ({summary.SkippedUnchanged} unchanged).";
            await ReloadOfflineDocsAsync();
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], FriendlyErrorHelper.FormatFileError(ex), _loc["Common_Close"]);
        }
    }

    private async Task AttachSelectedOfflineAsync()
    {
        if (_selectedOfflineIds.Count == 0)
        {
            _statusLabel.Text = "Select one or more documents using the checkboxes first.";
            return;
        }
        await _state.AttachDocumentsAsync(_selectedOfflineIds);
        _statusLabel.Text = $"Attached {_selectedOfflineIds.Count} document(s) to chat.";
    }

    private async Task AttachAllOfflineAsync()
    {
        if (_offlineDocs.Count == 0)
        {
            _statusLabel.Text = "No indexed documents available yet.";
            return;
        }
        await _state.AttachDocumentsAsync(_offlineDocs.Select(d => d.Id));
        _statusLabel.Text = $"Attached all {_offlineDocs.Count} document(s) to chat.";
    }

    private async Task SearchOnlineAsync(bool reset)
    {
        var q = _searchEntry.Text?.Trim();
        if (string.IsNullOrWhiteSpace(q))
        {
            _statusLabel.Text = "Enter keywords, a paper title, author, or DOI to search.";
            return;
        }

        if (reset)
        {
            _currentPage = 1;
            _lastQuery = q;
            _onlineResults.Clear();
        }
        else
        {
            _currentPage++;
            q = _lastQuery;
        }

        var opts = new OnlineSearchOptions
        {
            Source = _sourcePicker.SelectedItem?.ToString() ?? "All",
            SortBy = _sortPicker.SelectedItem?.ToString() ?? "Relevance",
            FromYear = int.TryParse(_fromYearEntry.Text, out var fy) ? fy : null,
            ToYear = int.TryParse(_toYearEntry.Text, out var ty) ? ty : null,
            OpenAccessOnly = _oaCheck.IsChecked,
            Page = _currentPage,
            PageSize = 50
        };

        try
        {
            var pageRes = await _bg.EnqueueAsync(
                $"Online search (p.{_currentPage}): {q}",
                "Online",
                async (progress, ct) =>
                {
                    progress.Report((0.4, $"Querying {opts.Source} (page {_currentPage})..."));
                    return await _onlineService.SearchPagedAsync(q, opts, ct);
                });

            _estimatedTotal = pageRes.EstimatedTotalCount;
            foreach (var h in pageRes.Items) _onlineResults.Add(h);
            _loadMoreBtn.IsVisible = pageRes.HasMore && pageRes.Items.Count > 0;

            _statusLabel.Text = _onlineResults.Count == 0
                ? "No matching papers found. Try broader keywords, relax year/OA filters, or switch Source to 'All'."
                : $"Showing {_onlineResults.Count:N0} of ~{_estimatedTotal:N0} papers (Page {_currentPage}).";
        }
        catch (Exception ex)
        {
            _statusLabel.Text = FriendlyErrorHelper.FormatNetworkOrSearchError(ex);
            await DisplayAlertAsync(_loc["Common_Error"], FriendlyErrorHelper.FormatNetworkOrSearchError(ex), _loc["Common_Close"]);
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
                    "refs" => _onlineService.GetReferencesAsync(paper, 25, ct),
                    "cites" => _onlineService.GetCitationsAsync(paper, 25, ct),
                    _ => _onlineService.GetRelatedPapersAsync(paper, 25, ct)
                });

            _onlineResults.Clear();
            _loadMoreBtn.IsVisible = false;
            foreach (var item in list) _onlineResults.Add(item);
            _statusLabel.Text = list.Count == 0
                ? $"No {label.ToLowerInvariant()} metadata available for '{paper.Title}'."
                : $"{label} for '{paper.Title}': {list.Count} items.";
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], FriendlyErrorHelper.FormatNetworkOrSearchError(ex), _loc["Common_Close"]);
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

            await _state.AttachDocumentsAsync((string[])[doc.Id]);
            await ReloadOfflineDocsAsync();
            _statusLabel.Text = $"Saved & attached '{doc.Title}' to chat.";
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], FriendlyErrorHelper.FormatNetworkOrSearchError(ex), _loc["Common_Close"]);
        }
    }
}
