using System.Text.RegularExpressions;
using Microsoft.Maui.Controls.Shapes;
using MRA.Core.Models;
using MRA.PluginAbstractions;

namespace MRA.App.Pages;

/// <summary>
/// True visual PDF Reader and Annotator modal unlocked by the PDF Reader plugin.
/// Renders the actual PDF visually inside WebView (native WebView2 PDF viewer on Windows,
/// async PDF.js canvas on Android with 8 MB memory guard) with Text View fallback and annotations.
/// </summary>
public sealed class PdfReaderModalPage : ContentPage
{
    private readonly ResearchDocument _doc;
    private readonly IResearchToolPlugin _pdfPlugin;
    private readonly List<string> _pages;
    private int _pageIndex;

    private readonly Label _titleLbl = new() { FontSize = 14, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
    private readonly WebView _pdfWebView = new();
    private readonly Grid _textModeContainer = new() { IsVisible = false, RowSpacing = 6 };
    private readonly Label _pageCounterLbl = new() { FontSize = 12, VerticalOptions = LayoutOptions.Center };
    private readonly Editor _pageReader = new() { IsReadOnly = true, FontSize = 13.5 };
    private readonly Entry _pageNumEntry = new() { Placeholder = "Pg", Keyboard = Keyboard.Numeric, WidthRequest = 52, Text = "1" };
    private readonly Picker _tagPicker = new() { WidthRequest = 110 };
    private readonly Entry _noteEntry = new() { Placeholder = "Add highlight or annotation..." };
    private readonly Label _annotationsView = new() { FontSize = 12, LineBreakMode = LineBreakMode.WordWrap };

    public PdfReaderModalPage(ResearchDocument doc, IResearchToolPlugin pdfPlugin)
    {
        _doc = doc;
        _pdfPlugin = pdfPlugin;
        Title = doc.Title;
        _titleLbl.Text = doc.Title;

        var raw = string.IsNullOrWhiteSpace(doc.FullText) ? doc.Abstract : doc.FullText;
        _pages = Regex.Split(raw ?? "", @"(?=\[Page \d+\])")
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .ToList();
        if (_pages.Count == 0) _pages = ["(No extracted text available.)"];

        var hasLocalPdf = !string.IsNullOrWhiteSpace(doc.FilePath) &&
                          File.Exists(doc.FilePath) &&
                          doc.FilePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

        if (hasLocalPdf)
        {
            if (DeviceInfo.Platform == DevicePlatform.WinUI)
            {
                // WebView2 natively renders actual PDFs with full zoom, search, images & equations
                _pdfWebView.Source = new UrlWebViewSource { Url = new Uri(doc.FilePath!).AbsoluteUri };
            }
            else
            {
                // Android: guard RAM (cap inline base64 PDF.js at 8 MB) and load asynchronously off UI thread
                var fi = new FileInfo(doc.FilePath!);
                if (fi.Length <= 8 * 1024 * 1024)
                {
                    _ = Task.Run(() =>
                    {
                        var b64 = Convert.ToBase64String(File.ReadAllBytes(doc.FilePath!));
                        var html = $$"""
                        <!DOCTYPE html><html><head><meta name="viewport" content="width=device-width,initial-scale=1"/>
                        <script src="https://cdnjs.cloudflare.com/ajax/libs/pdf.js/3.11.174/pdf.min.js"></script>
                        <style>body{margin:0;background:#111;display:flex;flex-direction:column;align-items:center;gap:8px;padding:8px;}canvas{max-width:100%;box-shadow:0 2px 8px rgba(0,0,0,.4);}</style>
                        </head><body><div id="pages"></div><script>
                        if (typeof pdfjsLib === 'undefined') {
                          document.getElementById('pages').innerHTML = '<div style="color:#E2E8F0;padding:24px;font-family:system-ui;text-align:center;">Offline or PDF renderer unavailable.<br/>Tap <b>Text View</b> or <b>External</b> above to view this PDF.</div>';
                        } else {
                          const raw=atob("{{b64}}");const arr=new Uint8Array(raw.length);for(let i=0;i<raw.length;i++)arr[i]=raw.charCodeAt(i);
                          pdfjsLib.GlobalWorkerOptions.workerSrc='https://cdnjs.cloudflare.com/ajax/libs/pdf.js/3.11.174/pdf.worker.min.js';
                          pdfjsLib.getDocument({data:arr}).promise.then(async pdf=>{
                            const container=document.getElementById('pages');
                            for(let p=1;p<=Math.min(pdf.numPages,30);p++){
                              const page=await pdf.getPage(p);const vp=page.getViewport({scale:1.5});
                              const c=document.createElement('canvas');c.width=vp.width;c.height=vp.height;
                              container.appendChild(c);await page.render({canvasContext:c.getContext('2d'),viewport:vp}).promise;
                            }
                          }).catch(err=>{
                            document.getElementById('pages').innerHTML = '<div style="color:#F87171;padding:24px;font-family:system-ui;">Could not render PDF canvas: ' + err.message + '<br/>Tap <b>Text View</b> or <b>External</b> above.</div>';
                          });
                        }
                        </script></body></html>
                        """;
                        MainThread.BeginInvokeOnMainThread(() => _pdfWebView.Source = new HtmlWebViewSource { Html = html });
                    });
                }
                else
                {
                    _pdfWebView.IsVisible = false;
                    _textModeContainer.IsVisible = true;
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(doc.PdfUrl))
        {
            _pdfWebView.Source = new UrlWebViewSource { Url = doc.PdfUrl };
        }
        else
        {
            _pdfWebView.IsVisible = false;
            _textModeContainer.IsVisible = true;
        }

        _tagPicker.ItemsSource = new List<string> { "Highlight", "Important", "Method", "Question", "Quote" };
        _tagPicker.SelectedIndex = 0;

        var modeBtn = new Button { Text = "Text View", FontSize = 12, Padding = new Thickness(10, 5), CornerRadius = 8, IsVisible = _pdfWebView.IsVisible };
        modeBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        modeBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        modeBtn.Clicked += (_, _) =>
        {
            var showText = !_textModeContainer.IsVisible;
            _textModeContainer.IsVisible = showText;
            _pdfWebView.IsVisible = !showText;
            modeBtn.Text = showText ? "PDF View" : "Text View";
        };

        var extBtn = new Button { Text = "External", FontSize = 12, Padding = new Thickness(10, 5), CornerRadius = 8, IsVisible = hasLocalPdf };
        extBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        extBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        extBtn.Clicked += async (_, _) =>
        {
            if (hasLocalPdf) await Launcher.Default.OpenAsync(new OpenFileRequest { File = new ReadOnlyFile(doc.FilePath!) });
        };

        var closeBtn = new Button { Text = "Close", FontSize = 12, Padding = new Thickness(10, 5), CornerRadius = 8 };
        closeBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        closeBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        closeBtn.Clicked += async (_, _) =>
        {
            _pdfWebView.Source = new HtmlWebViewSource { Html = "" };
            await Navigation.PopModalAsync();
        };

        var topBar = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8
        };
        topBar.Add(_titleLbl, 0, 0);
        topBar.Add(modeBtn, 1, 0);
        topBar.Add(extBtn, 2, 0);
        topBar.Add(closeBtn, 3, 0);

        // Text mode controls
        var prevBtn = new Button { Text = "← Prev", FontSize = 12, Padding = new Thickness(8, 4) };
        prevBtn.Clicked += (_, _) => { if (_pageIndex > 0) { _pageIndex--; RenderTextPage(); } };
        var nextBtn = new Button { Text = "Next →", FontSize = 12, Padding = new Thickness(8, 4) };
        nextBtn.Clicked += (_, _) => { if (_pageIndex < _pages.Count - 1) { _pageIndex++; RenderTextPage(); } };
        var textNav = new HorizontalStackLayout { Spacing = 8, Children = { prevBtn, nextBtn, _pageCounterLbl } };

        _textModeContainer.RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)];
        _textModeContainer.Add(textNav, 0, 0);
        _textModeContainer.Add(_pageReader, 0, 1);

        // Annotation bar
        var saveNoteBtn = new Button { Text = "Save Note", FontSize = 12, Padding = new Thickness(10, 6), CornerRadius = 8 };
        saveNoteBtn.Clicked += async (_, _) => await SaveAnnotationAsync();

        var copyNotesBtn = new Button { Text = "Copy Notes", FontSize = 11, Padding = new Thickness(8, 4), CornerRadius = 6 };
        copyNotesBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        copyNotesBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        copyNotesBtn.Clicked += async (_, _) => await Clipboard.Default.SetTextAsync(_annotationsView.Text ?? "");

        var annotateBar = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 6
        };
        annotateBar.Add(_pageNumEntry, 0, 0);
        annotateBar.Add(_tagPicker, 1, 0);
        annotateBar.Add(_noteEntry, 2, 0);
        annotateBar.Add(saveNoteBtn, 3, 0);

