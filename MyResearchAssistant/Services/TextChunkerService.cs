using System;
using System.Collections.Generic;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public class TextChunkerService : ITextChunkerService
    {
        private int FindBoundary(string text, int maxIndex)
        {
            if (maxIndex >= text.Length) return text.Length;

            // Try to find end of sentence, newline, or at least a space
            var searchChars = new[] { '\n', '.', '!', '?', ' ' };
            int bestIndex = -1;

            foreach (var ch in searchChars)
            {
                bestIndex = text.LastIndexOf(ch, maxIndex, Math.Min(maxIndex, 300)); // Search backwards up to 300 chars
                if (bestIndex > 0)
                {
                    return bestIndex + 1; // Include the boundary character
                }
            }

            // Fallback if no natural boundary found
            return maxIndex;
        }

        public List<TextChunk> ChunkText(List<TextChunk> pages, int maxTokens = 512, int overlap = 64)
        {
            var result = new List<TextChunk>();
            int maxChars = maxTokens * 4;
            int overlapChars = overlap * 4;

            foreach (var page in pages)
            {
                var text = page.Text;
                if (string.IsNullOrWhiteSpace(text)) continue;

                int currentIndex = 0;
                while (currentIndex < text.Length)
                {
                    int targetEnd = currentIndex + maxChars;
                    int actualEnd = FindBoundary(text, targetEnd);
                    int length = actualEnd - currentIndex;
                    
                    if (length <= 0) break; // Safety

                    var chunkText = text.Substring(currentIndex, length).Trim();
                    if (!string.IsNullOrWhiteSpace(chunkText))
                    {
                        result.Add(new TextChunk
                        {
                            DocumentId = page.DocumentId,
                            Title = page.Title,
                            Author = page.Author,
                            Year = page.Year,
                            PageNumber = page.PageNumber,
                            SectionHeading = page.SectionHeading,
                            Text = chunkText
                        });
                    }

                    currentIndex = actualEnd - overlapChars;
                    if (currentIndex < 0) currentIndex = 0; // Sanity check
                    // Ensure progress is made
                    if (currentIndex >= actualEnd) currentIndex = actualEnd; 
                }
            }

            return result;
        }

        public List<TextChunk> ChunkDocument(ExtractedDocument doc, int maxTokens = 512, int overlap = 64)
        {
            var result = new List<TextChunk>();
            int maxChars = maxTokens * 4;
            int overlapChars = overlap * 4;
            int chunkIndex = 0;

            foreach (var section in doc.Sections)
            {
                var text = section.Text;
                if (string.IsNullOrWhiteSpace(text)) continue;

                int currentIndex = 0;
                while (currentIndex < text.Length)
                {
                    int targetEnd = currentIndex + maxChars;
                    int actualEnd = FindBoundary(text, targetEnd);
                    int length = actualEnd - currentIndex;

                    if (length <= 0) break;

                    var chunkText = text.Substring(currentIndex, length).Trim();
                    if (!string.IsNullOrWhiteSpace(chunkText))
                    {
                        result.Add(new TextChunk
                        {
                            DocumentId = doc.DocumentId,
                            Title = doc.Title,
                            Author = doc.Author,
                            Year = doc.Year,
                            PageNumber = section.PageNumber,
                            SectionHeading = section.Heading,
                            FilePath = doc.FilePath,
                            FileName = doc.FileName,
                            FileType = doc.FileType,
                            ChunkIndex = chunkIndex++,
                            CharacterOffset = section.CharacterOffset + currentIndex,
                            Text = chunkText
                        });
                    }

                    currentIndex = actualEnd - overlapChars;
                    if (currentIndex < 0) currentIndex = 0;
                    if (currentIndex >= actualEnd) currentIndex = actualEnd;
                }
            }

            return result;
        }
    }
}
