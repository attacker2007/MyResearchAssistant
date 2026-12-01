namespace MRA.PluginAbstractions;

public enum PluginCategory
{
    Theme,
    MultiAi,
    Analysis,
    Visualization,
    ResearchTool
}

public enum PluginIntegrationSlot
{
    ChatToolbar,
    DocumentsToolbar,
    DocumentCardAction,
    ThemeProvider,
    SettingsAndTools
}

public sealed record PluginSettingField(
    string Key,
    string Label,
    string Placeholder = "",
    bool IsSecret = false,
    string? HelpText = null,
    string? HelpUrl = null,
    string? DefaultValue = null
);

public sealed record PluginManifest(
    string Id,
    string NameKey,
    string DescriptionKey,
    string FallbackName,
    string FallbackDescription,
    string Version,
    PluginCategory Category,
    string Author = "MRA",
    string IconGlyph = "⚡",
    bool IsBuiltIn = true,
    bool RequiresNetwork = false,
    PluginIntegrationSlot PrimarySlot = PluginIntegrationSlot.ChatToolbar
)
{
    // Binary backward-compatible constructor for v2.0–v2.6 plugin DLLs
    public PluginManifest(
        string Id,
        string NameKey,
        string DescriptionKey,
        string FallbackName,
        string FallbackDescription,
        string Version,
        PluginCategory Category,
        string Author,
        string IconGlyph,
        bool IsBuiltIn,
        bool RequiresNetwork)
        : this(Id, NameKey, DescriptionKey, FallbackName, FallbackDescription, Version, Category,
            Author, IconGlyph, IsBuiltIn, RequiresNetwork,
            ResolveLegacySlot(Id, Category))
    {
    }

    private static PluginIntegrationSlot ResolveLegacySlot(string id, PluginCategory category)
    {
        if (category == PluginCategory.Theme) return PluginIntegrationSlot.ThemeProvider;
        if (id.Equals("mra.plugin.refmanagers", StringComparison.OrdinalIgnoreCase)) return PluginIntegrationSlot.DocumentsToolbar;
        if (id.Equals("mra.plugin.pdfreader", StringComparison.OrdinalIgnoreCase) ||
            id.Equals("mra.plugin.webviewer", StringComparison.OrdinalIgnoreCase)) return PluginIntegrationSlot.DocumentCardAction;
        return PluginIntegrationSlot.ChatToolbar;
    }
}

public sealed record PluginActionDescriptor(
    string ActionId,
    string TitleKey,
    string FallbackTitle,
    string DescriptionKey,
    string FallbackDescription,
    string IconGlyph = "✦",
    bool RequiresDocuments = false
);

public sealed record PluginDocumentInput(
    string Id,
    string Title,
    string Authors,
    int? Year,
    string Content,
    string? Doi = null,
    string? SourceUrl = null
);

public sealed record PluginExecutionResult(
    bool Success,
    string Title,
    string ContentMarkdown,
    string? ErrorMessage = null,
    IReadOnlyDictionary<string, string>? Metadata = null
);
