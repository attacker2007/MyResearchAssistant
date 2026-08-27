using System;

namespace MyResearchAssistant.Models
{
    public class ImportProgressReport
    {
        public string Phase { get; set; } = string.Empty;
        public int CurrentStep { get; set; }
        public int TotalSteps { get; set; }
        public double Percentage { get; set; }
        public string DetailMessage { get; set; } = string.Empty;
    }
}
