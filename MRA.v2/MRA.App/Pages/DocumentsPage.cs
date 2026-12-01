using System.Text.Json;
using Microsoft.Maui.Controls.Shapes;
using MRA.App.Services;
using MRA.App.Views;
using MRA.Core.Background;
using MRA.Core.Documents;
using MRA.Core.Errors;
using MRA.Core.Models;
using MRA.Core.Online;
using MRA.Core.Plugins;
using MRA.Core.Storage;
using MRA.PluginAbstractions;

namespace MRA.App.Pages;

public sealed class SelectableFileItem
{
    public string FullPath { get; init; } = string.Empty;
    public string FileName => System.IO.Path.GetFileName(FullPath);
    public bool IsSelected { get; set; } = true;
}

public sealed class OfflineDocRow
{
    public required ResearchDocument Doc { get; init; }
    public string Title => Doc.Title;
    public string Subtitle
    {
        get
        {
            var stats = string.IsNullOrWhiteSpace(Doc.Abstract) ? "" : $" · {Doc.Abstract.Split('\n')[0]}";
            var filePart = string.IsNullOrWhiteSpace(Doc.FilePath)
                ? Doc.FileType
                : $"{Doc.FileType} · {System.IO.Path.GetFileName(Doc.FilePath)}";
            return (filePart + stats).Trim();
        }
    }
    public bool IsSelected { get; set; }
}

public sealed class OnlinePaperRow
{
    public required OnlinePaperResult Paper { get; init; }
    public bool ShowWebPreview { get; init; }
    public string Title => Paper.Title;
    public string Authors => Paper.AuthorsDisplay;
    public string MetaLine
    {
        get
        {
            var yr = Paper.Year?.ToString() ?? "n.d.";
            var pdf = !string.IsNullOrWhiteSpace(OnlineResearchService.ResolveBestPdfUrl(Paper)) ? " · PDF" : "";
            return $"{Paper.Source} · {yr} · {Paper.CitationCount:N0} citations{pdf}";
        }
    }
}

/// <summary>
/// Fast, virtualized Documents hub:
/// - Atomic ItemsSource updates and flat HorizontalStackLayout cards (zero WinUI FlexLayout lag)
/// - Selective multi-file folder import + Delete individual files or entire imported folders
/// - Paginated Online Search (20/source) + Filters + Back-to-Search for References/Cited By/Related
/// </summary>
public sealed class DocumentsPage : ContentPage
{
    private readonly MraDatabase _db;
    private readonly OfflineFolderService _folderService;
    private readonly FolderWatcherService _watcher;
    private readonly OnlineResearchService _onlineService;
    private readonly IBackgroundActivityManager _bg;
    private readonly PluginHost _plugins;
    private readonly AppStateService _state;
    private readonly LocalizationService _loc;

    private List<OfflineDocRow> _offlineRows = [];
    private List<SelectableFileItem> _previewFiles = [];
    private List<OnlinePaperRow> _onlineRows = [];
    private List<OnlinePaperRow>? _savedSearchRows;
    private string? _savedSearchStatus;

    private readonly Button _offlineTabBtn = new() { CornerRadius = 10, FontSize = 13 };
    private readonly Button _onlineTabBtn = new() { CornerRadius = 10, FontSize = 13 };
    private readonly Grid _offlinePanel = new() { RowSpacing = 8 };
    private readonly Grid _onlinePanel = new() { RowSpacing = 8 };

    // Offline controls
    private readonly Entry _folderEntry = new();
    private readonly Button _previewFolderBtn = new() { Text = "Preview Folder", FontSize = 12, Padding = new Thickness(10, 6) };
    private readonly Button _pickFilesBtn = new() { Text = "Pick Files...", FontSize = 12, Padding = new Thickness(10, 6) };
    private readonly Button _importSelectedFilesBtn = new() { Text = "Import Selected", FontSize = 12, Padding = new Thickness(10, 6), IsVisible = false };
    private readonly Button _attachSelectedBtn = new() { FontSize = 12, Padding = new Thickness(10, 6) };
    private readonly Button _attachAllBtn = new() { FontSize = 12, Padding = new Thickness(10, 6) };
    private readonly Button _deleteSelectedBtn = new() { Text = "Delete Selected", FontSize = 12, Padding = new Thickness(10, 5) };
    private readonly Button _newFolderBtn = new() { Text = "+ Folder", FontSize = 12, Padding = new Thickness(10, 5) };
    private readonly Button _syncFoldersBtn = new() { Text = "↻ Sync Folders", FontSize = 12, Padding = new Thickness(10, 5) };
    private readonly Button _refManagerBtn = new() { Text = "▤ Ref Manager", FontSize = 12, Padding = new Thickness(10, 5), IsVisible = false };
    private readonly HorizontalStackLayout _foldersBar = new() { Spacing = 6 };
    private string? _activeFolderFilter;
    private readonly CollectionView _previewList;
    private readonly CollectionView _offlineList;