        var notesCard = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            StrokeThickness = 1,
            Padding = new Thickness(10),
            MaximumHeightRequest = 125,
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
        root.Add(_pdfWebView, 0, 1);
        root.Add(_textModeContainer, 0, 1);
        root.Add(annotateBar, 0, 2);
        root.Add(notesCard, 0, 3);

        Content = root;
        RenderTextPage();
        _ = RefreshAnnotationsAsync();
    }

    private void RenderTextPage()
    {
        _pageCounterLbl.Text = $"Page {_pageIndex + 1} / {_pages.Count}";
        _pageNumEntry.Text = (_pageIndex + 1).ToString();
        _pageReader.Text = _pages[_pageIndex];
    }

    private async Task SaveAnnotationAsync()
    {
        var note = _noteEntry.Text?.Trim();
        if (string.IsNullOrWhiteSpace(note)) return;
        var page = int.TryParse(_pageNumEntry.Text, out var p) && p > 0 ? p : _pageIndex + 1;
        var tag = _tagPicker.SelectedItem?.ToString() ?? "Highlight";
        var docInput = new PluginDocumentInput(_doc.Id, _doc.Title, _doc.Authors, _doc.Year, _doc.FullText, _doc.Doi, _doc.SourceUrl);
        await _pdfPlugin.RunToolAsync("add_annotation", (PluginDocumentInput[])[docInput], $"{page}|{tag}|{note}");
        _noteEntry.Text = string.Empty;
        await RefreshAnnotationsAsync();
    }

    private async Task RefreshAnnotationsAsync()
    {
        var docInput = new PluginDocumentInput(_doc.Id, _doc.Title, _doc.Authors, _doc.Year, _doc.FullText, _doc.Doi, _doc.SourceUrl);
        var res = await _pdfPlugin.RunToolAsync("list_annotations", (PluginDocumentInput[])[docInput]);
        _annotationsView.Text = res.ContentMarkdown;
    }
}

