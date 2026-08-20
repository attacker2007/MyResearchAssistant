using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using UglyToad.PdfPig;

namespace MyResearchAssistant.Services
{
    public class PdfDocumentExtractor : IDocumentExtractor
    {
        public bool CanHandle(string fileExtension) =>
            fileExtension.Equals(".pdf", StringComparison.OrdinalIgnoreCase);

        public async Task<ExtractedDocument> ExtractAsync(string filePath)
        {
            var fileName = Path.GetFileName(filePath);
            var title = Path.GetFileNameWithoutExtension(filePath);
            var doc = new ExtractedDocument
            {
                FilePath = filePath,
                FileName = fileName,
                Title = title,
                FileType = "PDF",
                Year = DateTime.Now.Year
            };

            var extractTask = Task.Run(() =>
            {
                try
                {
                    using var pdf = PdfDocument.Open(filePath);
                    if (!string.IsNullOrWhiteSpace(pdf.Information.Title))
                    {
                        doc.Title = pdf.Information.Title;
                    }
                    if (!string.IsNullOrWhiteSpace(pdf.Information.Author))
                    {
                        doc.Author = pdf.Information.Author;
                    }

                    int charOffset = 0;
                    foreach (var page in pdf.GetPages())
                    {
                        var text = page.Text;
                        if (string.IsNullOrWhiteSpace(text)) continue;

                        doc.Sections.Add(new ExtractedSection
                        {
                            PageNumber = page.Number,
                            Heading = $"Page {page.Number}",
                            Text = text,
                            CharacterOffset = charOffset
                        });
                        charOffset += text.Length;
                    }
                }
                catch { }
            });

            // Allow up to 60 seconds per document to support large textbooks
            var timeoutTask = Task.Delay(60000);
            await Task.WhenAny(extractTask, timeoutTask);

            return doc;
        }
    }

    public class DocxDocumentExtractor : IDocumentExtractor
    {
        public bool CanHandle(string fileExtension) =>
            fileExtension.Equals(".docx", StringComparison.OrdinalIgnoreCase);

        public async Task<ExtractedDocument> ExtractAsync(string filePath)
        {
            var fileName = Path.GetFileName(filePath);
            var title = Path.GetFileNameWithoutExtension(filePath);
            var doc = new ExtractedDocument
            {
                FilePath = filePath,
                FileName = fileName,
                Title = title,
                FileType = "DOCX",
                Year = DateTime.Now.Year
            };

            await Task.Run(() =>
            {
                using var zip = ZipFile.OpenRead(filePath);
                var docEntry = zip.GetEntry("word/document.xml");
                if (docEntry == null) return;

                using var stream = docEntry.Open();
                var xdoc = XDocument.Load(stream);
                XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

                var sb = new StringBuilder();
                var sections = new List<ExtractedSection>();
                int currentSection = 1;
                string currentHeading = "Introduction / Section 1";
                int charOffset = 0;

                foreach (var p in xdoc.Descendants(w + "p"))
                {
                    var text = string.Concat(p.Descendants(w + "t").Select(t => t.Value));
                    if (string.IsNullOrWhiteSpace(text)) continue;

                    // Check if paragraph is a heading (by style or short capitalized text)
                    var pStyle = p.Descendants(w + "pStyle").FirstOrDefault()?.Attribute(w + "val")?.Value;
                    bool isHeading = pStyle != null && pStyle.StartsWith("Heading", StringComparison.OrdinalIgnoreCase);

                    if (isHeading && sb.Length > 0)
                    {
                        sections.Add(new ExtractedSection
                        {
                            PageNumber = currentSection,
                            Heading = currentHeading,
                            Text = sb.ToString().Trim(),
                            CharacterOffset = charOffset
                        });
                        charOffset += sb.Length;
                        sb.Clear();
                        currentSection++;
                        currentHeading = text.Trim();
                    }

                    sb.AppendLine(text);
                }

                if (sb.Length > 0)
                {
                    sections.Add(new ExtractedSection
                    {
                        PageNumber = currentSection,
                        Heading = currentHeading,
                        Text = sb.ToString().Trim(),
                        CharacterOffset = charOffset
                    });
                }

                doc.Sections = sections;
            });

            return doc;
        }
    }

    public class PlainTextDocumentExtractor : IDocumentExtractor
    {
        private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".txt", ".md", ".markdown", ".csv", ".json", ".log", ".tex"
        };

        public bool CanHandle(string fileExtension) => SupportedExtensions.Contains(fileExtension);