    // Online controls (clean Search Card + Search In location + expandable friendly filters)
    private readonly Entry _searchEntry = new();
    private readonly Button _searchBtn = new();
    private readonly Button _toggleFiltersBtn = new() { Text = "Filters ▾", FontSize = 12, Padding = new Thickness(10, 6), CornerRadius = 8 };
    private readonly Picker _searchInPicker = new() { WidthRequest = 112, VerticalOptions = LayoutOptions.Center };
    private readonly Picker _sourcePicker = new() { WidthRequest = 108, VerticalOptions = LayoutOptions.Center };
    private readonly Picker _sortPicker = new() { WidthRequest = 112, VerticalOptions = LayoutOptions.Center };
    private readonly Entry _fromYearEntry = new() { Placeholder = "From", Keyboard = Keyboard.Numeric, WidthRequest = 68 };
    private readonly Entry _toYearEntry = new() { Placeholder = "To", Keyboard = Keyboard.Numeric, WidthRequest = 68 };
    private readonly CheckBox _oaCheck = new();
    private readonly Border _filtersCard = new() { IsVisible = false, StrokeShape = new RoundRectangle { CornerRadius = 10 }, StrokeThickness = 1, Padding = new Thickness(10, 8) };
    private readonly Button _backToSearchBtn = new() { Text = "← Back to Search Results", IsVisible = false, FontSize = 12, Padding = new Thickness(10, 6) };
    private readonly Button _loadMoreBtn = new() { Text = "Load More Papers", IsVisible = false, FontSize = 12, Padding = new Thickness(12, 8) };
    private readonly CollectionView _onlineList;
    private readonly Label _statusLabel = new() { FontSize = 12 };

    private int _currentPage = 1;
    private long _estimatedTotal;
    private string _lastQuery = string.Empty;
    private bool _offlineLoadedOnce;

    public DocumentsPage(
        MraDatabase db,
        OfflineFolderService folderService,
        FolderWatcherService watcher,
        OnlineResearchService onlineService,
        IBackgroundActivityManager bg,
        PluginHost plugins,
        AppStateService state,
        LocalizationService loc)
    {
        _db = db;
        _folderService = folderService;
        _watcher = watcher;
        _onlineService = onlineService;
        _bg = bg;
        _plugins = plugins;
        _state = state;
        _loc = loc;

        _statusLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");
        _deleteSelectedBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        _deleteSelectedBtn.SetDynamicResource(Button.TextColorProperty, "ErrorColor");
        _backToSearchBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        _backToSearchBtn.SetDynamicResource(Button.TextColorProperty, "AccentColor");

        _offlineTabBtn.Clicked += (_, _) => SwitchTab(offline: true);
        _onlineTabBtn.Clicked += (_, _) => SwitchTab(offline: false);

        // ── Offline Panel ─────────────────────────────────────────────────────
        _previewFolderBtn.Clicked += async (_, _) => await PreviewFolderAsync();
        _pickFilesBtn.Clicked += async (_, _) => await PickMultipleFilesAsync();
        _importSelectedFilesBtn.Clicked += async (_, _) => await ImportSelectedPreviewFilesAsync();
        _attachSelectedBtn.Clicked += async (_, _) => await AttachSelectedOfflineAsync();
        _attachAllBtn.Clicked += async (_, _) => await AttachAllOfflineAsync();
        _deleteSelectedBtn.Clicked += async (_, _) => await DeleteSelectedOfflineAsync();
        _newFolderBtn.Clicked += async (_, _) => await CreateFolderAsync();
        _syncFoldersBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        _syncFoldersBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        _syncFoldersBtn.Clicked += async (_, _) => await SyncWatchedFoldersAsync();
        _refManagerBtn.Clicked += async (_, _) => await RunReferenceManagerAsync();

        var folderBar = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 6
        };
        folderBar.Add(_folderEntry, 0, 0);
        folderBar.Add(_previewFolderBtn, 1, 0);
        folderBar.Add(_pickFilesBtn, 2, 0);

