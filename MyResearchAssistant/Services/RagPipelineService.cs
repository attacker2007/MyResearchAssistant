using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public class RagPipelineService : IRagPipelineService
    {
        private readonly ILLMProvider _llmProvider;
        private readonly IEmbeddingService _embeddingService;
        private readonly ILanceDbService _lanceDb;
        private readonly IZoteroSyncService _zoteroSync;

        public RagPipelineService(
            ILLMProvider llmProvider,
            IEmbeddingService embeddingService,
            ILanceDbService lanceDb,
            IZoteroSyncService zoteroSync)
        {
            _llmProvider = llmProvider;
            _embeddingService = embeddingService;
            _lanceDb = lanceDb;
            _zoteroSync = zoteroSync;
        }

        public async Task<RagAnswerResult> QueryWithSourcesAsync(string question, Action<string>? progressCallback = null, HashSet<string>? allowedDocIds = null, string modelFlavor = "Deep")
        {
            var result = new RagAnswerResult();

            // 1. Generate query embedding if model configured
            var embeddingSw = Stopwatch.StartNew();
            progressCallback?.Invoke("Generating semantic embedding for query...");
            float[] queryEmbedding = await _embeddingService.GenerateEmbeddingAsync(question);
            embeddingSw.Stop();

            // 2. Vector search + keyword fallback with generous chunk limit (30 chunks) for deep literature synthesis
            var retrievalSw = Stopwatch.StartNew();
            progressCallback?.Invoke("Searching knowledge base for relevant paper excerpts across library...");
            List<TextChunk> relevantChunks;
            const int searchLimit = 30;

            if (queryEmbedding != null && queryEmbedding.Length > 0)
            {
                relevantChunks = await _lanceDb.SearchAsync(queryEmbedding, limit: searchLimit, allowedDocIds: allowedDocIds);
            }
            else
            {
                relevantChunks = await _lanceDb.SearchByKeywordAsync(question, limit: searchLimit, allowedDocIds: allowedDocIds);
            }
            retrievalSw.Stop();

            // Fetch library papers to supplement context with full paper abstracts and metadata
            var allLibraryPapers = await _zoteroSync.GetPapersAsync();
            var scopedPapers = allowedDocIds != null && allowedDocIds.Count > 0
                ? allLibraryPapers.Where(p => allowedDocIds.Contains(p.ItemId)).ToList()
                : allLibraryPapers;

            // If no indexed chunks were found, fallback to searching all library papers
            if (relevantChunks.Count == 0 && (allowedDocIds == null || allowedDocIds.Count == 0))
            {
                progressCallback?.Invoke("No indexed chunks found. Checking library...");
                if (allLibraryPapers.Count == 0)
                {
                    allLibraryPapers = await _zoteroSync.SyncAsync();
                }

                if (allLibraryPapers.Count > 0)
                {
                    relevantChunks = await _lanceDb.SearchByKeywordAsync(question, limit: searchLimit);
                }
            }

            if (relevantChunks.Count == 0 && scopedPapers.Count == 0)
            {
                if (allowedDocIds != null && allowedDocIds.Count > 0)
                {
                    result.Answer = "I couldn't find any documents or excerpts within the selected scope matching that question. Try expanding your search scope or refining your question.";
                }
                else
                {
                    result.Answer = "I couldn't find any documents in your library matching that question. Please import documents or sync your Zotero library on the Library page.";
                }
                return result;
            }

            progressCallback?.Invoke($"Retrieved {relevantChunks.Count} excerpts across {scopedPapers.Count} scoped papers. Synthesizing...");

            // 3. Relevance Reranking & Priority Boosting
            var rerankSw = Stopwatch.StartNew();
            var queryTerms = question.ToLowerInvariant().Split(new[] { ' ', ',', '.', '?', ';', ':', '-', '(', ')' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(t => t.Length > 2)
                .ToHashSet();

            if (relevantChunks.Count > 0 && queryTerms.Count > 0)
            {
                relevantChunks = relevantChunks.OrderByDescending(c =>
                {
                    double matchScore = 0;
                    var textLower = (c.Text ?? string.Empty).ToLowerInvariant();
                    var titleLower = (c.Title ?? string.Empty).ToLowerInvariant();

                    foreach (var term in queryTerms)
                    {
                        if (titleLower.Contains(term)) matchScore += 3.0;
                        if (textLower.Contains(term)) matchScore += 1.0;
                    }
                    return matchScore;
                }).ToList();
            }
            rerankSw.Stop();

            result.RetrievedChunks = relevantChunks;

            // Populate top document and citations
            var citations = new List<string>();
            var seenCitations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var chunk in relevantChunks)
            {
                var citeLabel = !string.IsNullOrWhiteSpace(chunk.FileName) ? chunk.FileName : (!string.IsNullOrWhiteSpace(chunk.Title) ? chunk.Title : "Document");
                if (seenCitations.Add(citeLabel))
                {
                    citations.Add(citeLabel);
                }

                if (string.IsNullOrWhiteSpace(result.TopDocumentPath) && !string.IsNullOrWhiteSpace(chunk.FilePath) && File.Exists(chunk.FilePath))
                {
                    result.TopDocumentPath = chunk.FilePath;
                    result.TopDocumentTitle = chunk.Title;
                }
            }

            // Also include scoped papers in citations if not already present
            foreach (var sp in scopedPapers.Take(10))
            {
                var citeLabel = !string.IsNullOrWhiteSpace(sp.FileName) ? sp.FileName : sp.Title;
                if (!string.IsNullOrWhiteSpace(citeLabel) && seenCitations.Add(citeLabel))
                {
                    citations.Add(citeLabel);
                }
            }

            result.Citations = citations;

            // 4. Construct comprehensive context with paper overviews and detailed excerpts across all collections
            var promptSw = Stopwatch.StartNew();
            var contextBuilder = new StringBuilder();

            if (scopedPapers.Count > 0)
            {
                var categories = scopedPapers
                    .GroupBy(p => !string.IsNullOrWhiteSpace(p.Category) ? p.Category : "General")
                    .OrderBy(g => g.Key)
                    .ToList();

                contextBuilder.AppendLine($"### Comprehensive Library Scope ({scopedPapers.Count} Total Papers across {categories.Count} Collections):");

                foreach (var catGroup in categories)
                {
                    contextBuilder.AppendLine($"\n📁 Collection: {catGroup.Key} ({catGroup.Count()} papers):");
                    foreach (var paper in catGroup)
                    {
                        var yr = !string.IsNullOrWhiteSpace(paper.Year) ? $" ({paper.Year})" : "";
                        var auth = !string.IsNullOrWhiteSpace(paper.Author) ? $" - {paper.Author}" : "";
                        contextBuilder.AppendLine($"  • \"{paper.Title}\"{auth}{yr}");
                        if (!string.IsNullOrWhiteSpace(paper.Abstract))
                        {
                            var compactAbs = paper.Abstract.Length > 220 ? paper.Abstract.Substring(0, 220) + "..." : paper.Abstract;
                            contextBuilder.AppendLine($"    Abstract Summary: {compactAbs}");
                        }
                    }
                }
                contextBuilder.AppendLine("\n---");
            }

            // Add specific relevant excerpts
            contextBuilder.AppendLine("### Specific Document Excerpts:");
            for (int i = 0; i < relevantChunks.Count; i++)
            {
                var chunk = relevantChunks[i];
                var fileRef = !string.IsNullOrWhiteSpace(chunk.FileName) ? chunk.FileName : (!string.IsNullOrWhiteSpace(chunk.Title) ? chunk.Title : "Document");
                var pageInfo = chunk.PageNumber > 0 ? $"Page {chunk.PageNumber}" : "Section";
                var headingInfo = !string.IsNullOrWhiteSpace(chunk.SectionHeading) ? $" | {chunk.SectionHeading}" : string.Empty;

                contextBuilder.AppendLine($"[Source {i + 1}: {fileRef} | {pageInfo}{headingInfo}] (Year: {chunk.Year}, Author: {chunk.Author})");
                contextBuilder.AppendLine($"Content:\n{chunk.Text}");
                contextBuilder.AppendLine("---");
            }

            var systemPrompt = @"You are My Research Assistant, an expert academic researcher and literature synthesizer.
Your mission is to provide an in-depth, thorough, and highly informative answer to the user's research query based on the provided papers and excerpts.

GUIDELINES FOR ANSWERING:
1. Provide a comprehensive, multi-paragraph academic synthesis. Explain theoretical concepts, compare findings across the provided papers, detail mathematical or conceptual foundations, and discuss implications.
2. Cite your sources clearly using the format: [Source X: <FileName>].
3. If multiple papers discuss the topic, synthesize and connect their insights into a coherent narrative.
4. Maintain a clear, readable academic tone.
5. IMPORTANT: Output ONLY your final, polished academic response. Do NOT output internal scratchpads, thinking process, or <think> tags.

OUTPUT FORMAT REQUIREMENTS:
Structure your response in clean Markdown using these distinct sections:
### 📌 Executive Summary
(A clear, insightful summary of the core answer in 2-3 sentences)

### 📊 Comprehensive Literature Analysis
(Detailed, multi-paragraph academic synthesis organized into clear thematic subsections with explanations, bullet points, and source citations)

### 📑 Key Evidence & Direct Quotes
(Key direct excerpts and verifiable evidence referenced with [Source X])

### 🏷️ Topic Tags
(3-6 relevant conceptual tags, e.g. #QuantumMechanics #NoCloningTheorem #QuantumInformation)";

            var fullPrompt = $"Provided Research Context & Excerpts:\n{contextBuilder}\n\nUser Question: {question}\n\nDetailed Comprehensive Research Answer:";
            promptSw.Stop();

            // 5. Generate response using LLM with specified model flavor
            var llmSw = Stopwatch.StartNew();
            progressCallback?.Invoke($"Generating academic response via AI model ({modelFlavor})...");

            if (_llmProvider is AiProviderManager aiManager)
            {
                result.Answer = await aiManager.GenerateTextAsync(fullPrompt, systemPrompt, progressCallback, modelFlavor);
            }
            else
            {
                result.Answer = await _llmProvider.GenerateTextAsync(fullPrompt, systemPrompt, progressCallback);
            }
            llmSw.Stop();

            Debug.WriteLine($"[RAG Pipeline Timings] Embed: {embeddingSw.ElapsedMilliseconds}ms | Retrieval: {retrievalSw.ElapsedMilliseconds}ms | Rerank: {rerankSw.ElapsedMilliseconds}ms | Prompt: {promptSw.ElapsedMilliseconds}ms | LLM: {llmSw.ElapsedMilliseconds}ms | Total: {embeddingSw.ElapsedMilliseconds + retrievalSw.ElapsedMilliseconds + rerankSw.ElapsedMilliseconds + promptSw.ElapsedMilliseconds + llmSw.ElapsedMilliseconds}ms");

            return result;
        }

        public async Task<string> AnswerQuestionAsync(string question, Action<string>? progressCallback = null, HashSet<string>? allowedDocIds = null, string modelFlavor = "Deep")
        {
            var result = await QueryWithSourcesAsync(question, progressCallback, allowedDocIds, modelFlavor);
            return result.Answer;
        }
    }
}
