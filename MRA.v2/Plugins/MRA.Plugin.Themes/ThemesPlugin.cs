using MRA.PluginAbstractions;

namespace MRA.Plugins;

public sealed class ThemesPlugin : IThemePlugin
{
    public PluginManifest Manifest { get; } = new(
        Id: "mra.plugin.themes",
        NameKey: "Plugin_Themes_Name",
        DescriptionKey: "Plugin_Themes_Desc",
        FallbackName: "Extra Themes Pack",
        FallbackDescription: "Adds curated reading and research palettes: Sepia Academic, Midnight OLED, Solarized Paper, Forest Focus, and High Contrast.",
        Version: "2.7.0",
        Category: PluginCategory.Theme,
        IconGlyph: "◐",
        IsBuiltIn: false,
        RequiresNetwork: false,
        PrimarySlot: PluginIntegrationSlot.ThemeProvider
    );

    public Task InitializeAsync(IPluginContext context, CancellationToken ct = default) => Task.CompletedTask;
    public Task ShutdownAsync(CancellationToken ct = default) => Task.CompletedTask;

    public IReadOnlyList<ThemePalette> GetThemes() =>
    [
        new ThemePalette(
            Id: "sepia-academic",
            NameKey: "Theme_SepiaAcademic",
            FallbackName: "Sepia Academic",
            IsDark: false,
            Background: "#F5EFE6",
            Surface: "#EFE6D8",
            SurfaceElevated: "#FAF6F0",
            Primary: "#7C4D2B",
            PrimaryText: "#FFFFFF",
            Accent: "#B46A3C",
            TextPrimary: "#2D241E",
            TextSecondary: "#6B5B4D",
            Border: "#DCCEB9",
            Success: "#2F6F4E",
            Warning: "#B7791F",
            Error: "#B83227"
        ),
        new ThemePalette(
            Id: "midnight-oled",
            NameKey: "Theme_MidnightOled",
            FallbackName: "Midnight OLED",
            IsDark: true,
            Background: "#000000",
            Surface: "#0D1117",
            SurfaceElevated: "#161B22",
            Primary: "#58A6FF",
            PrimaryText: "#000000",
            Accent: "#A371F7",
            TextPrimary: "#F0F6FC",
            TextSecondary: "#8B949E",
            Border: "#21262D",
            Success: "#3FB950",
            Warning: "#D29922",
            Error: "#F85149"
        ),
        new ThemePalette(
            Id: "forest-focus",
            NameKey: "Theme_ForestFocus",
            FallbackName: "Forest Focus",
            IsDark: true,
            Background: "#0F1A17",
            Surface: "#162621",
            SurfaceElevated: "#1E332C",
            Primary: "#34D399",
            PrimaryText: "#062018",
            Accent: "#6EE7B7",
            TextPrimary: "#ECFDF5",
            TextSecondary: "#94B4A8",
            Border: "#264037",
            Success: "#34D399",
            Warning: "#FBBF24",
            Error: "#F87171"
        ),
        new ThemePalette(
            Id: "solarized-paper",
            NameKey: "Theme_SolarizedPaper",
            FallbackName: "Solarized Paper",
            IsDark: false,
            Background: "#FDF6E3",
            Surface: "#EEE8D5",
            SurfaceElevated: "#FFFDF7",
            Primary: "#268BD2",
            PrimaryText: "#FFFFFF",
            Accent: "#2AA198",
            TextPrimary: "#073642",
            TextSecondary: "#586E75",
            Border: "#D9D2BE",
            Success: "#859900",
            Warning: "#B58900",
            Error: "#DC322F"
        ),
        new ThemePalette(
            Id: "high-contrast",
            NameKey: "Theme_HighContrast",
            FallbackName: "High Contrast",
            IsDark: true,
            Background: "#000000",
            Surface: "#0A0A0A",
            SurfaceElevated: "#141414",
            Primary: "#FFD600",
            PrimaryText: "#000000",
            Accent: "#00E5FF",
            TextPrimary: "#FFFFFF",
            TextSecondary: "#D4D4D4",
            Border: "#FFFFFF",
            Success: "#00E676",
            Warning: "#FFD600",
            Error: "#FF5252"
        )
    ];
}
