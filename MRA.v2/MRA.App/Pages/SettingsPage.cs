using System.Diagnostics;
using Microsoft.Maui.Controls.Shapes;
using MRA.App.Services;
using MRA.Core.AI;
using MRA.Core.Background;
using MRA.Core.Errors;
using MRA.Core.Models;
using MRA.Core.Plugins;
using MRA.Core.Storage;
using MRA.Core.Updates;
using MRA.PluginAbstractions;

namespace MRA.App.Pages;

public sealed class SettingsPage : ContentPage
{
    private readonly MraDatabase _db;
    private readonly IAiClient _ai;
    private readonly ThemeService _theme;
    private readonly PluginHost _pluginHost;
    private readonly AppUpdateService _updater;
    private readonly IBackgroundActivityManager _bg;
    private readonly AppStateService _state;
    private readonly LocalizationService _loc;

    private readonly Picker _presetPicker = new();
    private readonly Entry _nameEntry = new();
    private readonly Entry _urlEntry = new();
    private readonly Entry _modelEntry = new();
    private readonly Entry _apiKeyEntry = new() { IsPassword = true };
    private readonly Button _saveProviderBtn = new();
    private readonly Button _testProviderBtn = new();
    private readonly Label _testStatusLabel = new() { FontSize = 12 };
    private readonly VerticalStackLayout _savedProfilesList = new() { Spacing = 6 };

    private readonly Picker _themePicker = new();
    private readonly Picker _langPicker = new();
    private readonly Picker _fontSizePicker = new();
    private readonly Label _currentLangLabel = new() { FontSize = 12 };
    private readonly Label _currentThemeLabel = new() { FontSize = 12 };
    private readonly Label _fontSizeLabel = new() { FontSize = 12 };

    private readonly Editor _systemPromptEditor = new() { Placeholder = "Optional custom instructions for AI responses...", HeightRequest = 86, AutoSize = EditorAutoSizeOption.Disabled };
    private readonly Button _saveSystemPromptBtn = new() { Text = "Save Persona", FontSize = 12, Padding = new Thickness(12, 6) };
    private readonly Label _systemPromptStatusLabel = new() { FontSize = 11.5 };

    private readonly Label _dbSizeLabel = new() { FontSize = 12 };
    private readonly Button _compactDbBtn = new() { Text = "Compact Database (VACUUM)", FontSize = 12, Padding = new Thickness(12, 6) };

    private readonly Label _updateStatusLabel = new() { FontSize = 12 };
    private readonly ProgressBar _updateProgressBar = new() { IsVisible = false, HeightRequest = 6 };
    private readonly Label _updateTipLabel = new() { FontSize = 11.5, FontAttributes = FontAttributes.Italic, IsVisible = false };
    private readonly Button _checkUpdateBtn = new() { Text = "Check for Updates", FontSize = 12, Padding = new Thickness(12, 6) };
    private readonly Button _installUpdateBtn = new() { Text = "Download & Install Update", FontSize = 12, Padding = new Thickness(12, 6), IsVisible = false };

    private static readonly string[] UpdateTips =
    [
        "Tip: Attach unlimited PDFs to a chat — MRA uses SQLite FTS5 to send only the most relevant snippets and save API credits.",
        "Tip: Drop new PDFs or Markdown notes into a watched folder and MRA will auto-index them in the background.",
        "Tip: Install the PDF Reader plugin to read actual PDFs visually and save persistent page highlights.",
        "Tip: Use local Ollama or LM Studio to research 100% offline with zero API costs."
    ];

    private readonly Label _providersHeader = new() { FontSize = 16, FontAttributes = FontAttributes.Bold };
    private readonly Label _appearanceHeader = new() { FontSize = 16, FontAttributes = FontAttributes.Bold };
    private readonly Label _updatesHeader = new() { Text = "App Updates", FontSize = 16, FontAttributes = FontAttributes.Bold };
    private readonly Entry _maxContextCharsEntry = new() { Keyboard = Keyboard.Numeric, Placeholder = "6000" };
    private readonly Entry _maxHistoryTurnsEntry = new() { Keyboard = Keyboard.Numeric, Placeholder = "4" };
    private readonly Entry _maxHistoryMsgCharsEntry = new() { Keyboard = Keyboard.Numeric, Placeholder = "900" };
    private readonly Entry _maxChunksEntry = new() { Keyboard = Keyboard.Numeric, Placeholder = "8" };
    private readonly Microsoft.Maui.Controls.Switch _skipGreetingsSwitch = new() { IsToggled = true };
    private readonly Label _limitsEstimateLabel = new() { FontSize = 11.5 };
    private readonly Button _saveLimitsBtn = new() { Text = "Save Limits", FontSize = 12, Padding = new Thickness(12, 6) };
    private readonly Microsoft.Maui.Controls.Switch _showStatsSwitch = new();
    private readonly VerticalStackLayout _statsBody = new() { Spacing = 6, IsVisible = false };
    private readonly Label _statsSummaryLabel = new() { FontSize = 12, LineBreakMode = LineBreakMode.WordWrap };
    private readonly Button _refreshStatsBtn = new() { Text = "Refresh", FontSize = 11, Padding = new Thickness(10, 4), CornerRadius = 6 };
    private readonly Button _resetStatsBtn = new() { Text = "Reset Stats", FontSize = 11, Padding = new Thickness(10, 4), CornerRadius = 6 };

