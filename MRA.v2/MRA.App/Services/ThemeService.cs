using MRA.Core.Plugins;
using MRA.Core.Storage;
using MRA.PluginAbstractions;

namespace MRA.App.Services;

/// <summary>
/// Manages core Light/Dark theme tokens plus optional palettes contributed by enabled IThemePlugin plugins.
/// </summary>
public sealed class ThemeService
{
    private readonly MraDatabase _db;
    private readonly PluginHost _pluginHost;

    public static readonly ThemePalette CoreLight = new(
        Id: "core-light",
        NameKey: "Theme_Light",
        FallbackName: "Light",
        IsDark: false,
        Background: "#F8FAFC",
        Surface: "#FFFFFF",
        SurfaceElevated: "#F1F5F9",
        Primary: "#2563EB",
        PrimaryText: "#FFFFFF",
        Accent: "#0369A1", // WCAG AA >= 5.9:1 on white surface
        TextPrimary: "#0F172A",
        TextSecondary: "#475569",
        Border: "#E2E8F0",
        Success: "#16A34A",
        Warning: "#D97706",
        Error: "#DC2626"
    );

    public static readonly ThemePalette CoreDark = new(
        Id: "core-dark",
        NameKey: "Theme_Dark",
        FallbackName: "Dark",
        IsDark: true,
        Background: "#0B1120",
        Surface: "#111827",
        SurfaceElevated: "#1E293B",
        Primary: "#3B82F6",
        PrimaryText: "#FFFFFF",
        Accent: "#38BDF8",
        TextPrimary: "#F8FAFC",
        TextSecondary: "#94A3B8",
        Border: "#1F2937",
        Success: "#22C55E",
        Warning: "#F59E0B",
        Error: "#EF4444"
    );

    public ThemePalette CurrentTheme { get; private set; } = CoreDark;
    public double FontScale { get; private set; } = 1.0;
    public event Action<ThemePalette>? ThemeChanged;
    public event Action<double>? FontScaleChanged;

    public ThemeService(MraDatabase db, PluginHost pluginHost)
    {
        _db = db;
        _pluginHost = pluginHost;
    }

    public IReadOnlyList<ThemePalette> GetAvailableThemes()
    {
        var list = new List<ThemePalette> { CoreLight, CoreDark };
        foreach (var themePlugin in _pluginHost.GetEnabledCapabilities<IThemePlugin>())
            list.AddRange(themePlugin.GetThemes());
        return list;
    }

    public async Task RestoreSavedThemeAsync()
    {
        var savedId = await _db.GetSettingAsync("app.theme") ?? CoreDark.Id;
        var match = GetAvailableThemes().FirstOrDefault(t => t.Id == savedId) ?? CoreDark;
        ApplyTheme(match);

        var scaleStr = await _db.GetSettingAsync("ui.font_scale");
        if (double.TryParse(scaleStr, System.Globalization.CultureInfo.InvariantCulture, out var sc))
            FontScale = Math.Clamp(sc, 0.85, 1.3);
    }

    public async Task SetFontScaleAsync(double scale)
    {
        FontScale = Math.Clamp(scale, 0.85, 1.3);
        await _db.SetSettingAsync("ui.font_scale", FontScale.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        FontScaleChanged?.Invoke(FontScale);
    }

    public async Task SetThemeAsync(string themeId)
    {
        var match = GetAvailableThemes().FirstOrDefault(t => t.Id == themeId) ?? CoreDark;
        ApplyTheme(match);
        await _db.SetSettingAsync("app.theme", match.Id);
    }

    public void ApplyTheme(ThemePalette palette)
    {
        CurrentTheme = palette;
        if (Application.Current is null) return;

        Application.Current.UserAppTheme = palette.IsDark ? AppTheme.Dark : AppTheme.Light;
        var res = Application.Current.Resources;
        res["BgColor"] = Color.FromArgb(palette.Background);
        res["SurfaceColor"] = Color.FromArgb(palette.Surface);
        res["SurfaceElevatedColor"] = Color.FromArgb(palette.SurfaceElevated);
        res["PrimaryColor"] = Color.FromArgb(palette.Primary);
        res["PrimaryTextColor"] = Color.FromArgb(palette.PrimaryText);
        res["AccentColor"] = Color.FromArgb(palette.Accent);
        res["TextPrimaryColor"] = Color.FromArgb(palette.TextPrimary);
        res["TextSecondaryColor"] = Color.FromArgb(palette.TextSecondary);
        res["BorderColor"] = Color.FromArgb(palette.Border);
        res["SuccessColor"] = Color.FromArgb(palette.Success);
        res["WarningColor"] = Color.FromArgb(palette.Warning);
        res["ErrorColor"] = Color.FromArgb(palette.Error);

        ThemeChanged?.Invoke(palette);
    }
}
