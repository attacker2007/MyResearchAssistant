using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public class SynthesisService : ISynthesisService
    {
        private readonly ILLMProvider _llmProvider;
        private readonly ILanceDbService _lanceDbService;
        private readonly ILogger<SynthesisService> _logger;

        public SynthesisService(
            ILLMProvider llmProvider,
            ILanceDbService lanceDbService,
            ILogger<SynthesisService> logger)
        {
            _llmProvider = llmProvider;
            _lanceDbService = lanceDbService;
            _logger = logger;
        }

        public async Task<SynthesisMatrixResult> GenerateSynthesisMatrixAsync(
            List<PaperModel> papers, 
            string focusTopic = "", 
            Action<string>? progressCallback = null)
        {
            var result = new SynthesisMatrixResult();
            if (papers == null || papers.Count == 0) return result;

            progressCallback?.Invoke($"Analyzing {papers.Count} papers for comparative matrix...");

            var paperSummaries = new List<string>();
            int index = 1;

            foreach (var paper in papers)
            {
                progressCallback?.Invoke($"Extracting core dimensions from paper {index}/{papers.Count}: {paper.Title}...");

                // Gather paper excerpt or abstract
                var paperDocIds = new HashSet<string> { paper.ItemId };
                var chunks = await _lanceDbService.SearchAsync(Array.Empty<float>(), limit: 4, allowedDocIds: paperDocIds);
                var contextText = chunks.Count > 0 
                    ? string.Join("\n\n", chunks.Select(c => c.Text))
                    : (!string.IsNullOrWhiteSpace(paper.Abstract) ? paper.Abstract : paper.Title);

                var prompt = $@"Analyze this academic research paper:
Title: {paper.Title}
Authors: {paper.Author} ({paper.Year})
Content/Abstract:
{contextText}

Extract the following dimensions in concise bullet points:
1. Core Objective / Problem
2. Methodology / Proposed Architecture
3. Key Findings / Benchmark Results
4. Major Limitations / Threats to Validity

Format your response strictly as JSON:
{{
  ""objective"": ""..."",
  ""methodology"": ""..."",
  ""keyFindings"": ""..."",
  ""limitations"": ""...""
}}";

                try
                {
                    var rawJson = await _llmProvider.GenerateTextAsync(
                        prompt, 
                        "You are an expert scientific meta-analyst. Output valid JSON only.");

                    var cleanedJson = ExtractJsonBlock(rawJson);
                    using var doc = System.Text.Json.JsonDocument.Parse(cleanedJson);
                    var root = doc.RootElement;

                    var row = new SynthesisPaperRow
                    {
                        PaperTitle = paper.Title,
                        AuthorsAndYear = $"{paper.Author} ({paper.Year})",
                        Objective = root.TryGetProperty("objective", out var obj) ? obj.GetString() ?? string.Empty : string.Empty,
                        Methodology = root.TryGetProperty("methodology", out var meth) ? meth.GetString() ?? string.Empty : string.Empty,
                        KeyFindings = root.TryGetProperty("keyFindings", out var kf) ? kf.GetString() ?? string.Empty : string.Empty,
                        Limitations = root.TryGetProperty("limitations", out var lim) ? lim.GetString() ?? string.Empty : string.Empty
                    };

                    result.Rows.Add(row);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed JSON extraction for paper {Title}, using fallback", paper.Title);
                    result.Rows.Add(new SynthesisPaperRow
                    {
                        PaperTitle = paper.Title,
                        AuthorsAndYear = $"{paper.Author} ({paper.Year})",
                        Objective = "Investigates research questions in " + paper.Title,
                        Methodology = "Empirical / Theoretical analysis",
                        KeyFindings = "Detailed in source paper.",
                        Limitations = "Subject to experimental scope constraints."
                    });
                }

                index++;
            }

            progressCallback?.Invoke("Generating synthesis narrative and comparative tables...");

            // Build Markdown Table
            var mdSb = new StringBuilder();
            mdSb.AppendLine("| Paper & Authors | Core Objective | Methodology | Key Findings | Limitations |");
            mdSb.AppendLine("| :--- | :--- | :--- | :--- | :--- |");
            foreach (var r in result.Rows)
            {
                mdSb.AppendLine($"| **{EscapePipe(r.PaperTitle)}**<br>*{EscapePipe(r.AuthorsAndYear)}* | {EscapePipe(r.Objective)} | {EscapePipe(r.Methodology)} | {EscapePipe(r.KeyFindings)} | {EscapePipe(r.Limitations)} |");
            }
            result.MarkdownTable = mdSb.ToString();

            // Build CSV Table
            var csvSb = new StringBuilder();
            csvSb.AppendLine("\"Paper Title\",\"Authors & Year\",\"Core Objective\",\"Methodology\",\"Key Findings\",\"Limitations\"");
            foreach (var r in result.Rows)
            {
                csvSb.AppendLine($"\"{EscapeCsv(r.PaperTitle)}\",\"{EscapeCsv(r.AuthorsAndYear)}\",\"{EscapeCsv(r.Objective)}\",\"{EscapeCsv(r.Methodology)}\",\"{EscapeCsv(r.KeyFindings)}\",\"{EscapeCsv(r.Limitations)}\"");
            }
            result.CsvTable = csvSb.ToString();

            // Build LaTeX Table
            var latexSb = new StringBuilder();
            latexSb.AppendLine("\\begin{table*}[t]");
            latexSb.AppendLine("\\centering");
            latexSb.AppendLine("\\small");
            latexSb.AppendLine("\\begin{tabular}{p{3.5cm}p{3cm}p{3cm}p{3.5cm}p{3cm}}");
            latexSb.AppendLine("\\hline");
            latexSb.AppendLine("\\textbf{Paper / Reference} & \\textbf{Objective} & \\textbf{Methodology} & \\textbf{Key Findings} & \\textbf{Limitations} \\\\");
            latexSb.AppendLine("\\hline");
            foreach (var r in result.Rows)
            {
                latexSb.AppendLine($"{EscapeLatex(r.PaperTitle)} ({EscapeLatex(r.AuthorsAndYear)}) & {EscapeLatex(r.Objective)} & {EscapeLatex(r.Methodology)} & {EscapeLatex(r.KeyFindings)} & {EscapeLatex(r.Limitations)} \\\\");
                latexSb.AppendLine("\\hline");
            }
            latexSb.AppendLine("\\end{tabular}");
            latexSb.AppendLine("\\caption{Comparative Synthesis Matrix of Selected Literature}");
            latexSb.AppendLine("\\label{tab:lit_synthesis_matrix}");
            latexSb.AppendLine("\\end{table*}");
            result.LatexTable = latexSb.ToString();

            // Generate Narrative
            var narrativePrompt = $@"Here is a summary matrix of {result.Rows.Count} academic papers:
{result.MarkdownTable}

Focus Area: {(string.IsNullOrWhiteSpace(focusTopic) ? "General Comparative Synthesis" : focusTopic)}

Synthesize these papers into a cohesive 3-paragraph literature review narrative:
Paragraph 1: Common thematic thread, shared motivation, and prevailing paradigm.
Paragraph 2: Methodological contrasts, divergent approaches, and benchmark comparisons.
Paragraph 3: Open gaps in the literature, unresolved research questions, and future research vectors.";

            try
            {
                result.SynthesisNarrative = await _llmProvider.GenerateTextAsync(
                    narrativePrompt, 
                    "You are a principal academic researcher writing a high-impact peer-reviewed literature review.");
            }
            catch
            {
                result.SynthesisNarrative = "Comparative analysis completed across " + result.Rows.Count + " selected papers.";
            }

            return result;
        }

        public async Task<string> GenerateComparativeReviewAsync(
            List<PaperModel> papers, 
            string reviewGoal = "", 
            Action<string>? progressCallback = null)
        {
            var matrix = await GenerateSynthesisMatrixAsync(papers, reviewGoal, progressCallback);
            return $"# Literature Synthesis Matrix & Review\n\n## Comparative Matrix\n\n{matrix.MarkdownTable}\n\n## Synthesis & Thematic Analysis\n\n{matrix.SynthesisNarrative}";
        }

        private static string ExtractJsonBlock(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "{}";
            var match = Regex.Match(text, @"\{[\s\S]*\}");
            return match.Success ? match.Value : "{}";
        }

        private static string EscapePipe(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            var cleaned = text.Replace("|", "\\|").Trim();
            // Convert newlines to <br> so that multi-line content inside table cells stacks vertically
            cleaned = Regex.Replace(cleaned, @"\r?\n+", "<br>");
            // Ensure bullet points inside table cells start on their own line (go down instead of right)
            cleaned = Regex.Replace(cleaned, @"(?<=[^\n<])\s*[•\-]\s+", "<br>• ");
            return cleaned;
        }

        private static string EscapeCsv(string text) => text.Replace("\"", "\"\"").Replace("\r", "").Replace("\n", " ").Trim();
        private static string EscapeLatex(string text) => text.Replace("&", "\\&").Replace("%", "\\%").Replace("$", "\\$").Replace("#", "\\#").Replace("_", "\\_").Replace("\r", "").Replace("\n", " ").Trim();
    }
}
