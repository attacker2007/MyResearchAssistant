using System.Text.RegularExpressions;
using Microsoft.Maui.Controls.Shapes;
using MRA.Core.Models;
using MRA.PluginAbstractions;

namespace MRA.App.Pages;

/// <summary>
/// Integrated PDF Reader & Annotator modal unlocked by the PDF Reader plugin.
/// </summary>
public sealed class PdfReaderModalPage : ContentPage
{
    private readonly ResearchDocument _doc;
    private readonly IResearchToolPlugin _pdfPlugin;
    private readonly List<string> _pages;
    private int _pageIndex;

    private readonly Label _pageHeader = new() { FontSize = 13, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
    private readonly Editor _pageReader = new() { IsReadOnly = true, FontSize = 14, AutoSize = EditorAutoSizeOption.Disabled };
    private readonly Picker _tagPicker = new() { WidthRequest = 115 };
    private readonly Entry _noteEntry = new() { Placeholder = "Add highlight or annotation for this page..." };
    private readonly Label _annotationsView = new() { FontSize = 12, LineBreakMode = LineBreakMode.WordWrap };

    public PdfReaderModalPage(ResearchDocument doc, IResearchToolPlugin pdfPlugin)
    {
        _doc = doc;
        _pdfPlugin = pdfPlugin;
        Title = doc.Title;

        var raw = string.IsNullOrWhiteSpace(doc.FullText) ? doc.Abstract : doc.FullText;
        _pages = Regex.Split(raw ?? "", @"(?=\[Page \d+\])")
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .ToList();
        if (_pages.Count == 0) _pages = ["(No readable text extracted from this document.)"];

        _tagPicker.ItemsSource = new List<string> { "Highlight", "Important", "Method", "Question", "Quote" };
        _tagPicker.SelectedIndex = 0;

        var closeBtn = new Button { Text = "✕ Close", FontSize = 12, Padding = new Thickness(10, 5) };
        closeBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        closeBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        closeBtn.Clicked += async (_, _) => await Navigation.PopModalAsync();

        var prevBtn = new Button { Text = "← Prev", FontSize = 12, Padding = new Thickness(10, 5) };
        prevBtn.Clicked += (_, _) => { if (_pageIndex > 0) { _pageIndex--; RenderPage(); } };

        var nextBtn = new Button { Text = "Next →", FontSize = 12, Padding = new Thickness(10, 5) };
        nextBtn.Clicked += (_, _) => { if (_pageIndex < _pages.Count - 1) { _pageIndex++; RenderPage(); } };

        var extBtn = new Button { Text = "Open File", FontSize = 12, Padding = new Thickness(10, 5), IsVisible = !string.IsNullOrWhiteSpace(doc.FilePath) && File.Exists(doc.FilePath) };
        extBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        extBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        extBtn.Clicked += async (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(doc.FilePath) && File.Exists(doc.FilePath))
                await Launcher.Default.OpenAsync(new OpenFileRequest { File = new ReadOnlyFile(doc.FilePath) });
        };

        var topBar = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 6
        };
        topBar.Add(prevBtn, 0, 0);
        topBar.Add(nextBtn, 1, 0);
        topBar.Add(_pageHeader, 2, 0);
        topBar.Add(extBtn, 3, 0);
        topBar.Add(closeBtn, 4, 0);

        var saveNoteBtn = new Button { Text = "Save Note", FontSize = 12, Padding = new Thickness(10, 6) };
        saveNoteBtn.Clicked += async (_, _) => await SaveAnnotationAsync();

        var copyNotesBtn = new Button { Text = "Copy Notes", FontSize = 11, Padding = new Thickness(8, 4) };
        copyNotesBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        copyNotesBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        copyNotesBtn.Clicked += async (_, _) => await Clipboard.Default.SetTextAsync(_annotationsView.Text ?? "");

