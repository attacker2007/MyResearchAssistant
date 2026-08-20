namespace MyResearchAssistant.Models
{
    public class TextChunk
    {
        public string DocumentId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Author { get; set; } = string.Empty;
        public int Year { get; set; }
        public int PageNumber { get; set; }
        public string SectionHeading { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public string FilePath { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string FileType { get; set; } = string.Empty;
        public int ChunkIndex { get; set; }
        public int CharacterOffset { get; set; }
        public float[]? Embedding { get; set; }
    }
}
