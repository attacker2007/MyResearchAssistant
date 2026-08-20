using System.Collections.Generic;
using System.Threading.Tasks;

namespace MyResearchAssistant.Services
{
    public interface IKnowledgeGraphService
    {
        Task ExtractRelationshipsAsync(string documentId, string textContent);
        Task<List<GraphNode>> GetGraphAsync();
    }

    public class GraphNode
    {
        public string Id { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty; // e.g., Paper, Author, Concept
        public List<GraphEdge> Edges { get; set; } = new List<GraphEdge>();
    }

    public class GraphEdge
    {
        public string TargetNodeId { get; set; } = string.Empty;
        public string RelationshipType { get; set; } = string.Empty; // e.g., CITES, AUTHORED, MENTIONS
    }
}