        var annotateBar = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 6
        };
        annotateBar.Add(_tagPicker, 0, 0);
        annotateBar.Add(_noteEntry, 1, 0);
        annotateBar.Add(saveNoteBtn, 2, 0);

        var notesCard = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            StrokeThickness = 1,
            Padding = new Thickness(10),
            MaximumHeightRequest = 140,
            Content = new ScrollView
            {
                Content = new VerticalStackLayout
                {
                    Spacing = 4,
                    Children =
                    {
                        new HorizontalStackLayout { Spacing = 8, Children = { new Label { Text = "Annotations", FontAttributes = FontAttributes.Bold, FontSize = 12, VerticalOptions = LayoutOptions.Center }, copyNotesBtn } },
                        _annotationsView
                    }
                }
            }
        };
        notesCard.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceColor");
        notesCard.SetDynamicResource(Border.StrokeProperty, "BorderColor");

        var root = new Grid
        {
            Padding = new Thickness(14),
            RowSpacing = 8,
            RowDefinitions =
            [
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto)
            ]
        };
        root.Add(topBar, 0, 0);
        root.Add(_pageReader, 0, 1);
        root.Add(annotateBar, 0, 2);
        root.Add(notesCard, 0, 3);

        Content = root;
        RenderPage();
        _ = RefreshAnnotationsAsync();
    }

    private void RenderPage()
    {
        _pageHeader.Text = $"{_doc.Title}  ·  Page {_pageIndex + 1} / {_pages.Count}";
        _pageReader.Text = _pages[_pageIndex];
    }

    private async Task SaveAnnotationAsync()
    {
        var note = _noteEntry.Text?.Trim();
        if (string.IsNullOrWhiteSpace(note)) return;
        var tag = _tagPicker.SelectedItem?.ToString() ?? "Highlight";
        var docInput = new PluginDocumentInput(_doc.Id, _doc.Title, _doc.Authors, _doc.Year, _doc.FullText, _doc.Doi, _doc.SourceUrl);
        await _pdfPlugin.RunToolAsync("add_annotation", [docInput], $"{_pageIndex + 1}|{tag}|{note}");
        _noteEntry.Text = string.Empty;
        await RefreshAnnotationsAsync();
    }

    private async Task RefreshAnnotationsAsync()
    {
        var docInput = new PluginDocumentInput(_doc.Id, _doc.Title, _doc.Authors, _doc.Year, _doc.FullText, _doc.Doi, _doc.SourceUrl);
        var res = await _pdfPlugin.RunToolAsync("list_annotations", [docInput]);
        _annotationsView.Text = res.ContentMarkdown;
    }
}

/// <summary>
/// Integrated interactive Mermaid diagram viewer unlocked by the Mind Maps & Diagrams plugin.
/// </summary>
public sealed class DiagramViewerModalPage : ContentPage
{
    public DiagramViewerModalPage(string title, string mermaidCode, bool isDark)
    {
        Title = title;

        var webView = new WebView();
        var theme = isDark ? "dark" : "default";
        var bg = isDark ? "#0B1120" : "#F8FAFC";
        var fg = isDark ? "#F8FAFC" : "#0F172A";
        var escaped = System.Net.WebUtility.HtmlEncode(mermaidCode);

        webView.Source = new HtmlWebViewSource
        {
            Html = $$"""
            <!DOCTYPE html>
            <html>
            <head>
              <meta name="viewport" content="width=device-width, initial-scale=1.0" />
              <style>
                body { margin: 0; padding: 16px; background: {{bg}}; color: {{fg}}; font-family: system-ui, sans-serif; }
                .mermaid { display: flex; justify-content: center; }
                pre { white-space: pre-wrap; font-size: 13px; }
              </style>
              <script src="https://cdn.jsdelivr.net/npm/mermaid@11/dist/mermaid.min.js"></script>
            </head>
            <body>
              <div class="mermaid">{{escaped}}</div>
              <script>
                if (window.mermaid) {
                  mermaid.initialize({ startOnLoad: true, theme: '{{theme}}', securityLevel: 'loose' });
                }
              </script>
            </body>
            </html>
            """
        };

        var codeEditor = new Editor { Text = mermaidCode, IsReadOnly = true, IsVisible = false, FontSize = 12 };

        var toggleCodeBtn = new Button { Text = "Code", FontSize = 12, Padding = new Thickness(10, 5) };
        toggleCodeBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        toggleCodeBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        toggleCodeBtn.Clicked += (_, _) =>
        {
            codeEditor.IsVisible = !codeEditor.IsVisible;
            webView.IsVisible = !codeEditor.IsVisible;
        };

        var copyBtn = new Button { Text = "Copy Mermaid", FontSize = 12, Padding = new Thickness(10, 5) };
        copyBtn.Clicked += async (_, _) => await Clipboard.Default.SetTextAsync(mermaidCode);

        var closeBtn = new Button { Text = "✕ Close", FontSize = 12, Padding = new Thickness(10, 5) };
        closeBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        closeBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        closeBtn.Clicked += async (_, _) => await Navigation.PopModalAsync();

        var topBar = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 6
        };
        topBar.Add(new Label { Text = $"🕸️ {title}", FontAttributes = FontAttributes.Bold, FontSize = 15, VerticalOptions = LayoutOptions.Center }, 0, 0);
        topBar.Add(toggleCodeBtn, 1, 0);
        topBar.Add(copyBtn, 2, 0);
        topBar.Add(closeBtn, 3, 0);