/// <summary>
/// Interactive Mermaid diagram viewer unlocked by the Mind Maps and Diagrams plugin.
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
              </style>
              <script src="https://cdn.jsdelivr.net/npm/mermaid@11/dist/mermaid.min.js"></script>
            </head>
            <body>
              <div id="status" style="display:none;margin-bottom:12px;padding:10px;border-radius:8px;border:1px solid #475569;font-size:13px;"></div>
              <div class="mermaid" id="diagram">{{escaped}}</div>
              <script>
                if (window.mermaid) {
                  try {
                    mermaid.initialize({ startOnLoad: true, theme: '{{theme}}', securityLevel: 'strict' });
                  } catch (e) {
                    const s = document.getElementById('status');
                    s.style.display = 'block';
                    s.textContent = 'Diagram renderer error: ' + e.message + ' — showing source below.';
                  }
                } else {
                  const s = document.getElementById('status');
                  s.style.display = 'block';
                  s.textContent = 'Offline mode: interactive diagram renderer requires internet. Showing Mermaid source below (tap Copy Mermaid to paste elsewhere).';
                  document.getElementById('diagram').style.whiteSpace = 'pre-wrap';
                  document.getElementById('diagram').style.fontFamily = 'monospace';
                }
              </script>
            </body>
            </html>
            """
        };

        var codeEditor = new Editor { Text = mermaidCode, IsReadOnly = true, IsVisible = false, FontSize = 12 };

        var toggleCodeBtn = new Button { Text = "Code", FontSize = 12, Padding = new Thickness(10, 5), CornerRadius = 8 };
        toggleCodeBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        toggleCodeBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        toggleCodeBtn.Clicked += (_, _) =>
        {
            codeEditor.IsVisible = !codeEditor.IsVisible;
            webView.IsVisible = !codeEditor.IsVisible;
        };

        var copyBtn = new Button { Text = "Copy Mermaid", FontSize = 12, Padding = new Thickness(10, 5), CornerRadius = 8 };
        copyBtn.Clicked += async (_, _) => await Clipboard.Default.SetTextAsync(mermaidCode);

        var closeBtn = new Button { Text = "Close", FontSize = 12, Padding = new Thickness(10, 5), CornerRadius = 8 };
        closeBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        closeBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        closeBtn.Clicked += async (_, _) =>
        {
            webView.Source = new HtmlWebViewSource { Html = "" };
            await Navigation.PopModalAsync();
        };

        var topBar = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8
        };
        topBar.Add(new Label { Text = $"❖  {title}", FontAttributes = FontAttributes.Bold, FontSize = 15, VerticalOptions = LayoutOptions.Center }, 0, 0);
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
        var isSafeHttp = Uri.TryCreate(url, UriKind.Absolute, out var parsed) &&
                         (parsed.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ||
                          parsed.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase));
        var webView = new WebView
        {
            Source = isSafeHttp
                ? new UrlWebViewSource { Url = parsed!.AbsoluteUri }
                : new HtmlWebViewSource { Html = "<html><body style='font-family:system-ui;padding:24px;'>Blocked unsafe URL scheme. Only http:// and https:// pages are permitted.</body></html>" }
        };

        var backBtn = new Button { Text = "←", FontSize = 13, Padding = new Thickness(8, 4), CornerRadius = 6 };
        backBtn.Clicked += (_, _) => { if (webView.CanGoBack) webView.GoBack(); };

        var fwdBtn = new Button { Text = "→", FontSize = 13, Padding = new Thickness(8, 4), CornerRadius = 6 };
        fwdBtn.Clicked += (_, _) => { if (webView.CanGoForward) webView.GoForward(); };

        var extBtn = new Button { Text = "Browser", FontSize = 12, Padding = new Thickness(8, 4), CornerRadius = 6 };
        extBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        extBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        extBtn.Clicked += async (_, _) => await Launcher.Default.OpenAsync(url);

        var saveBtn = new Button { Text = "Save & Attach", FontSize = 12, Padding = new Thickness(8, 4), CornerRadius = 6, IsVisible = onSaveAndAttach is not null };
        saveBtn.Clicked += async (_, _) =>
        {
            if (onSaveAndAttach is not null) await onSaveAndAttach();
            await Navigation.PopModalAsync();
        };

        var closeBtn = new Button { Text = "Close", FontSize = 12, Padding = new Thickness(8, 4), CornerRadius = 6 };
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
            Padding = new Thickness(12),
            RowSpacing = 8,
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)]
        };
        root.Add(topBar, 0, 0);
        root.Add(webView, 0, 1);
        Content = root;
    }
}

/// <summary>
/// Fast modal launched directly from Chat to attach or detach entire folders or individual documents in 1 tap.
/// </summary>
public sealed class AttachDocumentsModalPage : ContentPage
{
    public AttachDocumentsModalPage(
        List<ResearchDocument> allDocs,
        List<string> allFolders,
        HashSet<string> currentlyAttached,
        Func<IEnumerable<string>, Task> onAttach,
        Func<string, Task> onDetach)
    {
        Title = "Attach Documents or Folders";

        var searchEntry = new Entry { Placeholder = "Filter documents by title..." };
        var foldersWrap = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        var docsStack = new VerticalStackLayout { Spacing = 6 };

        var closeBtn = new Button { Text = "Done", FontSize = 12, Padding = new Thickness(12, 5), CornerRadius = 8 };
        closeBtn.Clicked += async (_, _) => await Navigation.PopModalAsync();

        void RebuildLists(string filter = "")
        {
            foldersWrap.Children.Clear();
            foreach (var folder in allFolders)
            {
                var folderDocIds = allDocs.Where(d => string.Equals(d.FolderRoot, folder, StringComparison.OrdinalIgnoreCase)).Select(d => d.Id).ToList();
                if (folderDocIds.Count == 0) continue;
                var allIn = folderDocIds.All(id => currentlyAttached.Contains(id));
                var shortName = System.IO.Path.GetFileName(folder.TrimEnd('\\', '/'));
                if (string.IsNullOrWhiteSpace(shortName)) shortName = folder;

                var fBtn = new Button
                {
                    Text = allIn ? $"✓ ◫ {shortName} ({folderDocIds.Count})" : $"+ ◫ {shortName} ({folderDocIds.Count})",
                    FontSize = 11.5,
                    Padding = new Thickness(10, 5),
                    CornerRadius = 12
                };
                fBtn.SetDynamicResource(Button.BackgroundColorProperty, allIn ? "PrimaryColor" : "SurfaceElevatedColor");
                fBtn.SetDynamicResource(Button.TextColorProperty, allIn ? "PrimaryTextColor" : "TextPrimaryColor");
                fBtn.Clicked += async (_, _) =>
                {
                    if (allIn)
                    {
                        foreach (var id in folderDocIds) { currentlyAttached.Remove(id); await onDetach(id); }
                    }
                    else
                    {
                        foreach (var id in folderDocIds) currentlyAttached.Add(id);
                        await onAttach(folderDocIds);
                    }
                    RebuildLists(searchEntry.Text ?? "");
                };
                foldersWrap.Children.Add(fBtn);
            }

            docsStack.Children.Clear();
            var filtered = string.IsNullOrWhiteSpace(filter)
                ? allDocs
                : allDocs.Where(d => d.Title.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();

            foreach (var d in filtered.Take(120))
            {
                var isAttached = currentlyAttached.Contains(d.Id);
                var card = new Border { StrokeShape = new RoundRectangle { CornerRadius = 8 }, StrokeThickness = 1, Padding = new Thickness(10, 7) };
                card.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceColor");
                card.SetDynamicResource(Border.StrokeProperty, "BorderColor");

                var toggleBtn = new Button
                {
                    Text = isAttached ? "Remove" : "+ Add",
                    FontSize = 11,
                    Padding = new Thickness(10, 4),
                    CornerRadius = 6
                };
                toggleBtn.SetDynamicResource(Button.BackgroundColorProperty, isAttached ? "SurfaceElevatedColor" : "PrimaryColor");
                toggleBtn.SetDynamicResource(Button.TextColorProperty, isAttached ? "ErrorColor" : "PrimaryTextColor");
                toggleBtn.Clicked += async (_, _) =>
                {
                    if (currentlyAttached.Contains(d.Id))
                    {
                        currentlyAttached.Remove(d.Id);
                        await onDetach(d.Id);
                    }
                    else
                    {
                        currentlyAttached.Add(d.Id);
                        await onAttach((string[])[d.Id]);
                    }
                    RebuildLists(searchEntry.Text ?? "");
                };

                var titleLbl = new Label { Text = d.Title, FontSize = 13, FontAttributes = FontAttributes.Bold, LineBreakMode = LineBreakMode.TailTruncation };
                var subText = string.IsNullOrWhiteSpace(d.Abstract) ? d.FileType : d.Abstract.Split('\n')[0];
                var subLbl = new Label { Text = subText, FontSize = 11, LineBreakMode = LineBreakMode.TailTruncation };
                subLbl.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");

                var row = new Grid
                {
                    ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                    ColumnSpacing = 8
                };
                row.Add(new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, Children = { titleLbl, subLbl } }, 0, 0);
                row.Add(toggleBtn, 1, 0);
                card.Content = row;
                docsStack.Children.Add(card);
            }
        }

        searchEntry.TextChanged += (_, e) => RebuildLists(e.NewTextValue ?? "");

        var topBar = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8
        };
        topBar.Add(new Label { Text = "Attach Documents or Folders", FontSize = 15, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center }, 0, 0);
        topBar.Add(closeBtn, 1, 0);

        var foldersScroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            HeightRequest = 40,
            Content = foldersWrap
        };

        var root = new Grid
        {
            Padding = new Thickness(14),
            RowSpacing = 8,
            RowDefinitions =
            [
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star)
            ]
        };
        root.Add(topBar, 0, 0);
        root.Add(searchEntry, 0, 1);
        root.Add(foldersScroll, 0, 2);
        root.Add(new ScrollView { Content = docsStack }, 0, 3);
        Content = root;

        RebuildLists();
    }
}

/// <summary>
/// Universal Sign-In and Configuration modal for any current or future plugin
/// implementing <see cref="IConfigurablePlugin"/> (e.g., Zotero Web, Mendeley, Notion, Obsidian).
/// </summary>
public sealed class PluginConfigModalPage : ContentPage
{
    private readonly IConfigurablePlugin _plugin;
    private readonly Func<string, Task<string?>> _getSetting;
    private readonly Func<string, string, Task> _setSetting;
    private readonly Action? _onSaved;
    private readonly Dictionary<string, Entry> _entries = new();
    private readonly Label _statusLbl = new() { FontSize = 12, FontAttributes = FontAttributes.Bold };

    public PluginConfigModalPage(
        IConfigurablePlugin plugin,
        Func<string, Task<string?>> getSetting,
        Func<string, string, Task> setSetting,
        Action? onSaved = null)
    {
        _plugin = plugin;
        _getSetting = getSetting;
        _setSetting = setSetting;
        _onSaved = onSaved;
        Title = plugin.ConfigurationTitle;

        var titleLbl = new Label { Text = $"{plugin.Manifest.IconGlyph}  {plugin.ConfigurationTitle}", FontSize = 16, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
        var closeBtn = new Button { Text = "Close", FontSize = 12, Padding = new Thickness(10, 5), CornerRadius = 8 };
        closeBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        closeBtn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        closeBtn.Clicked += async (_, _) => await Navigation.PopModalAsync();

        var topBar = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8
        };
        topBar.Add(titleLbl, 0, 0);
        topBar.Add(closeBtn, 1, 0);

        var fieldsStack = new VerticalStackLayout { Spacing = 12 };

        if (!string.IsNullOrWhiteSpace(plugin.ConfigurationSubtitle))
        {
            var sub = new Label { Text = plugin.ConfigurationSubtitle, FontSize = 12.5 };
            sub.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");
            fieldsStack.Children.Add(sub);
        }

        var statusCard = new Border { StrokeShape = new RoundRectangle { CornerRadius = 8 }, StrokeThickness = 1, Padding = new Thickness(10, 7), Content = _statusLbl };
        statusCard.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceElevatedColor");
        statusCard.SetDynamicResource(Border.StrokeProperty, "BorderColor");
        fieldsStack.Children.Add(statusCard);

        foreach (var field in plugin.SettingFields)
        {
            var fieldBox = new VerticalStackLayout { Spacing = 4 };
            var labelRow = new Grid
            {
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                ColumnSpacing = 8
            };
            labelRow.Add(new Label { Text = field.Label, FontSize = 13, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center }, 0, 0);

            if (!string.IsNullOrWhiteSpace(field.HelpUrl))
            {
                var helpUrl = field.HelpUrl;
                var linkBtn = new Button { Text = "Get Key / Sign In ↗", FontSize = 11, Padding = new Thickness(8, 3), CornerRadius = 6 };
                linkBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
                linkBtn.SetDynamicResource(Button.TextColorProperty, "AccentColor");
                linkBtn.Clicked += async (_, _) => await Launcher.Default.OpenAsync(helpUrl);
                labelRow.Add(linkBtn, 1, 0);
            }
            fieldBox.Children.Add(labelRow);

            var entry = new Entry
            {
                Placeholder = field.Placeholder,
                IsPassword = field.IsSecret
            };
            _entries[field.Key] = entry;

            if (field.IsSecret)
            {
                var inputRow = new Grid
                {
                    ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                    ColumnSpacing = 6
                };
                var toggleVis = new Button { Text = "Show", FontSize = 11, Padding = new Thickness(8, 4), CornerRadius = 6 };
                toggleVis.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
                toggleVis.SetDynamicResource(Button.TextColorProperty, "TextSecondaryColor");
                toggleVis.Clicked += (_, _) =>
                {
                    entry.IsPassword = !entry.IsPassword;
                    toggleVis.Text = entry.IsPassword ? "Show" : "Hide";
                };
                inputRow.Add(entry, 0, 0);
                inputRow.Add(toggleVis, 1, 0);
                fieldBox.Children.Add(inputRow);
            }
            else
            {
                fieldBox.Children.Add(entry);
            }

            if (!string.IsNullOrWhiteSpace(field.HelpText))
            {
                var helpLbl = new Label { Text = field.HelpText, FontSize = 11 };
                helpLbl.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");
                fieldBox.Children.Add(helpLbl);
            }

            fieldsStack.Children.Add(fieldBox);
        }

        var saveBtn = new Button { Text = "Save & Connect", FontSize = 13, Padding = new Thickness(14, 8), CornerRadius = 8 };
        saveBtn.Clicked += async (_, _) =>
        {
            foreach (var kv in _entries)
                await _setSetting(kv.Key, kv.Value.Text?.Trim() ?? "");
            await RefreshStatusAsync();
            _onSaved?.Invoke();
            await Navigation.PopModalAsync();
        };

        var signOutBtn = new Button { Text = "Sign Out / Clear", FontSize = 12, Padding = new Thickness(12, 8), CornerRadius = 8 };
        signOutBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceElevatedColor");
        signOutBtn.SetDynamicResource(Button.TextColorProperty, "ErrorColor");
        signOutBtn.Clicked += async (_, _) =>
        {
            foreach (var kv in _entries)
            {
                kv.Value.Text = "";
                await _setSetting(kv.Key, "");
            }
            await RefreshStatusAsync();
            _onSaved?.Invoke();
        };

        var actionsRow = new HorizontalStackLayout { Spacing = 8, Margin = new Thickness(0, 8, 0, 0), Children = { saveBtn, signOutBtn } };
        fieldsStack.Children.Add(actionsRow);

        var root = new Grid
        {
            Padding = new Thickness(16),
            RowSpacing = 12,
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)]
        };
        root.Add(topBar, 0, 0);
        root.Add(new ScrollView { Content = fieldsStack }, 0, 1);
        Content = root;

        _ = LoadExistingAsync();
    }

    private async Task LoadExistingAsync()
    {
        foreach (var field in _plugin.SettingFields)
        {
            var val = await _getSetting(field.Key);
            if (!string.IsNullOrEmpty(val) && _entries.TryGetValue(field.Key, out var entry))
                MainThread.BeginInvokeOnMainThread(() => entry.Text = val);
        }
        await RefreshStatusAsync();
    }

    private async Task RefreshStatusAsync()
    {
        var (connected, text) = await _plugin.GetConnectionStatusAsync();
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _statusLbl.Text = connected ? $"● {text}" : $"○ {text}";
            _statusLbl.SetDynamicResource(Label.TextColorProperty, connected ? "SuccessColor" : "TextSecondaryColor");
        });
    }
}
