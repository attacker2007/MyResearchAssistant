using System.Collections.Generic;
using System.Threading.Tasks;

namespace MyResearchAssistant.Services
{
    public class GraphNode
    {
        public string Id { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty; // "Paper", "Author", "Project", "Chat", "Topic", "Note"
        public int Size { get; set; } = 10;
        public string Color { get; set; } = "#0078D4";
        public string? FilePath { get; set; }
        public string? PaperId { get; set; }
        public string? ProjectId { get; set; }
        public string? ChatSessionId { get; set; }
        public string? Subtitle { get; set; }
        public string? Details { get; set; }
        public List<GraphEdge> Edges { get; set; } = new();
    }

    public class GraphEdge
    {
        public string SourceId { get; set; } = string.Empty;
        public string TargetId { get; set; } = string.Empty;
        public string RelationshipType { get; set; } = string.Empty; // "AUTHORED", "IN_PROJECT", "SHARED_TOPIC", "CITES"
        public int Weight { get; set; } = 1;
    }

    public class KnowledgeGraphData
    {
        public List<GraphNode> Nodes { get; set; } = new();
        public List<GraphEdge> Edges { get; set; } = new();
    }

    public interface IKnowledgeGraphService
    {
        Task<KnowledgeGraphData> BuildLibraryGraphAsync();
        string GenerateInteractiveGraphHtml(KnowledgeGraphData data, bool isDarkMode);
        Task ExtractRelationshipsAsync(string documentId, string textContent);
        Task<List<GraphNode>> GetGraphAsync();
    }
}