        var root = new Grid
        {
            Padding = new Thickness(12),
            RowSpacing = 8,
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)]
        };
        root.Add(topBar, 0, 0);
        root.Add(webView, 0, 1);
        root.Add(codeEditor, 0, 1);
        Content = root;
    }
}

/// <summary>
/// Integrated Webpage Preview modal unlocked by the Webpage Renderer plugin.
/// </summary>
public sealed class WebPreviewModalPage : ContentPage
{
    public WebPreviewModalPage(string title, string url, Func<Task>? onSaveAndAttach = null)
    {
        Title = title;

        var webView = new WebView { Source = url };

        var backBtn = new Button { Text = "←", FontSize = 13, Padding = new Thickness(8, 4) };
        backBtn.Clicked += (_, _) => { if (webView.CanGoBack) webView.GoBack(); };

        var fwdBtn = new Button { Text = "→", FontSize = 13, Padding = new Thickness(8, 4) };
        fwdBtn.Clicked += (_, _) => { if (webView.CanGoForward) webView.GoForward(); };

        var extBtn = new Button { Text = "Browser", FontSize = 12, Padding = new Thickness(8, 4) };
        extBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        extBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        extBtn.Clicked += async (_, _) => await Launcher.Default.OpenAsync(url);

        var saveBtn = new Button { Text = "Save & Attach", FontSize = 12, Padding = new Thickness(8, 4), IsVisible = onSaveAndAttach is not null };
        saveBtn.Clicked += async (_, _) =>
        {
            if (onSaveAndAttach is not null) await onSaveAndAttach();
            await Navigation.PopModalAsync();
        };

        var closeBtn = new Button { Text = "✕", FontSize = 12, Padding = new Thickness(8, 4) };
        closeBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        closeBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        closeBtn.Clicked += async (_, _) => await Navigation.PopModalAsync();

        var urlLbl = new Label { Text = url, FontSize = 11, LineBreakMode = LineBreakMode.TailTruncation, VerticalOptions = LayoutOptions.Center };
        urlLbl.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");

        var topBar = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 6
        };
        topBar.Add(backBtn, 0, 0);
        topBar.Add(fwdBtn, 1, 0);
        topBar.Add(urlLbl, 2, 0);
        topBar.Add(saveBtn, 3, 0);
        topBar.Add(extBtn, 4, 0);
        topBar.Add(closeBtn, 5, 0);

        var root = new Grid
        {
            Padding = new Thickness(10),
            RowSpacing = 6,
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)]
        };
        root.Add(topBar, 0, 0);
        root.Add(webView, 0, 1);
        Content = root;
    }
}