        var offlineActionsScroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            HeightRequest = 40,
            Content = new HorizontalStackLayout
            {
                Spacing = 6,
                VerticalOptions = LayoutOptions.Center,
                Children = { _importSelectedFilesBtn, _newFolderBtn, _syncFoldersBtn, _attachSelectedBtn, _attachAllBtn, _refManagerBtn, _deleteSelectedBtn }
            }
        };

        var foldersScroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            HeightRequest = 38,
            Content = _foldersBar
        };
        _foldersBar.VerticalOptions = LayoutOptions.Center;

        _previewList = new CollectionView
        {
            IsVisible = false,
            MaximumHeightRequest = 160,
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
            EmptyView = new Label { Text = _loc["Docs_EmptyOffline"], FontSize = 13, Margin = new Thickness(20), HorizontalTextAlignment = TextAlignment.Center },
            ItemTemplate = new DataTemplate(() =>
            {
                var card = new Border { StrokeShape = new RoundRectangle { CornerRadius = 10 }, StrokeThickness = 1, Padding = new Thickness(10, 8), Margin = new Thickness(0, 3) };
                card.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceColor");
                card.SetDynamicResource(Border.StrokeProperty, "BorderColor");

                var check = new CheckBox();
                check.SetBinding(CheckBox.IsCheckedProperty, nameof(OfflineDocRow.IsSelected), BindingMode.TwoWay);

                var title = new Label { FontAttributes = FontAttributes.Bold, FontSize = 13, LineBreakMode = LineBreakMode.TailTruncation };
                title.SetBinding(Label.TextProperty, nameof(OfflineDocRow.Title));

                var sub = new Label { FontSize = 11, LineBreakMode = LineBreakMode.TailTruncation };
                sub.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");
                sub.SetBinding(Label.TextProperty, nameof(OfflineDocRow.Subtitle));

                var openBtn = new Button { Text = "Open", FontSize = 11, Padding = new Thickness(8, 4), CornerRadius = 6 };
                openBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
                openBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
                openBtn.Clicked += async (s, _) =>
                {
                    if ((s as Button)?.BindingContext is OfflineDocRow r)
                    {
                        var pdfPlugin = _plugins.GetEnabledCapabilities<IResearchToolPlugin>()
                            .FirstOrDefault(p => p.Manifest.Id == "mra.plugin.pdfreader");
                        if (pdfPlugin is not null)
                        {
                            var fullDoc = await Task.Run(() => _db.GetDocumentByIdAsync(r.Doc.Id)) ?? r.Doc;
                            await Navigation.PushModalAsync(new PdfReaderModalPage(fullDoc, pdfPlugin));
                        }
                        else if (!string.IsNullOrWhiteSpace(r.Doc.FilePath) && File.Exists(r.Doc.FilePath))
                        {
                            await Launcher.Default.OpenAsync(new OpenFileRequest { File = new ReadOnlyFile(r.Doc.FilePath) });
                        }
                        else if (!string.IsNullOrWhiteSpace(r.Doc.SourceUrl))
                        {
                            await Launcher.Default.OpenAsync(r.Doc.SourceUrl);
                        }
                    }
                };

                var delBtn = new Button { Text = "✕", FontSize = 11, Padding = new Thickness(8, 4), CornerRadius = 6 };
                delBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
                delBtn.SetDynamicResource(Button.TextColorProperty, "ErrorColor");
                delBtn.Clicked += async (s, _) =>
                {
                    if ((s as Button)?.BindingContext is OfflineDocRow r)
                        await DeleteSingleDocumentAsync(r.Doc);
                };

                var row = new Grid
                {
                    ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
                    ColumnSpacing = 6
                };
                row.Add(check, 0, 0);
                row.Add(new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, Children = { title, sub } }, 1, 0);
                row.Add(openBtn, 2, 0);
                row.Add(delBtn, 3, 0);
                card.Content = row;
                return card;
            })
        };

        _offlinePanel.RowDefinitions =
        [
            new RowDefinition(GridLength.Auto),
            new RowDefinition(GridLength.Auto),
            new RowDefinition(GridLength.Auto),
            new RowDefinition(GridLength.Auto),
            new RowDefinition(GridLength.Star)
        ];
        _offlinePanel.Add(folderBar, 0, 0);
        _offlinePanel.Add(offlineActionsScroll, 0, 1);
        _offlinePanel.Add(foldersScroll, 0, 2);
        _offlinePanel.Add(_previewList, 0, 3);
        _offlinePanel.Add(_offlineList, 0, 4);

        // ── Online Panel (Friendly Search Card + Search In + Quick Presets) ───
        _searchInPicker.ItemsSource = new List<string> { "All Fields", "Title", "Abstract", "Author", "DOI" };
        _searchInPicker.SelectedIndex = 0;
        _sourcePicker.ItemsSource = new List<string> { "All", "OpenAlex", "arXiv", "CrossRef" };
        _sourcePicker.SelectedIndex = 0;
        _sortPicker.ItemsSource = new List<string> { "Relevance", "Citations", "Newest", "Oldest" };
        _sortPicker.SelectedIndex = 0;

        _toggleFiltersBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        _toggleFiltersBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        _toggleFiltersBtn.Clicked += (_, _) =>
        {
            _filtersCard.IsVisible = !_filtersCard.IsVisible;
            _toggleFiltersBtn.Text = _filtersCard.IsVisible ? "Filters ▴" : "Filters ▾";
        };

        _searchBtn.Clicked += async (_, _) => await SearchOnlineAsync(reset: true);
        _searchEntry.Completed += async (_, _) => await SearchOnlineAsync(reset: true);
        _loadMoreBtn.Clicked += async (_, _) => await SearchOnlineAsync(reset: false);
        _backToSearchBtn.Clicked += (_, _) => RestoreSavedSearchResults();

        var searchBar = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 6
        };
        searchBar.Add(_searchEntry, 0, 0);
        searchBar.Add(_toggleFiltersBtn, 1, 0);
        searchBar.Add(_searchBtn, 2, 0);

        var oaRow = new HorizontalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children = { _oaCheck, new Label { Text = "Open Access PDF", FontSize = 12, VerticalOptions = LayoutOptions.Center } }
        };

        var presetRecent = MakePresetChip("Last 3 Years", () => { _fromYearEntry.Text = (DateTime.Now.Year - 3).ToString(); _toYearEntry.Text = ""; });
        var presetCited = MakePresetChip("Most Cited", () => { _sortPicker.SelectedIndex = 1; });
        var presetOa = MakePresetChip("OA PDFs", () => { _oaCheck.IsChecked = true; });
        var presetReset = MakePresetChip("Reset", () =>
        {
            _searchInPicker.SelectedIndex = 0;
            _sourcePicker.SelectedIndex = 0;
            _sortPicker.SelectedIndex = 0;
            _fromYearEntry.Text = "";
            _toYearEntry.Text = "";
            _oaCheck.IsChecked = false;
        });

        _filtersCard.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceColor");
        _filtersCard.SetDynamicResource(Border.StrokeProperty, "BorderColor");
        _filtersCard.Content = new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                new ScrollView
                {
                    Orientation = ScrollOrientation.Horizontal,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
                    HeightRequest = 42,
                    Content = new HorizontalStackLayout
                    {
                        Spacing = 8,
                        VerticalOptions = LayoutOptions.Center,
                        Children =
                        {
                            new Label { Text = "In:", FontSize = 12, VerticalOptions = LayoutOptions.Center }, _searchInPicker,
                            new Label { Text = "Source:", FontSize = 12, VerticalOptions = LayoutOptions.Center }, _sourcePicker,
                            new Label { Text = "Sort:", FontSize = 12, VerticalOptions = LayoutOptions.Center }, _sortPicker
                        }
                    }
                },
                new ScrollView
                {
                    Orientation = ScrollOrientation.Horizontal,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
                    HeightRequest = 40,
                    Content = new HorizontalStackLayout
                    {
                        Spacing = 8,
                        VerticalOptions = LayoutOptions.Center,
                        Children =
                        {
                            new Label { Text = "Years:", FontSize = 12, VerticalOptions = LayoutOptions.Center },
                            _fromYearEntry,
                            new Label { Text = "–", FontSize = 12, VerticalOptions = LayoutOptions.Center },
                            _toYearEntry,
                            oaRow,
                            presetRecent, presetCited, presetOa, presetReset
                        }
                    }
                }
            }
        };
        var filtersBar = _filtersCard;

        _onlineList = new CollectionView
        {
            EmptyView = new Label { Text = _loc["Docs_EmptyOnline"], FontSize = 13, Margin = new Thickness(20), HorizontalTextAlignment = TextAlignment.Center },
            ItemTemplate = new DataTemplate(() =>
            {
                var card = new Border { StrokeShape = new RoundRectangle { CornerRadius = 10 }, StrokeThickness = 1, Padding = new Thickness(12, 10), Margin = new Thickness(0, 4) };
                card.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceColor");
                card.SetDynamicResource(Border.StrokeProperty, "BorderColor");

                var title = new Label { FontAttributes = FontAttributes.Bold, FontSize = 14, LineBreakMode = LineBreakMode.WordWrap };
                title.SetBinding(Label.TextProperty, nameof(OnlinePaperRow.Title));

                var authors = new Label { FontSize = 12, LineBreakMode = LineBreakMode.TailTruncation };
                authors.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");
                authors.SetBinding(Label.TextProperty, nameof(OnlinePaperRow.Authors));

                var meta = new Label { FontSize = 11 };
                meta.SetDynamicResource(Label.TextColorProperty, "AccentColor");
                meta.SetBinding(Label.TextProperty, nameof(OnlinePaperRow.MetaLine));

                var saveBtn = MakeSmallActionBtn("Docs_DownloadAttach", async r => await SaveAndAttachOnlineAsync(r.Paper));
                var previewBtn = new Button { Text = "◎ Preview", FontSize = 11, Padding = new Thickness(8, 4), CornerRadius = 6 };
                previewBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
                previewBtn.SetDynamicResource(Button.TextColorProperty, "AccentColor");
                previewBtn.SetBinding(Button.IsVisibleProperty, nameof(OnlinePaperRow.ShowWebPreview));
                previewBtn.Clicked += async (s, _) =>
                {
                    if ((s as Button)?.BindingContext is OnlinePaperRow r)
                        await PreviewOnlinePaperAsync(r.Paper);
                };
                var refsBtn = MakeSmallActionBtn("Docs_References", async r => await LoadRelatedListAsync(r.Paper, "refs"));
                var citesBtn = MakeSmallActionBtn("Docs_CitedBy", async r => await LoadRelatedListAsync(r.Paper, "cites"));
                var relBtn = MakeSmallActionBtn("Docs_Related", async r => await LoadRelatedListAsync(r.Paper, "related"));
                var bibBtn = MakeSmallActionBtn("Docs_CopyBibTeX", async r =>
                {
                    await Clipboard.Default.SetTextAsync(r.Paper.ToBibTeX());
                    _statusLabel.Text = "BibTeX copied to clipboard.";
                });

                // Horizontally scrollable single-row actions so cards never clip on narrow phones/windows
                var actionsScroll = new ScrollView
                {
                    Orientation = ScrollOrientation.Horizontal,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
                    HeightRequest = 36,
                    Content = new HorizontalStackLayout
                    {
                        Spacing = 6,
                        VerticalOptions = LayoutOptions.Center,
                        Children = { saveBtn, previewBtn, refsBtn, citesBtn, relBtn, bibBtn }
                    }
                };

                card.Content = new VerticalStackLayout { Spacing = 5, Children = { title, authors, meta, actionsScroll } };
                return card;
            })
        };

        _onlinePanel.RowDefinitions =
        [
            new RowDefinition(GridLength.Auto),
            new RowDefinition(GridLength.Auto),
            new RowDefinition(GridLength.Auto),
            new RowDefinition(GridLength.Star),
            new RowDefinition(GridLength.Auto)
        ];
        _onlinePanel.Add(searchBar, 0, 0);
        _onlinePanel.Add(filtersBar, 0, 1);
        _onlinePanel.Add(_backToSearchBtn, 0, 2);
        _onlinePanel.Add(_onlineList, 0, 3);
        _onlinePanel.Add(_loadMoreBtn, 0, 4);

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
        _plugins.PluginsChanged += () => MainThread.BeginInvokeOnMainThread(RefreshPluginControls);
        _loc.PropertyChanged += (_, _) => MainThread.BeginInvokeOnMainThread(ApplyLocalization);
        ApplyLocalization();
        RefreshPluginControls();
    }

    private void RefreshPluginControls()
    {
        _refManagerBtn.IsVisible = _plugins.IsEnabled("mra.plugin.refmanagers");
    }

    private async Task PreviewOnlinePaperAsync(OnlinePaperResult paper)
    {
        var url = OnlineResearchService.ResolveBestPdfUrl(paper) ?? paper.Url;
        if (string.IsNullOrWhiteSpace(url))
        {
            await DisplayAlertAsync("Preview", "No webpage or PDF URL is available for this paper.", _loc["Common_Close"]);
            return;
        }

        if (_plugins.IsEnabled("mra.plugin.webviewer"))
        {
            await Navigation.PushModalAsync(new WebPreviewModalPage(paper.Title, url, () => SaveAndAttachOnlineAsync(paper)));
        }
        else
        {
            var install = await DisplayAlertAsync("Webpage Renderer Plugin", "Install the 'Webpage Renderer & Preview' plugin in Plugins to preview papers inside MRA, or open in your browser now?", "Open Browser", "Cancel");
            if (install) await Launcher.Default.OpenAsync(url);
        }
    }

    private async Task RunReferenceManagerAsync()
    {
        var plugin = _plugins.GetEnabledCapabilities<IResearchToolPlugin>()
            .FirstOrDefault(p => p.Manifest.Id == "mra.plugin.refmanagers");
        if (plugin is null) return;

        var options = plugin.Tools.Select(t => t.FallbackTitle).ToList();
        if (plugin is IConfigurablePlugin)
            options.Add("Manage Accounts / Sign In...");

        var choice = await DisplayActionSheetAsync("Reference Managers", _loc["Common_Close"], null, options.ToArray());
        if (string.IsNullOrWhiteSpace(choice) || choice == _loc["Common_Close"]) return;

        if (choice == "Manage Accounts / Sign In..." && plugin is IConfigurablePlugin cfgOnly)
        {
            await Navigation.PushModalAsync(new PluginConfigModalPage(
                cfgOnly,
                key => _plugins.GetPluginSettingAsync(cfgOnly.Manifest.Id, key),
                (key, val) => _plugins.SetPluginSettingAsync(cfgOnly.Manifest.Id, key, val)));
            return;
        }

        var selected = plugin.Tools.FirstOrDefault(t => t.FallbackTitle == choice);
        if (selected is null) return;

        string? input = null;

        // Integrated Sign-In check for Zotero Web / Mendeley (no cryptic userId|apiKey popup!)
        if (selected.ActionId == "zotero_web" && plugin is IConfigurablePlugin cfgZ)
        {
            var zUser = await _plugins.GetPluginSettingAsync(plugin.Manifest.Id, "zotero_user_id");
            var zKey = await _plugins.GetPluginSettingAsync(plugin.Manifest.Id, "zotero_api_key");
            if (string.IsNullOrWhiteSpace(zUser) || string.IsNullOrWhiteSpace(zKey))
            {
                await Navigation.PushModalAsync(new PluginConfigModalPage(
                    cfgZ,
                    key => _plugins.GetPluginSettingAsync(cfgZ.Manifest.Id, key),
                    (key, val) => _plugins.SetPluginSettingAsync(cfgZ.Manifest.Id, key, val)));
                return;
            }
        }
        else if (selected.ActionId == "mendeley_web" && plugin is IConfigurablePlugin cfgM)
        {
            var mToken = await _plugins.GetPluginSettingAsync(plugin.Manifest.Id, "mendeley_token");
            if (string.IsNullOrWhiteSpace(mToken))
            {
                await Navigation.PushModalAsync(new PluginConfigModalPage(
                    cfgM,
                    key => _plugins.GetPluginSettingAsync(cfgM.Manifest.Id, key),
                    (key, val) => _plugins.SetPluginSettingAsync(cfgM.Manifest.Id, key, val)));
                return;
            }
        }
        else if (selected.ActionId == "parse_bib_ris")
        {
            // Native file picker instead of asking user to type a path
            var picked = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Select BibTeX (.bib) or RIS (.ris) file" });
            if (picked is null) return;
            input = picked.FullPath;
        }

        var res = await _bg.EnqueueAsync(selected.FallbackTitle, "Plugin",
            (_, ct) => plugin.RunToolAsync(selected.ActionId, [], input, ct));

        if (!res.Success)
        {
            await DisplayAlertAsync(res.Title, res.ErrorMessage ?? "Failed to fetch references.", _loc["Common_Close"]);
            return;
        }

        // Automatically import every fetched Zotero/Mendeley/BibTeX reference into MraDatabase!
        int imported = 0;
        if (res.Metadata is not null && res.Metadata.TryGetValue("imported_items_json", out var json))
        {
            var folderName = res.Metadata.TryGetValue("folder_name", out var fn) ? fn : "Imported References";
            await _db.SaveWatchedFolderAsync(folderName);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    var title = el.TryGetProperty("Title", out var t) ? t.GetString() ?? "" : "";
                    if (string.IsNullOrWhiteSpace(title)) continue;
                    var authors = el.TryGetProperty("Authors", out var a) ? a.GetString() ?? "" : "";
                    var yrStr = el.TryGetProperty("Year", out var y) ? y.GetString() ?? "" : "";
                    int? yr = int.TryParse(yrStr.Length >= 4 ? yrStr[..4] : yrStr, out var yv) ? yv : null;
                    var venue = el.TryGetProperty("Venue", out var v) ? v.GetString() ?? "" : "";
                    var doi = el.TryGetProperty("Doi", out var d) ? d.GetString() : null;
                    var abs = el.TryGetProperty("Abstract", out var ab) ? ab.GetString() ?? "" : "";
                    var source = el.TryGetProperty("Source", out var s) ? s.GetString() ?? "REF" : "REF";

                    var fullText = $"{title}\nAuthors: {authors}\nVenue: {venue} ({yrStr})\nDOI: {doi}\n\n{abs}".Trim();
                    var rd = new ResearchDocument
                    {
                        Id = $"ref_{Math.Abs((title + doi).GetHashCode()):X}",
                        Title = title,
                        Authors = authors,
                        Year = yr,
                        SourceKind = DocumentSourceKind.OnlinePaper,
                        FileType = source.ToUpperInvariant(),
                        FolderRoot = folderName,
                        Doi = string.IsNullOrWhiteSpace(doi) ? null : doi,
                        SourceUrl = string.IsNullOrWhiteSpace(doi) ? null : $"https://doi.org/{doi}",
                        Abstract = abs,
                        FullText = fullText,
                        AddedUtc = DateTime.UtcNow
                    };
                    await _db.UpsertDocumentAsync(rd);
                    imported++;
                }
            }
            _activeFolderFilter = folderName;
            await ReloadOfflineDocsAsync();
            _statusLabel.Text = $"✓ Imported {imported} reference(s) into folder '{folderName}'.";
        }
        else
        {
            await DisplayAlertAsync(res.Title, res.ContentMarkdown, _loc["Common_Close"]);
        }
    }

    private async Task SyncWatchedFoldersAsync()
    {
        var count = await _bg.EnqueueAsync(
            "Sync watched folders",
            "Sync",
            (progress, ct) => _watcher.SyncAllExistingFoldersAsync(progress, ct));

        await ReloadOfflineDocsAsync();
        _statusLabel.Text = count > 0
            ? $"✓ Synced {count} new or updated document(s) across watched folders."
            : "All watched folders are up to date.";
    }

    private async Task CreateFolderAsync()
    {
        var name = await DisplayPromptAsync("New Folder", "Enter folder name (e.g. Literature Review, Quantum Papers):");
        if (string.IsNullOrWhiteSpace(name)) return;
        await _db.SaveWatchedFolderAsync(name.Trim());
        _activeFolderFilter = name.Trim();
        await ReloadOfflineDocsAsync();
        _statusLabel.Text = $"Created folder '{name.Trim()}'.";
    }

    private static Button MakePresetChip(string label, Action onClick)
    {
        var btn = new Button { Text = label, FontSize = 11, Padding = new Thickness(8, 3), CornerRadius = 10 };
        btn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        btn.SetDynamicResource(Button.TextColorProperty, "AccentColor");
        btn.Clicked += (_, _) => onClick();
        return btn;
    }

    private Button MakeSmallActionBtn(string locKey, Func<OnlinePaperRow, Task> handler)
    {
        var btn = new Button
        {
            Text = _loc[locKey],
            FontSize = 11,
            Padding = new Thickness(8, 4),
            CornerRadius = 6
        };
        btn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        btn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        btn.Clicked += async (s, _) =>
        {
            if ((s as Button)?.BindingContext is OnlinePaperRow row)
                await handler(row);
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

        _offlineTabBtn.SetDynamicResource(Button.BackgroundColorProperty, offline ? "PrimaryColor" : "SurfaceElevatedColor");
        _offlineTabBtn.SetDynamicResource(Button.TextColorProperty, offline ? "PrimaryTextColor" : "TextSecondaryColor");
        _onlineTabBtn.SetDynamicResource(Button.BackgroundColorProperty, !offline ? "PrimaryColor" : "SurfaceElevatedColor");
        _onlineTabBtn.SetDynamicResource(Button.TextColorProperty, !offline ? "PrimaryTextColor" : "TextSecondaryColor");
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
        var docs = await Task.Run(() => _db.GetDocumentsMetadataAsync(_activeFolderFilter));
        var folders = await Task.Run(() => _db.GetWatchedFoldersAsync());

        _offlineRows = docs.Select(d => new OfflineDocRow { Doc = d }).ToList();
        _offlineList.ItemsSource = _offlineRows;

        _foldersBar.Children.Clear();
        var allChip = new Button
        {
            Text = "All",
            FontSize = 11,
            Padding = new Thickness(10, 4),
            CornerRadius = 12
        };
        allChip.SetDynamicResource(Button.BackgroundColorProperty, _activeFolderFilter is null ? "PrimaryColor" : "SurfaceElevatedColor");
        allChip.SetDynamicResource(Button.TextColorProperty, _activeFolderFilter is null ? "PrimaryTextColor" : "TextPrimaryColor");
        allChip.Clicked += async (_, _) => { _activeFolderFilter = null; await ReloadOfflineDocsAsync(); };
        _foldersBar.Children.Add(allChip);

        foreach (var folder in folders)
        {
            var shortName = System.IO.Path.GetFileName(folder.TrimEnd('\\', '/'));
            if (string.IsNullOrWhiteSpace(shortName)) shortName = folder;
            var isSelected = string.Equals(_activeFolderFilter, folder, StringComparison.OrdinalIgnoreCase);

            var chip = new Button
            {
                Text = $"◫ {shortName}",
                FontSize = 11,
                Padding = new Thickness(8, 4),
                CornerRadius = 12
            };
            chip.SetDynamicResource(Button.BackgroundColorProperty, isSelected ? "PrimaryColor" : "SurfaceElevatedColor");
            chip.SetDynamicResource(Button.TextColorProperty, isSelected ? "PrimaryTextColor" : "TextPrimaryColor");
            chip.Clicked += async (_, _) =>
            {
                if (isSelected) await DeleteImportedFolderAsync(folder, shortName);
                else { _activeFolderFilter = folder; await ReloadOfflineDocsAsync(); }
            };
            _foldersBar.Children.Add(chip);
        }
    }

    private async Task DeleteSingleDocumentAsync(ResearchDocument doc)
    {
        var confirm = await DisplayAlertAsync("Delete Document", $"Remove '{doc.Title}' from your library? (Your original file on disk will NOT be deleted.)", "Delete", "Cancel");
        if (!confirm) return;
        await _db.DeleteDocumentAsync(doc.Id);
        await _state.DetachDocumentAsync(doc.Id);
        await ReloadOfflineDocsAsync();
        _statusLabel.Text = $"Removed '{doc.Title}' from library.";
    }

    private async Task DeleteSelectedOfflineAsync()
    {
        var selected = _offlineRows.Where(r => r.IsSelected).Select(r => r.Doc).ToList();
        if (selected.Count == 0)
        {
            _statusLabel.Text = "Select one or more documents to delete first.";
            return;
        }
        var confirm = await DisplayAlertAsync("Delete Selected", $"Remove {selected.Count} document(s) from your library? (Original files on disk are kept.)", "Delete", "Cancel");
        if (!confirm) return;
        foreach (var doc in selected)
        {
            await _db.DeleteDocumentAsync(doc.Id);
            await _state.DetachDocumentAsync(doc.Id);
        }
        await ReloadOfflineDocsAsync();
        _statusLabel.Text = $"Removed {selected.Count} document(s) from library.";
    }

    private async Task DeleteImportedFolderAsync(string folderPath, string shortName)
    {
        var confirm = await DisplayAlertAsync("Remove Imported Folder", $"Remove folder '{shortName}' and all documents imported from it? (Files on disk will NOT be deleted.)", "Remove", "Cancel");
        if (!confirm) return;
        var count = await _db.DeleteFolderDocumentsAsync(folderPath);
        await ReloadOfflineDocsAsync();
        _statusLabel.Text = $"Removed folder '{shortName}' ({count} document(s) removed from library).";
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
            _previewFiles = files.Select(f => new SelectableFileItem { FullPath = f, IsSelected = true }).ToList();
            _previewList.ItemsSource = _previewFiles;

            if (_previewFiles.Count == 0)
            {
                _previewList.IsVisible = false;
                _importSelectedFilesBtn.IsVisible = false;
                _statusLabel.Text = "No supported documents (.pdf, .docx, .txt, .md, .html, .csv) found in that folder.";
                return;
            }

            _previewList.IsVisible = true;
            _importSelectedFilesBtn.IsVisible = true;
            _statusLabel.Text = $"Found {_previewFiles.Count} file(s). Uncheck unwanted files, then click 'Import Selected'.";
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

            if (picked is null) return;
            var paths = new List<string>();
            var importCacheDir = System.IO.Path.Combine(FileSystem.AppDataDirectory, "imports");
            foreach (var f in picked)
            {
                if (!string.IsNullOrWhiteSpace(f.FullPath) && File.Exists(f.FullPath))
                {
                    paths.Add(f.FullPath);
                }
                else
                {
                    // Android SAF fallback: copy stream into AppData/imports so PdfPig/extractors can read it cleanly
                    Directory.CreateDirectory(importCacheDir);
                    var dest = System.IO.Path.Combine(importCacheDir, f.FileName);
                    await using var src = await f.OpenReadAsync();
                    await using var dst = File.Create(dest);
                    await src.CopyToAsync(dst);
                    paths.Add(dest);
                }
            }
            if (paths.Count == 0) return;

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
        var ids = _offlineRows.Where(r => r.IsSelected).Select(r => r.Doc.Id).ToList();
        if (ids.Count == 0)
        {
            _statusLabel.Text = "Check one or more documents first.";
            return;
        }
        await _state.AttachDocumentsAsync(ids);
        _statusLabel.Text = $"Attached {ids.Count} document(s) to chat.";
    }

    private async Task AttachAllOfflineAsync()
    {
        if (_offlineRows.Count == 0)
        {
            _statusLabel.Text = "No indexed documents available yet.";
            return;
        }
        await _state.AttachDocumentsAsync(_offlineRows.Select(r => r.Doc.Id));
        _statusLabel.Text = $"Attached all {_offlineRows.Count} document(s) to chat.";
    }

    private async Task SearchOnlineAsync(bool reset)
    {
        var q = _searchEntry.Text?.Trim();
        if (string.IsNullOrWhiteSpace(q))
        {
            _statusLabel.Text = "Enter keywords, a paper title, author, or DOI to search.";
            return;
        }

        _backToSearchBtn.IsVisible = false;
        _savedSearchRows = null;

        if (reset)
        {
            _currentPage = 1;
            _lastQuery = q;
            _onlineRows = [];
        }
        else
        {
            _currentPage++;
            q = _lastQuery;
        }

        var opts = new OnlineSearchOptions
        {
            Source = _sourcePicker.SelectedItem?.ToString() ?? "All",
            SearchIn = _searchInPicker.SelectedItem?.ToString() ?? "All Fields",
            SortBy = _sortPicker.SelectedItem?.ToString() ?? "Relevance",
            FromYear = int.TryParse(_fromYearEntry.Text, out var fy) ? fy : null,
            ToYear = int.TryParse(_toYearEntry.Text, out var ty) ? ty : null,
            OpenAccessOnly = _oaCheck.IsChecked,
            Page = _currentPage,
            PageSize = 20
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
            var showWeb = _plugins.IsEnabled("mra.plugin.webviewer");
            var newRows = pageRes.Items.Select(p => new OnlinePaperRow { Paper = p, ShowWebPreview = showWeb });
            _onlineRows = reset ? newRows.ToList() : [.. _onlineRows, .. newRows];

            // Single atomic ItemsSource swap -> 1 layout pass, zero UI freeze!
            _onlineList.ItemsSource = _onlineRows;
            _loadMoreBtn.IsVisible = pageRes.HasMore && pageRes.Items.Count > 0;

            _statusLabel.Text = _onlineRows.Count == 0
                ? "No matching papers found. Try broader keywords, relax year/OA filters, or switch Source to 'All'."
                : $"Showing {_onlineRows.Count:N0} of ~{_estimatedTotal:N0} papers (Page {_currentPage}) — click 'Load More Papers' for more.";
        }
        catch (Exception ex)
        {
            var friendly = FriendlyErrorHelper.FormatNetworkOrSearchError(ex);
            _statusLabel.Text = friendly;
            await DisplayAlertAsync(_loc["Common_Error"], friendly, _loc["Common_Close"]);
        }
    }

    private async Task LoadRelatedListAsync(OnlinePaperResult paper, string mode)
    {
        try
        {
            if (_savedSearchRows is null && _onlineRows.Count > 0)
            {
                _savedSearchRows = _onlineRows;
                _savedSearchStatus = _statusLabel.Text;
            }

            var label = mode switch { "refs" => "References", "cites" => "Cited By", _ => "Related Papers" };
            var list = await _bg.EnqueueAsync(
                $"{label}: {paper.Title}",
                "Online",
                async (progress, ct) =>
                {
                    progress.Report((0.4, $"Fetching {label.ToLowerInvariant()} (OpenAlex / Semantic Scholar / CrossRef)..."));
                    return mode switch
                    {
                        "refs" => await _onlineService.GetReferencesAsync(paper, 25, ct),
                        "cites" => await _onlineService.GetCitationsAsync(paper, 25, ct),
                        _ => await _onlineService.GetRelatedPapersAsync(paper, 20, ct)
                    };
                });

            var showWeb = _plugins.IsEnabled("mra.plugin.webviewer");
            _onlineRows = list.Select(p => new OnlinePaperRow { Paper = p, ShowWebPreview = showWeb }).ToList();
            _onlineList.ItemsSource = _onlineRows;
            _loadMoreBtn.IsVisible = false;
            _backToSearchBtn.IsVisible = _savedSearchRows is not null;

            _statusLabel.Text = list.Count == 0
                ? $"No {label.ToLowerInvariant()} found for '{paper.Title}' across OpenAlex, Semantic Scholar, or CrossRef."
                : $"{label} for '{paper.Title}': {list.Count} paper(s).";
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], FriendlyErrorHelper.FormatNetworkOrSearchError(ex), _loc["Common_Close"]);
        }
    }

    private void RestoreSavedSearchResults()
    {
        if (_savedSearchRows is null) return;
        _onlineRows = _savedSearchRows;
        _onlineList.ItemsSource = _onlineRows;
        _statusLabel.Text = _savedSearchStatus ?? "";
        _savedSearchRows = null;
        _backToSearchBtn.IsVisible = false;
        _loadMoreBtn.IsVisible = _onlineRows.Count > 0;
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
            _statusLabel.Text = doc.FilePath is not null
                ? $"Saved PDF & attached '{doc.Title}' to chat."
                : $"Saved metadata & attached '{doc.Title}' to chat (no open-access PDF available).";
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(_loc["Common_Error"], FriendlyErrorHelper.FormatNetworkOrSearchError(ex), _loc["Common_Close"]);
        }
    }
}