        public async Task<ExtractedDocument> ExtractAsync(string filePath)
        {
            var fileName = Path.GetFileName(filePath);
            var title = Path.GetFileNameWithoutExtension(filePath);
            var ext = Path.GetExtension(filePath).ToUpperInvariant().TrimStart('.');
            var doc = new ExtractedDocument
            {
                FilePath = filePath,
                FileName = fileName,
                Title = title,
                FileType = ext,
                Year = DateTime.Now.Year
            };

            var text = await File.ReadAllTextAsync(filePath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(text)) return doc;

            // Split Markdown/Text by headers or paragraphs for natural sections
            var lines = text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
            var currentSection = new StringBuilder();
            string currentHeading = "Section 1";
            int sectionPage = 1;
            int charOffset = 0;

            foreach (var line in lines)
            {
                if (line.StartsWith("#") || line.StartsWith("==") || line.StartsWith("--"))
                {
                    if (currentSection.Length > 300)
                    {
                        doc.Sections.Add(new ExtractedSection
                        {
                            PageNumber = sectionPage,
                            Heading = currentHeading,
                            Text = currentSection.ToString().Trim(),
                            CharacterOffset = charOffset
                        });
                        charOffset += currentSection.Length;
                        currentSection.Clear();
                        sectionPage++;
                    }
                    if (line.StartsWith("#"))
                    {
                        currentHeading = line.Trim('#', ' ').Trim();
                    }
                }
                currentSection.AppendLine(line);
            }

            if (currentSection.Length > 0)
            {
                doc.Sections.Add(new ExtractedSection
                {
                    PageNumber = sectionPage,
                    Heading = currentHeading,
                    Text = currentSection.ToString().Trim(),
                    CharacterOffset = charOffset
                });
            }

            return doc;
        }
    }

    public class StructuredHtmlEpubExtractor : IDocumentExtractor
    {
        private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".html", ".htm", ".rtf", ".epub"
        };

        public bool CanHandle(string fileExtension) => SupportedExtensions.Contains(fileExtension);

        public async Task<ExtractedDocument> ExtractAsync(string filePath)
        {
            var fileName = Path.GetFileName(filePath);
            var title = Path.GetFileNameWithoutExtension(filePath);
            var ext = Path.GetExtension(filePath).ToUpperInvariant().TrimStart('.');
            var doc = new ExtractedDocument
            {
                FilePath = filePath,
                FileName = fileName,
                Title = title,
                FileType = ext,
                Year = DateTime.Now.Year
            };

            var raw = await File.ReadAllTextAsync(filePath);
            // Strip HTML / XML tags cleanly
            var cleanText = Regex.Replace(raw, @"<[^>]+>|&nbsp;", " ").Trim();
            cleanText = Regex.Replace(cleanText, @"\s{2,}", " ");

            if (!string.IsNullOrWhiteSpace(cleanText))
            {
                doc.Sections.Add(new ExtractedSection
                {
                    PageNumber = 1,
                    Heading = "Main Content",
                    Text = cleanText,
                    CharacterOffset = 0
                });
            }

            return doc;
        }
    }

    public class DocumentExtractorService : IDocumentExtractorService
    {
        private readonly List<IDocumentExtractor> _extractors;
        private readonly ILogger<DocumentExtractorService> _logger;

        public DocumentExtractorService(ILogger<DocumentExtractorService> logger)
        {
            _logger = logger;
            _extractors = new List<IDocumentExtractor>
            {
                new PdfDocumentExtractor(),
                new DocxDocumentExtractor(),
                new PlainTextDocumentExtractor(),
                new StructuredHtmlEpubExtractor()
            };
        }

        public bool IsSupportedFileType(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return false;
            var ext = Path.GetExtension(filePath);
            return _extractors.Any(e => e.CanHandle(ext));
        }

        public async Task<ExtractedDocument> ExtractDocumentAsync(string filePath, string? title = null, string? author = null, int? year = null)
        {
            if (!File.Exists(filePath))
            {
                _logger.LogWarning("File not found for extraction: {FilePath}", filePath);
                return new ExtractedDocument { FilePath = filePath, Title = title ?? "Missing File" };
            }

            var ext = Path.GetExtension(filePath);
            var extractor = _extractors.FirstOrDefault(e => e.CanHandle(ext));

            if (extractor == null)
            {
                _logger.LogInformation("No specialized extractor for {Ext}. Falling back to plain text reader.", ext);
                extractor = new PlainTextDocumentExtractor();
            }

            try
            {
                var doc = await extractor.ExtractAsync(filePath);
                if (!string.IsNullOrWhiteSpace(title)) doc.Title = title;
                if (!string.IsNullOrWhiteSpace(author)) doc.Author = author;
                if (year.HasValue && year.Value > 0) doc.Year = year.Value;
                return doc;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to extract content from {FilePath}", filePath);
                return new ExtractedDocument { FilePath = filePath, Title = title ?? Path.GetFileName(filePath) };
            }
        }
    }
}
