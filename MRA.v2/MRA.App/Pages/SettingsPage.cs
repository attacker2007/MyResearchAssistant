using Microsoft.Maui.Controls.Shapes;
using MRA.App.Services;
using MRA.Core.AI;
using MRA.Core.Errors;
using MRA.Core.Models;
using MRA.Core.Plugins;
using MRA.Core.Storage;
using MRA.PluginAbstractions;

namespace MRA.App.Pages;

public sealed class SettingsPage : ContentPage
{
    private readonly MraDatabase _db;
    private readonly IAiClient _ai;
    private readonly ThemeService _theme;
    private readonly PluginHost _pluginHost;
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
    private readonly Label _providersHeader = new() { FontSize = 16, FontAttributes = FontAttributes.Bold };
    private readonly Label _appearanceHeader = new() { FontSize = 16, FontAttributes = FontAttributes.Bold };

    private List<ThemePalette> _availableThemes = [];
    private AiProviderKind _selectedKind = AiProviderKind.Ollama;

    public SettingsPage(
        MraDatabase db,
        IAiClient ai,
        ThemeService theme,
        PluginHost pluginHost,
        AppStateService state,
        LocalizationService loc)
    {
        _db = db;
        _ai = ai;
        _theme = theme;
        _pluginHost = pluginHost;
        _state = state;
        _loc = loc;

        _testStatusLabel.SetDynamicResource(Label.TextColorProperty, "AccentColor");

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

        _themePicker.SelectedIndexChanged += async (_, _) =>
        {
            if (_themePicker.SelectedIndex >= 0 && _themePicker.SelectedIndex < _availableThemes.Count)
                await _theme.SetThemeAsync(_availableThemes[_themePicker.SelectedIndex].Id);
        };

        _langPicker.ItemsSource = _loc.SupportedLanguages.Select(l => l.DisplayName).ToList();
        _langPicker.SelectedIndexChanged += async (_, _) =>
        {
            if (_langPicker.SelectedIndex >= 0 && _langPicker.SelectedIndex < _loc.SupportedLanguages.Count)
            {
                var code = _loc.SupportedLanguages[_langPicker.SelectedIndex].Code;
                _loc.SetCulture(code);
                await _db.SetSettingAsync("app.language", code);
            }
        };

        var actionRow = new HorizontalStackLayout { Spacing = 8, Children = { _saveProviderBtn, _testProviderBtn } };

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(14),
                Spacing = 12,
                Children =
                {
                    _providersHeader,
                    _presetPicker,
                    _nameEntry,
                    _urlEntry,
                    _modelEntry,
                    _apiKeyEntry,
                    actionRow,
                    _testStatusLabel,
                    _savedProfilesList,
                    new BoxView { HeightRequest = 1, Margin = new Thickness(0, 8) },
                    _appearanceHeader,
                    _themePicker,
                    _langPicker
                }
            }
        };

        _pluginHost.PluginsChanged += () => MainThread.BeginInvokeOnMainThread(RefreshThemes);
        _loc.PropertyChanged += (_, _) => MainThread.BeginInvokeOnMainThread(ApplyLocalization);
        ApplyLocalization();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        RefreshThemes();
        await RefreshSavedProfilesAsync();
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
    }

    private void RefreshThemes()
    {
        _availableThemes = _theme.GetAvailableThemes().ToList();
        _themePicker.ItemsSource = _availableThemes.Select(t => t.FallbackName).ToList();
        var idx = _availableThemes.FindIndex(t => t.Id == _theme.CurrentTheme.Id);
        if (idx >= 0) _themePicker.SelectedIndex = idx;
    }

    private async Task RefreshSavedProfilesAsync()
    {
        var profiles = await _db.GetProviderProfilesAsync();
        _savedProfilesList.Children.Clear();
        foreach (var p in profiles)
        {
            var card = new Border { StrokeShape = new RoundRectangle { CornerRadius = 10 }, StrokeThickness = 1, Padding = new Thickness(10) };
            card.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceColor");
            card.SetDynamicResource(Border.StrokeProperty, "BorderColor");

            var lbl = new Label { Text = $"{(p.IsDefault ? "★ " : "")}{p.Name} · {p.Model} ({p.BaseUrl})", FontSize = 12 };
            var setDefBtn = new Button { Text = _loc["Settings_SetDefault"], FontSize = 11, Padding = new Thickness(8, 4) };
            setDefBtn.Clicked += async (_, _) =>
            {
                p.IsDefault = true;
                await _db.UpsertProviderProfileAsync(p);
                _state.ActiveProfile = p;
                _state.Notify();
                await RefreshSavedProfilesAsync();
            };

            var row = new Grid
            {
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                ColumnSpacing = 8
            };
            row.Add(lbl, 0, 0);
            row.Add(setDefBtn, 1, 0);
            card.Content = row;
            _savedProfilesList.Children.Add(card);
        }
    }

    private AiProviderProfile BuildDraftProfile() => new()
    {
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
        await _db.UpsertProviderProfileAsync(profile);
        _state.ActiveProfile = profile;
        _state.Notify();
        _testStatusLabel.Text = $"Saved '{profile.Name}'.";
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
        _testStatusLabel.Text = _loc["Common_Loading"];
        try
        {
            var (ok, msg) = await _ai.TestConnectionAsync(draft);
            _testStatusLabel.Text = ok ? $"✓ {msg}" : $"⚠️ {FriendlyErrorHelper.FormatAiError(new Exception(msg), draft)}";
        }
        catch (Exception ex)
        {
            _testStatusLabel.Text = $"⚠️ {FriendlyErrorHelper.FormatAiError(ex, draft)}";
        }
    }
}
