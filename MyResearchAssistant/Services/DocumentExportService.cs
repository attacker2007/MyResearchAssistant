using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace MyResearchAssistant.Services
{
    public static class DocumentExportService
    {
        public static void CopyToClipboard(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
        }

        public static async Task<bool> ExportToTxtAsync(string content, string defaultFileName)
        {
            try
            {
                var picker = new FileSavePicker();
                var hwnd = WindowNative.GetWindowHandle(App.MainWindowInstance);
                InitializeWithWindow.Initialize(picker, hwnd);

                picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
                picker.FileTypeChoices.Add("Plain Text Document", new List<string> { ".txt" });
                picker.SuggestedFileName = SanitizeFileName(defaultFileName);

                var file = await picker.PickSaveFileAsync();
                if (file != null)
                {
                    await Windows.Storage.FileIO.WriteTextAsync(file, content, Windows.Storage.Streams.UnicodeEncoding.Utf8);
                    return true;
                }
            }
            catch (Exception)
            {
                // User cancelled or picker error
            }
            return false;
        }

        public static async Task<bool> ExportToObsidianMarkdownAsync(string title, string content, string defaultFileName, List<string>? tags = null)
        {
            try
            {
                var picker = new FileSavePicker();
                var hwnd = WindowNative.GetWindowHandle(App.MainWindowInstance);
                InitializeWithWindow.Initialize(picker, hwnd);

                picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
                picker.FileTypeChoices.Add("Obsidian Markdown Note", new List<string> { ".md" });
                picker.SuggestedFileName = SanitizeFileName(defaultFileName);

                var file = await picker.PickSaveFileAsync();
                if (file != null)
                {
                    var sb = new StringBuilder();
                    sb.AppendLine("---");
                    sb.AppendLine($"title: \"{title.Replace("\"", "\\\"")}\"");
                    sb.AppendLine($"date: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                    sb.AppendLine("tags:");
                    sb.AppendLine("  - research");
                    sb.AppendLine("  - literature-review");
                    if (tags != null)
                    {
                        foreach (var tag in tags)
                        {
                            sb.AppendLine($"  - {Regex.Replace(tag.ToLowerInvariant(), @"[^a-z0-9\-]", "-")}");
                        }
                    }
                    sb.AppendLine("source: MyResearchAssistant");
                    sb.AppendLine("---");
                    sb.AppendLine();
                    sb.AppendLine($"# {title}");
                    sb.AppendLine();

                    // Convert standard citations to Obsidian [[wikilinks]]
                    var obsidianContent = Regex.Replace(content, @"\[([A-Za-z0-9\s,\.\-]+)\](?!\()", m => $"[[{m.Groups[1].Value.Trim()}]]");
                    sb.AppendLine(obsidianContent);

                    await Windows.Storage.FileIO.WriteTextAsync(file, sb.ToString(), Windows.Storage.Streams.UnicodeEncoding.Utf8);
                    return true;
                }
            }
            catch (Exception) { }
            return false;
        }

        public static async Task<bool> ExportToLatexPaperBundleAsync(string title, string content, string defaultFileName, List<string>? bibtexEntries = null)
        {
            try
            {
                var picker = new FileSavePicker();
                var hwnd = WindowNative.GetWindowHandle(App.MainWindowInstance);
                InitializeWithWindow.Initialize(picker, hwnd);

                picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
                picker.FileTypeChoices.Add("LaTeX Document Source", new List<string> { ".tex" });
                picker.FileTypeChoices.Add("LaTeX Paper Bundle (ZIP)", new List<string> { ".zip" });
                picker.SuggestedFileName = SanitizeFileName(defaultFileName);

                var file = await picker.PickSaveFileAsync();
                if (file != null)
                {
                    var texDoc = GenerateLatexSource(title, content);

                    if (file.FileType.Equals(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        using var ms = new MemoryStream();
                        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                        {
                            var mainTex = zip.CreateEntry("main.tex");
                            using (var tw = new StreamWriter(mainTex.Open(), Encoding.UTF8))
                            {
                                tw.Write(texDoc);
                            }

                            if (bibtexEntries != null && bibtexEntries.Count > 0)
                            {
                                var refBib = zip.CreateEntry("references.bib");
                                using (var bw = new StreamWriter(refBib.Open(), Encoding.UTF8))
                                {
                                    bw.Write(string.Join("\n\n", bibtexEntries));
                                }
                            }
                        }

                        using var fs = await file.OpenStreamForWriteAsync();
                        fs.SetLength(0);
                        var bytes = ms.ToArray();
                        await fs.WriteAsync(bytes, 0, bytes.Length);
                    }
                    else
                    {
                        await Windows.Storage.FileIO.WriteTextAsync(file, texDoc, Windows.Storage.Streams.UnicodeEncoding.Utf8);
                    }
                    return true;
                }
            }
            catch (Exception) { }
            return false;
        }

        private static string GenerateLatexSource(string title, string markdown)
        {
            var sb = new StringBuilder();
            sb.AppendLine("\\documentclass[11pt,a4paper]{article}");
            sb.AppendLine("\\usepackage[utf8]{inputenc}");
            sb.AppendLine("\\usepackage{amsmath,amssymb,amsfonts}");
            sb.AppendLine("\\usepackage{booktabs}");
            sb.AppendLine("\\usepackage{graphicx}");
            sb.AppendLine("\\usepackage{hyperref}");
            sb.AppendLine("\\usepackage{cite}");
            sb.AppendLine("\\usepackage{geometry}");
            sb.AppendLine("\\geometry{margin=1in}");
            sb.AppendLine();
            sb.AppendLine($"\\title{{{title}}}");
            sb.AppendLine("\\author{Generated via MyResearchAssistant}");
            sb.AppendLine($"\\date{{{DateTime.Now:MMMM d, yyyy}}}");
            sb.AppendLine();
            sb.AppendLine("\\begin{document}");
            sb.AppendLine("\\maketitle");
            sb.AppendLine();

            // Format markdown headers into \section and \subsection
            var lines = markdown.Split('\n');
            foreach (var rawLine in lines)
            {
                var line = rawLine.TrimEnd();
                if (line.StartsWith("### "))
                {
                    sb.AppendLine($"\\subsubsection{{{line.Substring(4).Trim()}}}");
                }
                else if (line.StartsWith("## "))
                {
                    sb.AppendLine($"\\subsection{{{line.Substring(3).Trim()}}}");
                }
                else if (line.StartsWith("# "))
                {
                    sb.AppendLine($"\\section{{{line.Substring(2).Trim()}}}");
                }
                else
                {
                    sb.AppendLine(line);
                }
            }

            sb.AppendLine();
            sb.AppendLine("\\bibliographystyle{IEEEtran}");
            sb.AppendLine("\\bibliography{references}");
            sb.AppendLine("\\end{document}");
            return sb.ToString();
        }

        public static async Task<bool> ExportToWordDocxAsync(string title, string content, string defaultFileName, string? author = "My Research Assistant")
        {
            try
            {
                var picker = new FileSavePicker();
                var hwnd = WindowNative.GetWindowHandle(App.MainWindowInstance);
                InitializeWithWindow.Initialize(picker, hwnd);

                picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
                picker.FileTypeChoices.Add("Microsoft Word Document", new List<string> { ".docx" });
                picker.SuggestedFileName = SanitizeFileName(defaultFileName);

                var file = await picker.PickSaveFileAsync();
                if (file != null)
                {
                    var docxBytes = GenerateDocxBytes(title, content, author);
                    using (var stream = await file.OpenStreamForWriteAsync())
                    {
                        stream.SetLength(0);
                        await stream.WriteAsync(docxBytes, 0, docxBytes.Length);
                    }
                    return true;
                }
            }
            catch (Exception)
            {
                // User cancelled or picker error
            }
            return false;
        }

        public static byte[] GenerateDocxBytes(string title, string content, string? author)
        {
            using var memoryStream = new MemoryStream();
            using (var zip = new ZipArchive(memoryStream, ZipArchiveMode.Create, true))
            {
                // 1. [Content_Types].xml
                var contentTypesEntry = zip.CreateEntry("[Content_Types].xml");
                using (var writer = new StreamWriter(contentTypesEntry.Open(), Encoding.UTF8))
                {
                    writer.Write(@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Types xmlns=""http://schemas.openxmlformats.org/package/2006/content-types"">
  <Default Extension=""rels"" ContentType=""application/vnd.openxmlformats-package.relationships+xml""/>
  <Default Extension=""xml"" ContentType=""application/xml""/>
  <Override PartName=""/word/document.xml"" ContentType=""application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml""/>
  <Override PartName=""/word/styles.xml"" ContentType=""application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml""/>
</Types>");
                }

                // 2. _rels/.rels
                var relsEntry = zip.CreateEntry("_rels/.rels");
                using (var writer = new StreamWriter(relsEntry.Open(), Encoding.UTF8))
                {
                    writer.Write(@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
  <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"" Target=""word/document.xml""/>
</Relationships>");
                }

                // 3. word/_rels/document.xml.rels
                var docRelsEntry = zip.CreateEntry("word/_rels/document.xml.rels");
                using (var writer = new StreamWriter(docRelsEntry.Open(), Encoding.UTF8))
                {
                    writer.Write(@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
  <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"" Target=""styles.xml""/>
</Relationships>");
                }

                // 4. word/styles.xml
                var stylesEntry = zip.CreateEntry("word/styles.xml");
                using (var writer = new StreamWriter(stylesEntry.Open(), Encoding.UTF8))
                {
                    writer.Write(GetStylesXml());
                }

                // 5. word/document.xml
                var docEntry = zip.CreateEntry("word/document.xml");
                using (var writer = new StreamWriter(docEntry.Open(), Encoding.UTF8))
                {
                    writer.Write(BuildDocumentXml(title, content, author));
                }
            }

            return memoryStream.ToArray();
        }

        private static string BuildDocumentXml(string title, string markdownContent, string? author)
        {
            var bodyXml = new StringBuilder();

            // Document Title
            bodyXml.Append($@"
    <w:p>
      <w:pPr>
        <w:pStyle w:val=""Title""/>
        <w:jc w:val=""center""/>
        <w:spacing w:before=""240"" w:after=""120""/>
      </w:pPr>
      <w:r>
        <w:rPr>
          <w:rFonts w:ascii=""Calibri"" w:hAnsi=""Calibri""/>
          <w:b/>
          <w:sz w:val=""52""/>
          <w:color w:val=""1A365D""/>
        </w:rPr>
        <w:t>{SecurityElement.Escape(title)}</w:t>
      </w:r>
    </w:p>");

            // Metadata Subtitle
            var metaText = $"Generated by {author ?? "My Research Assistant"} • {DateTime.Now:MMMM d, yyyy h:mm tt}";
            bodyXml.Append($@"
    <w:p>
      <w:pPr>
        <w:jc w:val=""center""/>
        <w:spacing w:before=""0"" w:after=""360""/>
      </w:pPr>
      <w:r>
        <w:rPr>
          <w:rFonts w:ascii=""Calibri"" w:hAnsi=""Calibri""/>
          <w:i/>
          <w:sz w:val=""20""/>
          <w:color w:val=""718096""/>
        </w:rPr>
        <w:t>{SecurityElement.Escape(metaText)}</w:t>
      </w:r>
    </w:p>");

            // Divider Line
            bodyXml.Append(@"
    <w:p>
      <w:pPr>
        <w:pBdr>
          <w:bottom w:val=""single"" w:sz=""12"" w:space=""1"" w:color=""CBD5E0""/>
        </w:pBdr>
        <w:spacing w:before=""0"" w:after=""240""/>
      </w:pPr>
    </w:p>");

            // Process Markdown Content Line by Line
            var lines = (markdownContent ?? string.Empty).Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var trimmed = line.Trim();

                if (string.IsNullOrWhiteSpace(trimmed))
                {
                    continue;
                }

                // Headings
                if (trimmed.StartsWith("### "))
                {
                    bodyXml.Append(CreateHeadingParagraph(trimmed.Substring(4), 3));
                }
                else if (trimmed.StartsWith("## "))
                {
                    bodyXml.Append(CreateHeadingParagraph(trimmed.Substring(3), 2));
                }
                else if (trimmed.StartsWith("# "))
                {
                    bodyXml.Append(CreateHeadingParagraph(trimmed.Substring(2), 1));
                }
                // Bullet points
                else if (trimmed.StartsWith("- ") || trimmed.StartsWith("* ") || trimmed.StartsWith("• "))
                {
                    var itemText = trimmed.Substring(2).Trim();
                    bodyXml.Append(CreateBulletParagraph(itemText));
                }
                // Numbered lists
                else if (Regex.IsMatch(trimmed, @"^\d+\.\s+"))
                {
                    var match = Regex.Match(trimmed, @"^\d+\.\s+");
                    var numPrefix = match.Value.Trim();
                    var itemText = trimmed.Substring(match.Length).Trim();
                    bodyXml.Append(CreateNumberedParagraph(numPrefix, itemText));
                }
                // Blockquotes
                else if (trimmed.StartsWith("> "))
                {
                    bodyXml.Append(CreateQuoteParagraph(trimmed.Substring(2).Trim()));
                }
                // Horizontal divider
                else if (trimmed == "---" || trimmed == "***" || trimmed == "___")
                {
                    bodyXml.Append(@"
    <w:p>
      <w:pPr>
        <w:pBdr>
          <w:bottom w:val=""single"" w:sz=""6"" w:space=""1"" w:color=""E2E8F0""/>
        </w:pBdr>
        <w:spacing w:before=""120"" w:after=""120""/>
      </w:pPr>
    </w:p>");
                }
                // Display Math Equations ($$...$$ or \[...\])
                else if ((trimmed.StartsWith("$$") && trimmed.EndsWith("$$") && trimmed.Length > 2) ||
                         (trimmed.StartsWith(@"\[") && trimmed.EndsWith(@"\]") && trimmed.Length > 2))
                {
                    bodyXml.Append(CreateMathParagraph(trimmed));
                }
                // Standard Paragraph
                else
                {
                    bodyXml.Append(CreateStandardParagraph(trimmed));
                }
            }

            return $@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<w:document xmlns:w=""http://schemas.openxmlformats.org/wordprocessingml/2006/main"">
  <w:body>
{bodyXml}
    <w:sectPr>
      <w:pgSz w:w=""12240"" w:h=""15840""/>
      <w:pgMar w:top=""1440"" w:right=""1440"" w:bottom=""1440"" w:left=""1440"" w:header=""720"" w:footer=""720""/>
    </w:sectPr>
  </w:body>
</w:document>";
        }

        private static string CreateHeadingParagraph(string text, int level)
        {
            int size = level switch { 1 => 36, 2 => 28, _ => 24 };
            string color = level switch { 1 => "1A365D", 2 => "2B6CB0", _ => "2D3748" };
            int before = level switch { 1 => 360, 2 => 280, _ => 200 };
            int after = 100;

            return $@"
    <w:p>
      <w:pPr>
        <w:pStyle w:val=""Heading{level}""/>
        <w:spacing w:before=""{before}"" w:after=""{after}""/>
      </w:pPr>
      <w:r>
        <w:rPr>
          <w:rFonts w:ascii=""Calibri"" w:hAnsi=""Calibri""/>
          <w:b/>
          <w:sz w:val=""{size}""/>
          <w:color w:val=""{color}""/>
        </w:rPr>
        <w:t>{SecurityElement.Escape(text)}</w:t>
      </w:r>
    </w:p>";
        }

        private static string CreateStandardParagraph(string text)
        {
            var runs = ParseFormattedRuns(text);
            var runsXml = new StringBuilder();

            foreach (var run in runs)
            {
                runsXml.Append($@"
      <w:r>
        <w:rPr>
          <w:rFonts w:ascii=""Calibri"" w:hAnsi=""Calibri""/>
          {(run.IsBold ? "<w:b/>" : "")}
          {(run.IsItalic ? "<w:i/>" : "")}
          <w:sz w:val=""22""/>
          <w:color w:val=""{run.Color ?? "2D3748"}""/>
        </w:rPr>
        <w:t xml:space=""preserve"">{SecurityElement.Escape(run.Text)}</w:t>
      </w:r>");
            }

            return $@"
    <w:p>
      <w:pPr>
        <w:spacing w:before=""0"" w:after=""140"" w:line=""280"" w:lineRule=""auto""/>
      </w:pPr>
{runsXml}
    </w:p>";
        }

        private static string CreateBulletParagraph(string text)
        {
            var runs = ParseFormattedRuns(text);
            var runsXml = new StringBuilder();

            foreach (var run in runs)
            {
                runsXml.Append($@"
      <w:r>
        <w:rPr>
          <w:rFonts w:ascii=""Calibri"" w:hAnsi=""Calibri""/>
          {(run.IsBold ? "<w:b/>" : "")}
          {(run.IsItalic ? "<w:i/>" : "")}
          <w:sz w:val=""22""/>
          <w:color w:val=""{run.Color ?? "2D3748"}""/>
        </w:rPr>
        <w:t xml:space=""preserve"">{SecurityElement.Escape(run.Text)}</w:t>
      </w:r>");
            }

            return $@"
    <w:p>
      <w:pPr>
        <w:ind w:left=""400"" w:hanging=""240""/>
        <w:spacing w:before=""40"" w:after=""60""/>
      </w:pPr>
      <w:r>
        <w:rPr>
          <w:rFonts w:ascii=""Symbol"" w:hAnsi=""Symbol""/>
          <w:sz w:val=""20""/>
          <w:color w:val=""2B6CB0""/>
        </w:rPr>
        <w:t>• </w:t>
      </w:r>
{runsXml}
    </w:p>";
        }

        private static string CreateNumberedParagraph(string prefix, string text)
        {
            var runs = ParseFormattedRuns(text);
            var runsXml = new StringBuilder();

            foreach (var run in runs)
            {
                runsXml.Append($@"
      <w:r>
        <w:rPr>
          <w:rFonts w:ascii=""Calibri"" w:hAnsi=""Calibri""/>
          {(run.IsBold ? "<w:b/>" : "")}
          {(run.IsItalic ? "<w:i/>" : "")}
          <w:sz w:val=""22""/>
          <w:color w:val=""{run.Color ?? "2D3748"}""/>
        </w:rPr>
        <w:t xml:space=""preserve"">{SecurityElement.Escape(run.Text)}</w:t>
      </w:r>");
            }

            return $@"
    <w:p>
      <w:pPr>
        <w:ind w:left=""440"" w:hanging=""280""/>
        <w:spacing w:before=""60"" w:after=""80""/>
      </w:pPr>
      <w:r>
        <w:rPr>
          <w:rFonts w:ascii=""Calibri"" w:hAnsi=""Calibri""/>
          <w:b/>
          <w:sz w:val=""22""/>
          <w:color w:val=""2B6CB0""/>
        </w:rPr>
        <w:t>{SecurityElement.Escape(prefix)} </w:t>
      </w:r>
{runsXml}
    </w:p>";
        }

        private static string CreateQuoteParagraph(string text)
        {
            return $@"
    <w:p>
      <w:pPr>
        <w:pBdr>
          <w:left w:val=""single"" w:sz=""24"" w:space=""12"" w:color=""3182CE""/>
        </w:pBdr>
        <w:ind w:left=""360""/>
        <w:spacing w:before=""100"" w:after=""100""/>
      </w:pPr>
      <w:r>
        <w:rPr>
          <w:rFonts w:ascii=""Calibri"" w:hAnsi=""Calibri""/>
          <w:i/>
          <w:sz w:val=""21""/>
          <w:color w:val=""4A5568""/>
        </w:rPr>
        <w:t>{SecurityElement.Escape(text)}</w:t>
      </w:r>
    </w:p>";
        }

        private static string CreateMathParagraph(string rawLatex)
        {
            var formatted = LatexMathHelper.FormatLatexToUnicode(rawLatex);
            return $@"
    <w:p>
      <w:pPr>
        <w:jc w:val=""center""/>
        <w:spacing w:before=""160"" w:after=""160""/>
        <w:pBdr>
          <w:top w:val=""single"" w:sz=""4"" w:space=""6"" w:color=""E2E8F0""/>
          <w:bottom w:val=""single"" w:sz=""4"" w:space=""6"" w:color=""E2E8F0""/>
        </w:pBdr>
      </w:pPr>
      <w:r>
        <w:rPr>
          <w:rFonts w:ascii=""Cambria Math"" w:hAnsi=""Cambria Math""/>
          <w:sz w:val=""26""/>
          <w:color w:val=""1A202C""/>
        </w:rPr>
        <w:t>{SecurityElement.Escape(formatted)}</w:t>
      </w:r>
    </w:p>";
        }

        private static List<FormattedRun> ParseFormattedRuns(string text)
        {
            var list = new List<FormattedRun>();
            if (string.IsNullOrEmpty(text)) return list;

            var pattern = @"(\*\*[^*]+\*\*|\*[^*]+\*|`[^`]+`|\\\(.+?\\\)|(?<!\\|\d)\$(?!\s)(?:[^$\n\\]|\\.)+?(?<!\s)\$(?!\d)|\[(?:Source|Doc|Paper)\s+[^\]]+\])";
            var parts = Regex.Split(text, pattern);

            foreach (var part in parts)
            {
                if (string.IsNullOrEmpty(part)) continue;

                if (part.StartsWith(@"\(") && part.EndsWith(@"\)") && part.Length >= 4)
                {
                    var math = LatexMathHelper.FormatLatexToUnicode(part);
                    list.Add(new FormattedRun { Text = $" {math} ", IsItalic = true, Color = "1A365D" });
                }
                else if (part.StartsWith("$") && part.EndsWith("$") && part.Length >= 2)
                {
                    var math = LatexMathHelper.FormatLatexToUnicode(part);
                    list.Add(new FormattedRun { Text = $" {math} ", IsItalic = true, Color = "1A365D" });
                }
                else if (part.StartsWith("**") && part.EndsWith("**") && part.Length > 4)
                {
                    list.Add(new FormattedRun { Text = part.Substring(2, part.Length - 4), IsBold = true });
                }
                else if (part.StartsWith("*") && part.EndsWith("*") && part.Length > 2)
                {
                    list.Add(new FormattedRun { Text = part.Substring(1, part.Length - 2), IsItalic = true });
                }
                else if (part.StartsWith("`") && part.EndsWith("`") && part.Length > 2)
                {
                    list.Add(new FormattedRun { Text = part.Substring(1, part.Length - 2), Color = "805AD5" });
                }
                else if ((part.StartsWith("[Source") || part.StartsWith("[Doc") || part.StartsWith("[Paper")) && part.EndsWith("]"))
                {
                    list.Add(new FormattedRun { Text = part, IsBold = true, Color = "2B6CB0" });
                }
                else
                {
                    var formattedText = (part.Contains('\\') && (part.Contains(@"\alpha") || part.Contains(@"\beta") || part.Contains(@"\sigma") || part.Contains(@"\pm") || part.Contains(@"\int") || part.Contains(@"\sum") || part.Contains(@"\infty") || part.Contains(@"\frac") || part.Contains(@"\sqrt")))
                        ? LatexMathHelper.FormatLatexToUnicode(part)
                        : part;

                    list.Add(new FormattedRun { Text = formattedText });
                }
            }

            return list;
        }

        private static string GetStylesXml()
        {
            return @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<w:styles xmlns:w=""http://schemas.openxmlformats.org/wordprocessingml/2006/main"">
  <w:docDefaults>
    <w:rPrDefault>
      <w:rPr>
        <w:rFonts w:ascii=""Calibri"" w:hAnsi=""Calibri""/>
        <w:sz w:val=""22""/>
        <w:color w:val=""2D3748""/>
      </w:rPr>
    </w:rPrDefault>
  </w:docDefaults>
</w:styles>";
        }

        private static string SanitizeFileName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder();
            foreach (var c in name)
            {
                sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            }
            var res = sb.ToString().Trim();
            return string.IsNullOrWhiteSpace(res) ? "Research_Export" : res;
        }

        private class FormattedRun
        {
            public string Text { get; set; } = string.Empty;
            public bool IsBold { get; set; }
            public bool IsItalic { get; set; }
            public string? Color { get; set; }
        }
    }
}
