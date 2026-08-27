using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public class SynthesisMatrixResult
    {
        public string MarkdownTable { get; set; } = string.Empty;
        public string CsvTable { get; set; } = string.Empty;
        public string LatexTable { get; set; } = string.Empty;
        public string SynthesisNarrative { get; set; } = string.Empty;
        public List<SynthesisPaperRow> Rows { get; set; } = new();
    }

    public class SynthesisPaperRow
    {
        public string PaperTitle { get; set; } = string.Empty;
        public string AuthorsAndYear { get; set; } = string.Empty;
        public string Objective { get; set; } = string.Empty;
        public string Methodology { get; set; } = string.Empty;
        public string KeyFindings { get; set; } = string.Empty;
        public string Limitations { get; set; } = string.Empty;
    }

    public interface ISynthesisService
    {
        Task<SynthesisMatrixResult> GenerateSynthesisMatrixAsync(
            List<PaperModel> papers, 
            string focusTopic = "", 
            Action<string>? progressCallback = null);

        Task<string> GenerateComparativeReviewAsync(
            List<PaperModel> papers, 
            string reviewGoal = "", 
            Action<string>? progressCallback = null);
    }
}
