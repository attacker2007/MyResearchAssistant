namespace MRA.PluginAbstractions;

public enum PluginCategory
{
    Theme,
    MultiAi,
    Analysis,
    Visualization,
    ResearchTool
}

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
    bool RequiresNetwork = false
);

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