    private List<ThemePalette> _availableThemes = [];
    private AiProviderKind _selectedKind = AiProviderKind.Ollama;
    private string? _editingProfileId;
    private AppUpdateInfo? _latestUpdate;
    private bool _suppressPickerEvents;
    private readonly Label _formModeLabel = new() { Text = "Add New AI Connector", FontSize = 13, FontAttributes = FontAttributes.Bold, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button _cancelEditBtn = new() { Text = "Cancel Edit", FontSize = 11, Padding = new Thickness(8, 4), CornerRadius = 6, IsVisible = false };
    private readonly Button _toggleKeyBtn = new() { Text = "Show", FontSize = 11, Padding = new Thickness(8, 4), CornerRadius = 6 };

    public SettingsPage(
        MraDatabase db,
        IAiClient ai,
        ThemeService theme,
        PluginHost pluginHost,
        AppUpdateService updater,
        IBackgroundActivityManager bg,
        AppStateService state,
        LocalizationService loc)
    {
        _db = db;
        _ai = ai;
        _theme = theme;
        _pluginHost = pluginHost;
        _updater = updater;
        _bg = bg;
        _state = state;
        _loc = loc;

        _testStatusLabel.SetDynamicResource(Label.TextColorProperty, "AccentColor");
        _currentLangLabel.SetDynamicResource(Label.TextColorProperty, "AccentColor");
        _currentThemeLabel.SetDynamicResource(Label.TextColorProperty, "AccentColor");
        _updateStatusLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");

        var kinds = Enum.GetValues<AiProviderKind>();
        _presetPicker.ItemsSource = kinds.Select(k => k.ToString()).ToList();
        _presetPicker.SelectedIndexChanged += (_, _) =>
        {
            if (_presetPicker.SelectedIndex < 0) return;
            _selectedKind = kinds[_presetPicker.SelectedIndex];
            var preset = AiProviderProfile.CreatePreset(_selectedKind);
            _nameEntry.Text = preset.Name;
            _urlEntry.Text = preset.BaseUrl;
            _modelEntry.Text = preset.Model;
        };
        _presetPicker.SelectedIndex = 0;

        _saveProviderBtn.Clicked += async (_, _) => await SaveProviderAsync();
        _testProviderBtn.Clicked += async (_, _) => await TestProviderAsync();
        _cancelEditBtn.Clicked += (_, _) => CancelEdit();
        _cancelEditBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        _cancelEditBtn.SetDynamicResource(Button.TextColorProperty, "TextSecondaryColor");
        _toggleKeyBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        _toggleKeyBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        _toggleKeyBtn.Clicked += (_, _) =>
        {
            _apiKeyEntry.IsPassword = !_apiKeyEntry.IsPassword;
            _toggleKeyBtn.Text = _apiKeyEntry.IsPassword ? "Show" : "Hide";
        };

        _themePicker.SelectedIndexChanged += async (_, _) =>
        {
            if (_suppressPickerEvents) return;
            if (_themePicker.SelectedIndex >= 0 && _themePicker.SelectedIndex < _availableThemes.Count)
            {
                var chosen = _availableThemes[_themePicker.SelectedIndex];
                await _theme.SetThemeAsync(chosen.Id);
                _currentThemeLabel.Text = $"Active Theme: {chosen.FallbackName}";
            }
        };

        _langPicker.ItemsSource = _loc.SupportedLanguages.Select(l => l.DisplayName).ToList();
        _langPicker.SelectedIndexChanged += async (_, _) =>
        {
            if (_suppressPickerEvents) return;
            if (_langPicker.SelectedIndex >= 0 && _langPicker.SelectedIndex < _loc.SupportedLanguages.Count)
            {
                var lang = _loc.SupportedLanguages[_langPicker.SelectedIndex];
                _loc.SetCulture(lang.Code);
                await _db.SetSettingAsync("app.language", lang.Code);
                _currentLangLabel.Text = $"Active Language: {lang.DisplayName}";
            }
        };

        _checkUpdateBtn.Clicked += async (_, _) => await CheckForUpdatesAsync();
        _installUpdateBtn.Clicked += async (_, _) => await DownloadAndInstallUpdateAsync();

        _refreshStatsBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        _refreshStatsBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        _resetStatsBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        _resetStatsBtn.SetDynamicResource(Button.TextColorProperty, "ErrorColor");
        _refreshStatsBtn.Clicked += async (_, _) => await RefreshAiStatsAsync();
        _resetStatsBtn.Clicked += async (_, _) =>
        {
            await _db.ClearAiUsageStatsAsync();
            await RefreshAiStatsAsync();
        };
        _showStatsSwitch.Toggled += async (_, e) =>
        {
            _statsBody.IsVisible = e.Value;
            if (!_suppressPickerEvents)
                await _db.SetSettingAsync("ui.show_ai_stats", e.Value ? "1" : "0");
            if (e.Value) await RefreshAiStatsAsync();
        };
        _skipGreetingsSwitch.Toggled += async (_, _) =>
        {
            if (!_suppressPickerEvents)
                await SaveLimitsAsync();
        };

        var keyRow = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 6
        };
        keyRow.Add(_apiKeyEntry, 0, 0);
        keyRow.Add(_toggleKeyBtn, 1, 0);

        var providersCard = MakeSectionCard(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                _providersHeader,
                _savedProfilesList,
                new HorizontalStackLayout { Spacing = 8, Children = { _formModeLabel, _cancelEditBtn } },
                _presetPicker,
                _nameEntry,
                _urlEntry,
                _modelEntry,
                keyRow,
                new HorizontalStackLayout { Spacing = 8, Children = { _saveProviderBtn, _testProviderBtn } },
                _testStatusLabel
            }
        });

        _fontSizePicker.ItemsSource = new List<string> { "Small (90%)", "Normal (100%)", "Large (115%)" };
        _fontSizePicker.SelectedIndexChanged += async (_, _) =>
        {
            if (_suppressPickerEvents) return;
            var scale = _fontSizePicker.SelectedIndex switch { 0 => 0.90, 2 => 1.15, _ => 1.00 };
            await _theme.SetFontScaleAsync(scale);
        };
        _fontSizeLabel.SetDynamicResource(Label.TextColorProperty, "AccentColor");
        _systemPromptStatusLabel.SetDynamicResource(Label.TextColorProperty, "AccentColor");
        _dbSizeLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");

        _saveSystemPromptBtn.Clicked += async (_, _) =>
        {
            await _db.SetSettingAsync("ai.system_prompt", _systemPromptEditor.Text?.Trim() ?? "");
            _systemPromptStatusLabel.Text = "✓ Custom system prompt saved.";
        };

        _compactDbBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        _compactDbBtn.SetDynamicResource(Button.TextColorProperty, "AccentColor");
        _compactDbBtn.Clicked += async (_, _) =>
        {
            _compactDbBtn.IsEnabled = false;
            try
            {
                var (before, after) = await _db.CompactDatabaseAsync();
                _dbSizeLabel.Text = $"✓ Compacted: {before / 1024.0:F0} KB → {after / 1024.0:F0} KB (90d+ stats pruned).";
            }
            finally { _compactDbBtn.IsEnabled = true; }
        };

        var appearanceCard = MakeSectionCard(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                _appearanceHeader,
                _currentThemeLabel,
                _themePicker,
                _currentLangLabel,
                _langPicker,
                _fontSizeLabel,
                _fontSizePicker
            }
        });

        var personaPresets = new HorizontalStackLayout
        {
            Spacing = 6,
            Children =
            {
                MakePersonaChip("Balanced", "You are a concise, precise research assistant. Use clean Markdown."),
                MakePersonaChip("Academic Reviewer", "You are a rigorous peer reviewer. Critically evaluate methodology, evidence strength, and limitations. Cite sources strictly."),
                MakePersonaChip("Concise Bullets", "Respond only in tight, scannable bullet points with key takeaways and equations."),
                MakePersonaChip("Step-by-Step Tutor", "Explain complex concepts step-by-step with clear intuition before formal definitions.")
            }
        };

        var personaCard = MakeSectionCard(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                new Label { Text = _loc["Settings_SystemPrompt"], FontSize = 15, FontAttributes = FontAttributes.Bold },
                new ScrollView { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never, HeightRequest = 36, Content = personaPresets },
                _systemPromptEditor,
                new HorizontalStackLayout { Spacing = 8, Children = { _saveSystemPromptBtn, _systemPromptStatusLabel } }
            }
        });

        var maintenanceCard = MakeSectionCard(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                new Label { Text = _loc["Settings_Maintenance"], FontSize = 15, FontAttributes = FontAttributes.Bold },
                _dbSizeLabel,
                _compactDbBtn
            }
        });

        var updatesCard = MakeSectionCard(new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                _updatesHeader,
                new Label { Text = $"Installed Version: v{AppInfo.Current.VersionString}", FontSize = 12 },
                _updateStatusLabel,
                _updateProgressBar,
                _updateTipLabel,
                new HorizontalStackLayout { Spacing = 8, Children = { _checkUpdateBtn, _installUpdateBtn } }
            }
        });
        _updateTipLabel.SetDynamicResource(Label.TextColorProperty, "AccentColor");

        _limitsEstimateLabel.SetDynamicResource(Label.TextColorProperty, "AccentColor");
        _saveLimitsBtn.Clicked += async (_, _) => await SaveLimitsAsync();

        var ecoBtn = MakeLimitPresetBtn("Eco (Low Cost)", 4000, 3, 600, 5);
        var balBtn = MakeLimitPresetBtn("Balanced", 8000, 6, 1000, 8);
        var deepBtn = MakeLimitPresetBtn("Deep Context", 24000, 12, 2000, 16);

        var limitsPresetsScroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            HeightRequest = 38,
            Content = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center, Children = { ecoBtn, balBtn, deepBtn } }
        };

        var skipRow = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8
        };
        skipRow.Add(new Label { Text = "Skip doc context on short greetings (hi, ok, thanks)", FontSize = 12, VerticalOptions = LayoutOptions.Center }, 0, 0);
        skipRow.Add(_skipGreetingsSwitch, 1, 0);

        var limitsCard = MakeSectionCard(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                new Label { Text = "Context & History Limits", FontSize = 16, FontAttributes = FontAttributes.Bold },
                limitsPresetsScroll,
                MakeLabeledRow("Context Budget (chars):", _maxContextCharsEntry),
                MakeLabeledRow("Chat History Turns:", _maxHistoryTurnsEntry),
                MakeLabeledRow("Max Chars / Past Msg:", _maxHistoryMsgCharsEntry),
                MakeLabeledRow("Max Retrieved Chunks:", _maxChunksEntry),
                skipRow,
                _limitsEstimateLabel,
                _saveLimitsBtn
            }
        });

        _statsBody.Children.Add(_statsSummaryLabel);
        _statsBody.Children.Add(new HorizontalStackLayout { Spacing = 8, Children = { _refreshStatsBtn, _resetStatsBtn } });

        var statsHeaderRow = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8
        };
        statsHeaderRow.Add(new Label { Text = "Advanced: AI Usage Stats", FontSize = 15, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center }, 0, 0);
        statsHeaderRow.Add(_showStatsSwitch, 1, 0);

        var advancedCard = MakeSectionCard(new VerticalStackLayout
        {
            Spacing = 8,
            Children = { statsHeaderRow, _statsBody }
        });

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(14),
                Spacing = 12,
                MaximumWidthRequest = 860,
                HorizontalOptions = LayoutOptions.Fill,
                Children = { providersCard, limitsCard, personaCard, appearanceCard, updatesCard, maintenanceCard, advancedCard }
            }
        };

        _pluginHost.PluginsChanged += () => MainThread.BeginInvokeOnMainThread(RefreshAppearancePickers);
        _loc.PropertyChanged += (_, _) => MainThread.BeginInvokeOnMainThread(ApplyLocalization);
        ApplyLocalization();
    }

    private static Border MakeSectionCard(View inner)
    {
        var card = new Border { StrokeShape = new RoundRectangle { CornerRadius = 12 }, StrokeThickness = 1, Padding = new Thickness(14), Content = inner };
        card.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceColor");
        card.SetDynamicResource(Border.StrokeProperty, "BorderColor");
        return card;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        RefreshAppearancePickers();
        await RefreshSavedProfilesAsync();
        await LoadLimitsUiAsync();
    }

    private Button MakePersonaChip(string label, string promptText)
    {
        var btn = new Button { Text = label, FontSize = 11, Padding = new Thickness(9, 4), CornerRadius = 10 };
        btn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        btn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        btn.Clicked += (_, _) => _systemPromptEditor.Text = promptText;
        return btn;
    }

    private Button MakeLimitPresetBtn(string label, int ctxChars, int turns, int msgChars, int chunks)
    {
        var btn = new Button { Text = label, FontSize = 11, Padding = new Thickness(9, 4), CornerRadius = 10 };
        btn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        btn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        btn.Clicked += (_, _) =>
        {
            _maxContextCharsEntry.Text = ctxChars.ToString();
            _maxHistoryTurnsEntry.Text = turns.ToString();
            _maxHistoryMsgCharsEntry.Text = msgChars.ToString();
            _maxChunksEntry.Text = chunks.ToString();
            UpdateLimitsEstimateLabel();
        };
        return btn;
    }

    private static Grid MakeLabeledRow(string labelText, View input)
    {
        var g = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(110)],
            ColumnSpacing = 8
        };
        g.Add(new Label { Text = labelText, FontSize = 12.5, VerticalOptions = LayoutOptions.Center }, 0, 0);
        g.Add(input, 1, 0);
        return g;
    }

    private async Task LoadLimitsUiAsync()
    {
        var cfg = await AiLimitsConfig.LoadAsync(_db);
        var showStats = (await _db.GetSettingAsync("ui.show_ai_stats")) == "1";
        var savedPersona = await _db.GetSettingAsync("ai.system_prompt") ?? "";

        _suppressPickerEvents = true;
        try
        {
            _maxContextCharsEntry.Text = cfg.MaxContextChars.ToString();
            _maxHistoryTurnsEntry.Text = cfg.MaxHistoryTurns.ToString();
            _maxHistoryMsgCharsEntry.Text = cfg.MaxCharsPerHistoryMessage.ToString();
            _maxChunksEntry.Text = cfg.MaxChunksRetrieved.ToString();
            _skipGreetingsSwitch.IsToggled = cfg.SkipContextOnGreetings;
            _showStatsSwitch.IsToggled = showStats;
            _statsBody.IsVisible = showStats;
            _systemPromptEditor.Text = savedPersona;
            _fontSizePicker.SelectedIndex = _theme.FontScale <= 0.95 ? 0 : (_theme.FontScale >= 1.10 ? 2 : 1);
            _fontSizeLabel.Text = _loc["Settings_FontSize"];
            _dbSizeLabel.Text = $"Local database size: {_db.GetDatabaseSizeBytes() / 1024.0:F0} KB (SQLite + FTS5)";
        }
        finally { _suppressPickerEvents = false; }

        if (showStats) await RefreshAiStatsAsync();
        UpdateLimitsEstimateLabel();
    }

    private void UpdateLimitsEstimateLabel()
    {
        var ctx = int.TryParse(_maxContextCharsEntry.Text, out var c) ? Math.Clamp(c, 1000, 120000) : 6000;
        var turns = int.TryParse(_maxHistoryTurnsEntry.Text, out var t) ? Math.Clamp(t, 0, 50) : 4;
        var msgC = int.TryParse(_maxHistoryMsgCharsEntry.Text, out var m) ? Math.Clamp(m, 150, 12000) : 900;
        _limitsEstimateLabel.Text = $"Est. max prompt budget: ~{ctx / 4:N0} context tokens + up to ~{(turns * msgC) / 4:N0} history tokens";
    }

    private async Task SaveLimitsAsync()
    {
        var cfg = new AiLimitsConfig
        {
            MaxContextChars = int.TryParse(_maxContextCharsEntry.Text, out var c) ? c : 6000,
            MaxHistoryTurns = int.TryParse(_maxHistoryTurnsEntry.Text, out var t) ? t : 4,
            MaxCharsPerHistoryMessage = int.TryParse(_maxHistoryMsgCharsEntry.Text, out var m) ? m : 900,
            MaxChunksRetrieved = int.TryParse(_maxChunksEntry.Text, out var ch) ? ch : 8,
            SkipContextOnGreetings = _skipGreetingsSwitch.IsToggled
        };
        await cfg.SaveAsync(_db);
        await LoadLimitsUiAsync();
        _limitsEstimateLabel.Text = $"✓ Saved! {_limitsEstimateLabel.Text}";
    }

    private void ApplyLocalization()
    {
        FlowDirection = _loc.FlowDirection;
        Title = _loc["Nav_Settings"];
        _providersHeader.Text = _loc["Settings_Providers"];
        _appearanceHeader.Text = _loc["Settings_Appearance"];
        _saveProviderBtn.Text = _loc["Settings_Save"];
        _testProviderBtn.Text = _loc["Settings_Test"];
        _nameEntry.Placeholder = "Profile Name";
        _urlEntry.Placeholder = "Base URL (e.g. http://localhost:11434 or https://api.openai.com/v1)";
        _modelEntry.Placeholder = "Model ID (e.g. llama3.2, gemini-2.5-flash, deepseek-chat)";
        _apiKeyEntry.Placeholder = "API Key (leave empty for local Ollama/LM Studio)";
        RefreshAppearancePickers();
    }

    private void RefreshAppearancePickers()
    {
        _suppressPickerEvents = true;
        try
        {
            _availableThemes = _theme.GetAvailableThemes().ToList();
            _themePicker.ItemsSource = _availableThemes.Select(t => t.FallbackName).ToList();
            var tIdx = _availableThemes.FindIndex(t => t.Id == _theme.CurrentTheme.Id);
            if (tIdx >= 0) _themePicker.SelectedIndex = tIdx;
            _currentThemeLabel.Text = $"Active Theme: {_theme.CurrentTheme.FallbackName}";

            var lIdx = -1;
            for (int i = 0; i < _loc.SupportedLanguages.Count; i++)
            {
                if (_loc.SupportedLanguages[i].Code.Equals(_loc.CurrentCulture, StringComparison.OrdinalIgnoreCase))
                {
                    lIdx = i;
                    break;
                }
            }
            if (lIdx >= 0)
            {
                _langPicker.SelectedIndex = lIdx;
                _currentLangLabel.Text = $"Active Language: {_loc.SupportedLanguages[lIdx].DisplayName}";
            }
        }
        finally
        {
            _suppressPickerEvents = false;
        }
    }

    private async Task RefreshSavedProfilesAsync()
    {
        var profiles = await Task.Run(() => _db.GetProviderProfilesAsync());
        _savedProfilesList.Children.Clear();
        foreach (var p in profiles)
        {
            var card = new Border { StrokeShape = new RoundRectangle { CornerRadius = 10 }, StrokeThickness = 1, Padding = new Thickness(10) };
            card.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceElevatedColor");
            card.SetDynamicResource(Border.StrokeProperty, "BorderColor");

            var lbl = new Label { Text = $"{(p.IsDefault ? "★ " : "")}{p.Name} · {p.Model}\n{p.BaseUrl}", FontSize = 12, VerticalOptions = LayoutOptions.Center };

            var editBtn = new Button { Text = "Edit", FontSize = 11, Padding = new Thickness(8, 4), CornerRadius = 6 };
            editBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceColor");
            editBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
            editBtn.Clicked += (_, _) => BeginEditProfile(p);

            var setDefBtn = new Button { Text = _loc["Settings_SetDefault"], FontSize = 11, Padding = new Thickness(8, 4), CornerRadius = 6 };
            setDefBtn.Clicked += async (_, _) =>
            {
                p.IsDefault = true;
                await _db.UpsertProviderProfileAsync(p);
                _state.ActiveProfile = p;
                _state.Notify();
                await RefreshSavedProfilesAsync();
            };

            var delBtn = new Button { Text = "✕", FontSize = 11, Padding = new Thickness(8, 4), CornerRadius = 6 };
            delBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceColor");
            delBtn.SetDynamicResource(Button.TextColorProperty, "ErrorColor");
            delBtn.Clicked += async (_, _) =>
            {
                var confirm = await DisplayAlertAsync("Remove AI Connector", $"Delete '{p.Name} ({p.Model})'?", "Delete", "Cancel");
                if (!confirm) return;
                await _db.DeleteProviderProfileAsync(p.Id);
                if (_editingProfileId == p.Id) CancelEdit();
                if (_state.ActiveProfile?.Id == p.Id)
                {
                    var remaining = await _db.GetProviderProfilesAsync();
                    _state.ActiveProfile = remaining.FirstOrDefault();
                }
                _state.Notify();
                await RefreshSavedProfilesAsync();
            };

            var row = new Grid
            {
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
                ColumnSpacing = 6
            };
            row.Add(lbl, 0, 0);
            row.Add(editBtn, 1, 0);
            row.Add(setDefBtn, 2, 0);
            row.Add(delBtn, 3, 0);
            card.Content = row;
            _savedProfilesList.Children.Add(card);
        }
    }

    private void BeginEditProfile(AiProviderProfile p)
    {
        _editingProfileId = p.Id;
        _selectedKind = p.Kind;
        var kinds = Enum.GetValues<AiProviderKind>();
        var idx = Array.IndexOf(kinds, p.Kind);
        if (idx >= 0) _presetPicker.SelectedIndex = idx;
        _nameEntry.Text = p.Name;
        _urlEntry.Text = p.BaseUrl;
        _modelEntry.Text = p.Model;
        _apiKeyEntry.Text = p.ApiKey;
        _formModeLabel.Text = $"Editing: {p.Name}";
        _cancelEditBtn.IsVisible = true;
        _testStatusLabel.Text = "Edit fields or API key above, then click Save.";
    }

    private void CancelEdit()
    {
        _editingProfileId = null;
        _formModeLabel.Text = "Add New AI Connector";
        _cancelEditBtn.IsVisible = false;
        _apiKeyEntry.Text = string.Empty;
    }

    private AiProviderProfile BuildDraftProfile() => new()
    {
        Id = _editingProfileId ?? Guid.NewGuid().ToString("N"),
        Name = string.IsNullOrWhiteSpace(_nameEntry.Text) ? _selectedKind.ToString() : _nameEntry.Text.Trim(),
        Kind = _selectedKind,
        BaseUrl = _urlEntry.Text?.Trim() ?? "",
        Model = _modelEntry.Text?.Trim() ?? "",
        ApiKey = _apiKeyEntry.Text?.Trim() ?? "",
        IsDefault = true
    };

    private async Task SaveProviderAsync()
    {
        var profile = BuildDraftProfile();
        var wasEditing = _editingProfileId is not null;
        await _db.UpsertProviderProfileAsync(profile);
        _state.ActiveProfile = profile;
        _state.Notify();
        CancelEdit();
        _testStatusLabel.Text = wasEditing ? $"✓ Updated '{profile.Name}'." : $"✓ Saved '{profile.Name}'.";
        await RefreshSavedProfilesAsync();
    }

    private async Task TestProviderAsync()
    {
        var draft = BuildDraftProfile();
        var validation = FriendlyErrorHelper.ValidateProfileBeforeRequest(draft);
        if (validation is not null)
        {
            _testStatusLabel.Text = $"⚠️ {validation}";
            return;
        }
        _testStatusLabel.Text = $"Testing {draft.Model}...";
        try
        {
            var (ok, msg) = await _ai.TestConnectionAsync(draft);
            _testStatusLabel.Text = ok ? $"✓ {msg}" : $"✕ {msg}";
        }
        catch (Exception ex)
        {
            _testStatusLabel.Text = $"✕ {FriendlyErrorHelper.FormatAiError(ex, draft)}";
        }
    }

    private async Task CheckForUpdatesAsync()
    {
        _updateStatusLabel.Text = "Checking GitHub Releases...";
        _installUpdateBtn.IsVisible = false;
        try
        {
            _latestUpdate = await _updater.CheckForUpdateAsync(AppInfo.Current.VersionString);
            if (_latestUpdate.UpdateAvailable)
            {
                _updateStatusLabel.Text = $"🎉 Update available: v{_latestUpdate.LatestVersion} ({_latestUpdate.ReleaseTitle})";
                _installUpdateBtn.IsVisible = true;
            }
            else
            {
                _updateStatusLabel.Text = $"✓ You're up to date (v{_latestUpdate.CurrentVersion}).";
            }
        }
        catch (Exception ex)
        {
            _updateStatusLabel.Text = $"⚠️ Could not check for updates: {ex.Message}";
        }
    }

    private async Task DownloadAndInstallUpdateAsync()
    {
        if (_latestUpdate is null) return;

        var useWindowsPatch = DeviceInfo.Platform == DevicePlatform.WinUI && !string.IsNullOrWhiteSpace(_latestUpdate.WindowsPatchZipUrl);
        var url = DeviceInfo.Platform == DevicePlatform.WinUI
            ? (_latestUpdate.WindowsPatchZipUrl ?? _latestUpdate.WindowsSetupUrl)
            : _latestUpdate.AndroidApkUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            if (!string.IsNullOrWhiteSpace(_latestUpdate.ReleasePageUrl))
                await Launcher.Default.OpenAsync(_latestUpdate.ReleasePageUrl);
            return;
        }

        try
        {
            var fileName = useWindowsPatch
                ? "MRA-Update-Patch.zip"
                : DeviceInfo.Platform == DevicePlatform.WinUI ? "MRA-Update-Setup.exe" : "MRA-Update.apk";
            var dest = System.IO.Path.Combine(FileSystem.CacheDirectory, fileName);

            _installUpdateBtn.IsEnabled = false;
            _updateProgressBar.Progress = 0;
            _updateProgressBar.IsVisible = true;
            _updateTipLabel.IsVisible = true;
            _updateTipLabel.Text = useWindowsPatch
                ? "Fast delta update: downloading only the changed app files (~1-2 MB)..."
                : UpdateTips[Random.Shared.Next(UpdateTips.Length)];

            int tipTick = 0;
            var uiProgress = new Progress<(double Progress, string Message)>(u =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    _updateProgressBar.Progress = Math.Clamp(u.Progress, 0, 1);
                    _updateStatusLabel.Text = u.Message;
                    if (++tipTick % 18 == 0)
                        _updateTipLabel.Text = UpdateTips[(tipTick / 18) % UpdateTips.Length];
                });
            });

            await _updater.DownloadInstallerAsync(url, dest, uiProgress);

            var remoteAssetName = System.IO.Path.GetFileName(new Uri(url).AbsolutePath);
            await _updater.VerifySha256IfAvailableAsync(dest, remoteAssetName, _latestUpdate.ChecksumsUrl);

            if (useWindowsPatch)
            {
                _updateStatusLabel.Text = "Applying lightweight patch — MRA will reopen automatically...";
                var installDir = AppContext.BaseDirectory.TrimEnd('\\', '/');
                var exePath = System.IO.Path.Combine(installDir, "MRA.App.exe");
                var scriptPath = System.IO.Path.Combine(FileSystem.CacheDirectory, $"mra_patch_{Guid.NewGuid():N}.ps1");
                static string PsQuote(string s) => "'" + s.Replace("'", "''") + "'";
                var script = $$"""
                Start-Sleep -Seconds 2
                Expand-Archive -LiteralPath {{PsQuote(dest)}} -DestinationPath {{PsQuote(installDir)}} -Force
                Start-Process -FilePath {{PsQuote(exePath)}}
                Remove-Item -LiteralPath {{PsQuote(dest)}} -ErrorAction SilentlyContinue
                Remove-Item -LiteralPath {{PsQuote(scriptPath)}} -ErrorAction SilentlyContinue
                """;
                await File.WriteAllTextAsync(scriptPath, script);
                Process.Start(new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                    UseShellExecute = true
                });
                Application.Current?.Quit();
            }
            else if (DeviceInfo.Platform == DevicePlatform.WinUI)
            {
                _updateStatusLabel.Text = "Installing update silently — MRA will reopen automatically...";
                Process.Start(new ProcessStartInfo
                {
                    FileName = dest,
                    Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS",
                    UseShellExecute = true
                });
                Application.Current?.Quit();
            }
            else
            {
                await Launcher.Default.OpenAsync(new OpenFileRequest { File = new ReadOnlyFile(dest) });
            }
        }
        catch (Exception ex)
        {
            _updateProgressBar.IsVisible = false;
            _updateTipLabel.IsVisible = false;
            _installUpdateBtn.IsEnabled = true;
            await DisplayAlertAsync("Update Error", $"Could not install update automatically: {ex.Message}", _loc["Common_Close"]);
        }
    }

    private async Task RefreshAiStatsAsync()
    {
        var rows = await Task.Run(() => _db.GetAiUsageSummaryAsync());
        if (rows.Count == 0)
        {
            _statsSummaryLabel.Text = "No AI requests recorded yet. Send a chat message or run an analysis to see token & latency stats.";
            return;
        }

        var totalCalls = rows.Sum(r => r.Calls);
        var totalOk = rows.Sum(r => r.SuccessCalls);
        var totalIn = rows.Sum(r => r.InputTokens);
        var totalOut = rows.Sum(r => r.OutputTokens);
        var avgMs = rows.Average(r => r.AvgLatencyMs);

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Total Calls: {totalCalls} ({totalOk} succeeded) · Avg Latency: {avgMs:F0} ms");
        sb.AppendLine($"Est. Tokens: {totalIn:N0} in / {totalOut:N0} out (~{(totalIn + totalOut):N0} total)\n");
        foreach (var r in rows)
            sb.AppendLine($"• {r.Model}: {r.Calls} calls · ~{(r.InputTokens + r.OutputTokens):N0} tokens · avg {r.AvgLatencyMs:F0} ms");

        _statsSummaryLabel.Text = sb.ToString().TrimEnd();
    }
}
