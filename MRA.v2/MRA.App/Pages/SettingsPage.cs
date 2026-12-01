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
    private readonly Label _currentLangLabel = new() { FontSize = 12 };
    private readonly Label _currentThemeLabel = new() { FontSize = 12 };

    private readonly Label _updateStatusLabel = new() { FontSize = 12 };
    private readonly Button _checkUpdateBtn = new() { Text = "Check for Updates", FontSize = 12, Padding = new Thickness(12, 8) };
    private readonly Button _installUpdateBtn = new() { Text = "Download & Install Update", FontSize = 12, Padding = new Thickness(12, 8), IsVisible = false };

    private readonly Label _providersHeader = new() { FontSize = 16, FontAttributes = FontAttributes.Bold };
    private readonly Label _appearanceHeader = new() { FontSize = 16, FontAttributes = FontAttributes.Bold };
    private readonly Label _updatesHeader = new() { Text = "App Updates", FontSize = 16, FontAttributes = FontAttributes.Bold };

    private List<ThemePalette> _availableThemes = [];
    private AiProviderKind _selectedKind = AiProviderKind.Ollama;
    private AppUpdateInfo? _latestUpdate;
    private bool _suppressPickerEvents;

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

        var providersCard = MakeSectionCard(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                _providersHeader,
                _savedProfilesList,
                new Label { Text = "Add / Configure Provider", FontSize = 13, FontAttributes = FontAttributes.Bold, Margin = new Thickness(0, 8, 0, 0) },
                _presetPicker,
                _nameEntry,
                _urlEntry,
                _modelEntry,
                _apiKeyEntry,
                new HorizontalStackLayout { Spacing = 8, Children = { _saveProviderBtn, _testProviderBtn } },
                _testStatusLabel
            }
        });

        var appearanceCard = MakeSectionCard(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                _appearanceHeader,
                _currentThemeLabel,
                _themePicker,
                _currentLangLabel,
                _langPicker
            }
        });

        var updatesCard = MakeSectionCard(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                _updatesHeader,
                new Label { Text = $"Installed Version: v{AppInfo.Current.VersionString}", FontSize = 12 },
                _updateStatusLabel,
                new HorizontalStackLayout { Spacing = 8, Children = { _checkUpdateBtn, _installUpdateBtn } }
            }
        });

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(14),
                Spacing = 14,
                Children = { providersCard, appearanceCard, updatesCard }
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
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
                ColumnSpacing = 6
            };
            row.Add(lbl, 0, 0);
            row.Add(setDefBtn, 1, 0);
            row.Add(delBtn, 2, 0);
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
        _testStatusLabel.Text = $"✓ Saved '{profile.Name}'.";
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

        var url = DeviceInfo.Platform == DevicePlatform.WinUI ? _latestUpdate.WindowsSetupUrl : _latestUpdate.AndroidApkUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            if (!string.IsNullOrWhiteSpace(_latestUpdate.ReleasePageUrl))
                await Launcher.Default.OpenAsync(_latestUpdate.ReleasePageUrl);
            return;
        }

        try
        {
            var fileName = DeviceInfo.Platform == DevicePlatform.WinUI ? "MRA-Update-Setup.exe" : "MRA-Update.apk";
            var dest = System.IO.Path.Combine(FileSystem.CacheDirectory, fileName);

            await _bg.EnqueueAsync(
                $"Download v{_latestUpdate.LatestVersion}",
                "Update",
                (progress, ct) => _updater.DownloadInstallerAsync(url, dest, progress, ct));

            if (DeviceInfo.Platform == DevicePlatform.WinUI)
            {
                _updateStatusLabel.Text = "Launching silent updater...";
                Process.Start(new ProcessStartInfo
                {
                    FileName = dest,
                    Arguments = "/SILENT /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS",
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
            await DisplayAlertAsync("Update Error", $"Could not install update automatically: {ex.Message}", _loc["Common_Close"]);
        }
    }
}
