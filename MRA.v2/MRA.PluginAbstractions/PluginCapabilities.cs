namespace MRA.PluginAbstractions;

public sealed record ThemePalette(
    string Id,
    string NameKey,
    string FallbackName,
    bool IsDark,
    string Background,
    string Surface,
    string SurfaceElevated,
    string Primary,
    string PrimaryText,
    string Accent,
    string TextPrimary,
    string TextSecondary,
    string Border,
    string Success,
    string Warning,
    string Error
);

public interface IThemePlugin : IMraPlugin
{
    IReadOnlyList<ThemePalette> GetThemes();
}

public sealed record MultiAiModelResponse(
    string ProfileId,
    string DisplayName,
    string Content,
    bool Success,
    string? ErrorMessage,
    TimeSpan Duration
);

public sealed record MultiAiResult(
    IReadOnlyList<MultiAiModelResponse> Responses,
    string? SynthesizedAnswer = null
);

public interface IMultiAiPlugin : IMraPlugin
{
    Task<MultiAiResult> QueryMultipleAsync(
        string prompt,
        string systemPrompt,
        IReadOnlyList<(string ProfileId, string DisplayName)> targets,
        bool synthesizeConsensus = true,
        string? synthesizerProfileId = null,
        CancellationToken ct = default);
}

public interface IAnalysisPlugin : IMraPlugin
{
    IReadOnlyList<PluginActionDescriptor> Actions { get; }

    Task<PluginExecutionResult> ExecuteAnalysisAsync(
        string actionId,
        IReadOnlyList<PluginDocumentInput> documents,
        string? userFocus = null,
        string? providerProfileId = null,
        CancellationToken ct = default);
}

public enum DiagramFormat
{
    Mermaid,
    Svg,
    OutlineMarkdown
}

public sealed record DiagramResult(
    bool Success,
    string Title,
    DiagramFormat Format,
    string DiagramCode,
    string? Summary = null,
    string? ErrorMessage = null
);

public interface IVisualizationPlugin : IMraPlugin
{
    IReadOnlyList<PluginActionDescriptor> DiagramTypes { get; }

    Task<DiagramResult> GenerateDiagramAsync(
        string diagramTypeId,
        IReadOnlyList<PluginDocumentInput> documents,
        string? topicOrPrompt = null,
        string? providerProfileId = null,
        CancellationToken ct = default);
}

public interface IResearchToolPlugin : IMraPlugin
{
    IReadOnlyList<PluginActionDescriptor> Tools { get; }

    Task<PluginExecutionResult> RunToolAsync(
        string toolId,
        IReadOnlyList<PluginDocumentInput> documents,
        string? input = null,
        CancellationToken ct = default);
}

/// <summary>
/// Optional capability for any plugin (current or future) that requires user login,
/// API keys, OAuth tokens, or custom settings. The host automatically renders a
/// unified Sign-In / Configuration modal and persists credentials securely.
/// </summary>
public interface IConfigurablePlugin : IMraPlugin
{
    string ConfigurationTitle { get; }
    string? ConfigurationSubtitle => null;
    IReadOnlyList<PluginSettingField> SettingFields { get; }
    Task<(bool IsConnected, string StatusText)> GetConnectionStatusAsync(CancellationToken ct = default);
}
