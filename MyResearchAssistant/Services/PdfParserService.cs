using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using MyResearchAssistant.Models;
using UglyToad.PdfPig;

namespace MyResearchAssistant.Services
{
    public class PdfParserService : IPdfParserService
    {
        private readonly ILogger<PdfParserService> _logger;

        public PdfParserService(ILogger<PdfParserService> logger)
        {
            _logger = logger;
        }

        public async Task<List<TextChunk>> ParsePdfAsync(string filePath, string documentId, string title, string author, int year)
        {
            var chunks = new List<TextChunk>();

            if (!File.Exists(filePath))
            {
                _logger.LogWarning("PDF file not found: {FilePath}", filePath);
                return chunks;
            }

            try
            {
                await Task.Run(() =>
                {
                    using var document = PdfDocument.Open(filePath);
                    
                    foreach (var page in document.GetPages())
                    {
                        var text = page.Text;
                        
                        // Basic chunking by page for now. 
                        // In a production app, we would use PdfPig's DocumentLayoutAnalysis 
                        // to group text into blocks and paragraphs intelligently.
                        
                        if (string.IsNullOrWhiteSpace(text)) continue;

                        chunks.Add(new TextChunk
                        {
                            DocumentId = documentId,
                            Title = title,
                            Author = author,
                            Year = year,
                            PageNumber = page.Number,
                            SectionHeading = "Unknown", // Would require layout analysis
                            Text = text
                        });
                    }
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error parsing PDF: {FilePath}", filePath);
            }

            return chunks;
        }
    }
}
