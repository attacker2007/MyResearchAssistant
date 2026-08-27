using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public class KnowledgeGraphService : IKnowledgeGraphService
    {
        private readonly IZoteroSyncService _zoteroSyncService;
        private readonly ICustomPaperService _customPaperService;
        private readonly IProjectService _projectService;
        private readonly IChatHistoryService _chatHistoryService;
        private readonly ILogger<KnowledgeGraphService> _logger;

        private readonly List<GraphNode> _inMemoryGraph = new();

        public KnowledgeGraphService(
            IZoteroSyncService zoteroSyncService,
            ICustomPaperService customPaperService,
            IProjectService projectService,
            IChatHistoryService chatHistoryService,
            ILogger<KnowledgeGraphService> logger)
        {
            _zoteroSyncService = zoteroSyncService;
            _customPaperService = customPaperService;
            _projectService = projectService;
            _chatHistoryService = chatHistoryService;
            _logger = logger;
        }

        public async Task<KnowledgeGraphData> BuildLibraryGraphAsync()
        {
            var graph = new KnowledgeGraphData();
            var nodeMap = new Dictionary<string, GraphNode>();
            var edgeSet = new HashSet<string>();

            try
            {
                var zoteroPapers = await _zoteroSyncService.GetPapersAsync();
                var customPapers = await _customPaperService.GetCustomPapersAsync();
                var allPapers = zoteroPapers.Concat(customPapers).ToList();
                var projects = await _projectService.GetProjectsAsync();
                var chatSessions = await _chatHistoryService.GetSessionsAsync();

                // 1. Add Project Nodes (Purple)
                foreach (var proj in projects)
                {
                    var projNodeId = $"proj_{proj.Id}";
                    var projNode = new GraphNode
                    {
                        Id = projNodeId,
                        Label = proj.Name,
                        Type = "Project",
                        Size = 18,
                        Color = "#8E44AD",
                        ProjectId = proj.Id,
                        Subtitle = $"{proj.ResourceCount} resources • {proj.Notes?.Count ?? 0} notes",
                        Details = string.IsNullOrWhiteSpace(proj.Description) ? "Research project workspace binder" : proj.Description
                    };
                    nodeMap[projNodeId] = projNode;

                    // Extract Project Concept Keywords
                    var projKeywords = ExtractKeywords(proj.Name + " " + proj.Description);
                    foreach (var kw in projKeywords.Take(3))
                    {
                        var topicNodeId = $"topic_{kw.ToLowerInvariant()}";
                        EnsureTopicNode(nodeMap, topicNodeId, kw);
                        AddEdge(graph, edgeSet, projNodeId, topicNodeId, "PROJECT_THEME", 2);
                    }

                    // Link Project Notes
                    if (proj.Notes != null)
                    {
                        foreach (var note in proj.Notes)
                        {
                            var noteTitle = string.IsNullOrWhiteSpace(note.Title) ? "Project Note" : note.Title;
                            var noteNodeId = $"note_{note.Id}";
                            if (!nodeMap.ContainsKey(noteNodeId))
                            {
                                nodeMap[noteNodeId] = new GraphNode
                                {
                                    Id = noteNodeId,
                                    Label = noteTitle.Length > 30 ? noteTitle.Substring(0, 27) + "..." : noteTitle,
                                    Type = "Note",
                                    Size = 10,
                                    Color = "#D35400",
                                    ProjectId = proj.Id,
                                    Subtitle = $"Note in {proj.Name}",
                                    Details = note.Content
                                };
                            }
                            AddEdge(graph, edgeSet, projNodeId, noteNodeId, "HAS_NOTE", 2);

                            // Extract Keywords from Note
                            var noteKeywords = ExtractKeywords(note.Title + " " + note.Content);
                            foreach (var kw in noteKeywords.Take(2))
                            {
                                var topicNodeId = $"topic_{kw.ToLowerInvariant()}";
                                EnsureTopicNode(nodeMap, topicNodeId, kw);
                                AddEdge(graph, edgeSet, noteNodeId, topicNodeId, "NOTE_TOPIC", 1);
                            }
                        }
                    }
                }

                // 2. Add Chat Sessions (Sky Blue / Coral)
                foreach (var session in chatSessions)
                {
                    var chatNodeId = $"chat_{session.Id}";
                    var chatTitle = string.IsNullOrWhiteSpace(session.Title) ? "Research Chat" : session.Title;
                    var chatNode = new GraphNode
                    {
                        Id = chatNodeId,
                        Label = chatTitle.Length > 32 ? chatTitle.Substring(0, 29) + "..." : chatTitle,
                        Type = "Chat",
                        Size = 12,
                        Color = "#0284C7",
                        ChatSessionId = session.Id,
                        Subtitle = $"Chat session • {session.UpdatedAt:MMM d}",
                        Details = $"AI Reasoning & Exploration session: {chatTitle}"
                    };
                    nodeMap[chatNodeId] = chatNode;

                    // Check if associated with any project
                    foreach (var proj in projects)
                    {
                        if (proj.ChatSessionIds != null && proj.ChatSessionIds.Contains(session.Id))
                        {
                            var projNodeId = $"proj_{proj.Id}";
                            AddEdge(graph, edgeSet, chatNodeId, projNodeId, "DISCUSSED_IN", 3);
                        }
                    }

                    // Extract keywords from Chat Title
                    var chatKeywords = ExtractKeywords(session.Title);
                    foreach (var kw in chatKeywords.Take(3))
                    {
                        var topicNodeId = $"topic_{kw.ToLowerInvariant()}";
                        EnsureTopicNode(nodeMap, topicNodeId, kw);
                        AddEdge(graph, edgeSet, chatNodeId, topicNodeId, "CHAT_TOPIC", 2);
                    }
                }

                // 3. Add Paper Nodes (Blue / Teal) and Author Nodes (Orange)
                var authorPaperCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                foreach (var paper in allPapers)
                {
                    var paperNodeId = $"paper_{paper.ItemId}";
                    var paperNode = new GraphNode
                    {
                        Id = paperNodeId,
                        Label = paper.Title.Length > 40 ? paper.Title.Substring(0, 37) + "..." : paper.Title,
                        Type = "Paper",
                        Size = 13,
                        Color = paper.IsWebPage ? "#16A085" : "#0078D4",
                        PaperId = paper.ItemId,
                        FilePath = paper.PdfPath,
                        Subtitle = $"{paper.Author} ({paper.Year})",
                        Details = paper.Abstract
                    };
                    nodeMap[paperNodeId] = paperNode;

                    // Link to Projects
                    foreach (var proj in projects)
                    {
                        if (proj.ResourceItemIds != null && proj.ResourceItemIds.Contains(paper.ItemId))
                        {
                            var projNodeId = $"proj_{proj.Id}";
                            AddEdge(graph, edgeSet, paperNodeId, projNodeId, "IN_PROJECT", 3);
                        }
                    }

                    // Extract Authors
                    if (!string.IsNullOrWhiteSpace(paper.Author))
                    {
                        var rawAuthors = paper.Author.Split(new[] { ',', ';', '&' }, StringSplitOptions.RemoveEmptyEntries);
                        foreach (var rawAuth in rawAuthors.Take(3))
                        {
                            var authName = rawAuth.Trim();
                            if (authName.Length < 3 || authName.Equals("et al", StringComparison.OrdinalIgnoreCase)) continue;

                            var authNodeId = $"auth_{Regex.Replace(authName.ToLowerInvariant(), @"[^a-z0-9]", "_")}";
                            if (!nodeMap.ContainsKey(authNodeId))
                            {
                                nodeMap[authNodeId] = new GraphNode
                                {
                                    Id = authNodeId,
                                    Label = authName,
                                    Type = "Author",
                                    Size = 10,
                                    Color = "#F39C12",
                                    Subtitle = "Researcher / Author",
                                    Details = $"Author credited on research papers"
                                };
                            }

                            authorPaperCounts[authNodeId] = authorPaperCounts.GetValueOrDefault(authNodeId, 0) + 1;
                            AddEdge(graph, edgeSet, authNodeId, paperNodeId, "AUTHORED", 2);
                        }
                    }

                    // Extract Topic Keywords from Title/Abstract
                    var keywords = ExtractKeywords(paper.Title + " " + paper.Abstract);
                    foreach (var kw in keywords.Take(3))
                    {
                        var topicNodeId = $"topic_{kw.ToLowerInvariant()}";
                        EnsureTopicNode(nodeMap, topicNodeId, kw);
                        AddEdge(graph, edgeSet, paperNodeId, topicNodeId, "SHARED_TOPIC", 1);
                    }
                }

                // Scale author node sizes by number of publications
                foreach (var kvp in authorPaperCounts)
                {
                    if (nodeMap.TryGetValue(kvp.Key, out var authNode))
                    {
                        authNode.Size = Math.Min(20, 10 + (kvp.Value * 2));
                    }
                }

                // 4. Intelligent workspace synthesis if library is small / starting out
                // If there are few nodes, synthesize project subtopic clusters so user has a rich exploratory map
                if (nodeMap.Count <= 3 && projects.Count > 0)
                {
                    foreach (var proj in projects)
                    {
                        var projNodeId = $"proj_{proj.Id}";
                        var foundationalTopics = new[] { "Literature Synthesis", "Methodology", "Empirical Findings", "Research Questions" };
                        foreach (var ft in foundationalTopics)
                        {
                            var topicNodeId = $"topic_{Regex.Replace(ft.ToLowerInvariant(), @"\s+", "_")}";
                            EnsureTopicNode(nodeMap, topicNodeId, ft);
                            AddEdge(graph, edgeSet, projNodeId, topicNodeId, "EXPLORATORY_THEME", 1);
                        }
                    }
                }

                graph.Nodes = nodeMap.Values.ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to construct library knowledge graph.");
            }

            return graph;
        }

        private static void EnsureTopicNode(Dictionary<string, GraphNode> nodeMap, string topicNodeId, string keyword)
        {
            if (!nodeMap.ContainsKey(topicNodeId))
            {
                nodeMap[topicNodeId] = new GraphNode
                {
                    Id = topicNodeId,
                    Label = "#" + keyword,
                    Type = "Topic",
                    Size = 9,
                    Color = "#10B981",
                    Subtitle = "Domain Topic / Concept",
                    Details = $"Shared research concept: {keyword}"
                };
            }
        }

        private static void AddEdge(KnowledgeGraphData graph, HashSet<string> edgeSet, string src, string tgt, string rel, int weight)
        {
            var key = $"{src}->{tgt}";
            if (edgeSet.Add(key))
            {
                graph.Edges.Add(new GraphEdge
                {
                    SourceId = src,
                    TargetId = tgt,
                    RelationshipType = rel,
                    Weight = weight
                });
            }
        }

        private static List<string> ExtractKeywords(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return new List<string>();

            var stopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "the", "and", "for", "with", "using", "from", "that", "this", "model", "analysis", "system", "study",
                "approach", "based", "via", "learning", "paper", "methods", "results", "propose", "dataset", "into",
                "about", "over", "under", "through", "between", "some", "have", "more", "also", "then", "what", "which"
            };

            var words = Regex.Matches(text, @"\b[A-Za-z]{4,18}\b")
                .Select(m => m.Value)
                .Where(w => !stopWords.Contains(w))
                .GroupBy(w => w, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count())
                .Select(g => g.Key)
                .ToList();

            return words;
        }

        public string GenerateInteractiveGraphHtml(KnowledgeGraphData data, bool isDarkMode)
        {
            var bg = isDarkMode ? "#131417" : "#F8FAFC";
            var panelBg = isDarkMode ? "rgba(30, 31, 35, 0.92)" : "rgba(255, 255, 255, 0.95)";
            var textColor = isDarkMode ? "#F1F5F9" : "#0F172A";
            var textMuted = isDarkMode ? "#94A3B8" : "#64748B";
            var linkColor = isDarkMode ? "rgba(255,255,255,0.18)" : "rgba(0,0,0,0.16)";
            var cardBorder = isDarkMode ? "#2D3139" : "#E2E8F0";
            var searchBg = isDarkMode ? "#1E2024" : "#F1F5F9";
            var searchBorder = isDarkMode ? "#3E434D" : "#CBD5E1";
            var btnBg = isDarkMode ? "#2A2D35" : "#E2E8F0";
            var btnHover = isDarkMode ? "#373B45" : "#CBD5E1";

            var nodesJson = JsonSerializer.Serialize(data.Nodes.Select(n => new
            {
                id = n.Id,
                label = n.Label,
                type = n.Type,
                size = n.Size,
                color = n.Color,
                paperId = n.PaperId,
                projectId = n.ProjectId,
                chatSessionId = n.ChatSessionId,
                filePath = n.FilePath,
                subtitle = n.Subtitle,
                details = n.Details
            }));

            var edgesJson = JsonSerializer.Serialize(data.Edges.Select(e => new
            {
                source = e.SourceId,
                target = e.TargetId,
                type = e.RelationshipType,
                weight = e.Weight
            }));

            return $@"<!DOCTYPE html>
<html>
<head>
    <meta charset=""utf-8"">
    <meta name=""viewport"" content=""width=device-width, initial-scale=1"">
    <title>Knowledge Graph</title>
    <script src=""https://d3js.org/d3.v7.min.js""></script>
    <style>
        * {{ margin: 0; padding: 0; box-sizing: border-box; font-family: 'Segoe UI Variable Display', 'Segoe UI', -apple-system, sans-serif; }}
        body {{ background-color: {bg}; color: {textColor}; overflow: hidden; width: 100vw; height: 100vh; user-select: none; }}
        #graph-container {{ width: 100%; height: 100%; position: relative; }}
        svg {{ width: 100%; height: 100%; cursor: grab; }}
        svg:active {{ cursor: grabbing; }}

        .link {{ stroke: {linkColor}; stroke-opacity: 0.65; transition: stroke-opacity 0.2s, stroke 0.2s; }}
        .link.highlight {{ stroke: #38BDF8 !important; stroke-opacity: 0.95 !important; stroke-width: 2.5px !important; }}
        .link.dimmed {{ stroke-opacity: 0.08 !important; }}

        .node {{ cursor: pointer; }}
        .node circle {{ stroke: rgba(255,255,255,0.85); stroke-width: 1.5px; transition: transform 0.2s, stroke-width 0.2s, filter 0.2s; }}
        .node:hover circle {{ stroke-width: 3px; stroke: #FFFFFF; filter: drop-shadow(0 0 6px rgba(56, 189, 248, 0.8)); }}
        .node.selected circle {{ stroke: #F59E0B !important; stroke-width: 3.5px !important; filter: drop-shadow(0 0 8px rgba(245, 158, 11, 0.9)) !important; }}
        .node.highlight circle {{ stroke: #38BDF8 !important; stroke-width: 3px !important; }}
        .node.dimmed {{ opacity: 0.15; transition: opacity 0.2s; }}

        .node text {{
            font-size: 11px;
            font-weight: 500;
            fill: {textColor};
            pointer-events: none;
            text-shadow: 0 1px 4px rgba(0,0,0,0.8), 0 0 2px rgba(0,0,0,0.5);
            transition: opacity 0.2s;
        }}

        /* Floating Controls & Accessibility Toolbar (Top Right) */
        #toolbar {{
            position: absolute;
            top: 16px;
            right: 16px;
            display: flex;
            flex-direction: column;
            gap: 6px;
            z-index: 100;
        }}
        .control-group {{
            background: {panelBg};
            border: 1px solid {cardBorder};
            border-radius: 10px;
            padding: 4px;
            box-shadow: 0 8px 24px rgba(0,0,0,0.25);
            display: flex;
            flex-direction: column;
            gap: 4px;
            backdrop-filter: blur(12px);
        }}
        .d-pad {{
            display: grid;
            grid-template-columns: repeat(3, 30px);
            grid-template-rows: repeat(3, 30px);
            gap: 2px;
            justify-content: center;
        }}
        .tool-btn {{
            width: 32px;
            height: 32px;
            background: {btnBg};
            border: 1px solid {cardBorder};
            color: {textColor};
            border-radius: 6px;
            font-size: 14px;
            font-weight: bold;
            display: flex;
            align-items: center;
            justify-content: center;
            cursor: pointer;
            transition: background 0.15s, transform 0.1s;
        }}
        .tool-btn:hover {{ background: {btnHover}; transform: scale(1.05); }}
        .tool-btn:active {{ transform: scale(0.95); }}
        .tool-btn.active {{ background: #0284C7; color: white; border-color: #0284C7; }}

        /* Top Left Interactive Search & Category Filter */
        #top-controls {{
            position: absolute;
            top: 16px;
            left: 16px;
            display: flex;
            flex-direction: column;
            gap: 10px;
            z-index: 100;
            max-width: 480px;
        }}
        #search-box-container {{
            background: {panelBg};
            border: 1px solid {cardBorder};
            border-radius: 10px;
            padding: 6px 12px;
            display: flex;
            align-items: center;
            gap: 8px;
            box-shadow: 0 4px 16px rgba(0,0,0,0.2);
            backdrop-filter: blur(12px);
        }}
        #graph-search {{
            background: transparent;
            border: none;
            color: {textColor};
            font-size: 13px;
            width: 260px;
            outline: none;
        }}
        #search-count {{
            font-size: 11px;
            color: {textMuted};
            font-weight: 600;
        }}

        /* Category Filter Pills */
        #filter-pills {{
            display: flex;
            flex-wrap: wrap;
            gap: 6px;
            background: {panelBg};
            border: 1px solid {cardBorder};
            border-radius: 10px;
            padding: 8px 12px;
            box-shadow: 0 4px 16px rgba(0,0,0,0.15);
            backdrop-filter: blur(12px);
        }}
        .pill {{
            display: flex;
            align-items: center;
            gap: 6px;
            padding: 4px 10px;
            border-radius: 16px;
            font-size: 11px;
            font-weight: 600;
            cursor: pointer;
            background: {btnBg};
            border: 1px solid transparent;
            transition: all 0.15s;
        }}
        .pill:hover {{ opacity: 0.85; transform: translateY(-1px); }}
        .pill.active {{ border-color: #38BDF8; box-shadow: 0 0 8px rgba(56, 189, 248, 0.4); }}
        .pill-dot {{ width: 8px; height: 8px; border-radius: 50%; }}

        /* Node Details Inspector Drawer */
        #inspector {{
            position: absolute;
            bottom: 20px;
            right: 20px;
            width: 340px;
            background: {panelBg};
            border: 1px solid {cardBorder};
            border-radius: 12px;
            padding: 18px;
            box-shadow: 0 12px 36px rgba(0,0,0,0.35);
            display: none;
            backdrop-filter: blur(16px);
            z-index: 100;
            animation: slideUp 0.2s cubic-bezier(0.16, 1, 0.3, 1);
        }}
        @keyframes slideUp {{
            from {{ transform: translateY(16px); opacity: 0; }}
            to {{ transform: translateY(0); opacity: 1; }}
        }}
        #insp-header {{ display: flex; justify-content: space-between; align-items: flex-start; margin-bottom: 8px; }}
        #insp-type {{ display: inline-block; padding: 3px 8px; border-radius: 4px; font-size: 10px; font-weight: bold; color: white; }}
        #insp-close {{ background: transparent; border: none; color: {textMuted}; cursor: pointer; font-size: 16px; padding: 2px 6px; }}
        #insp-close:hover {{ color: {textColor}; }}
        #insp-title {{ font-size: 15px; font-weight: 700; margin-bottom: 4px; line-height: 1.3; }}
        #insp-sub {{ font-size: 12px; color: {textMuted}; margin-bottom: 10px; }}
        #insp-details {{ font-size: 12px; line-height: 1.4; opacity: 0.9; margin-bottom: 14px; max-height: 120px; overflow-y: auto; }}
        
        #insp-connections {{ margin-bottom: 14px; font-size: 11px; }}
        #insp-connections-title {{ font-weight: 600; color: {textMuted}; margin-bottom: 6px; text-transform: uppercase; font-size: 10px; }}
        .conn-chips {{ display: flex; flex-wrap: wrap; gap: 4px; max-height: 80px; overflow-y: auto; }}
        .conn-chip {{ background: {btnBg}; border: 1px solid {cardBorder}; border-radius: 4px; padding: 2px 6px; font-size: 10px; cursor: pointer; }}
        .conn-chip:hover {{ background: #0284C7; color: white; }}

        .action-btn {{
            width: 100%;
            padding: 10px 14px;
            background: #0284C7;
            color: white;
            border: none;
            border-radius: 8px;
            font-size: 13px;
            font-weight: 600;
            cursor: pointer;
            display: flex;
            align-items: center;
            justify-content: center;
            gap: 8px;
            transition: background 0.15s, transform 0.1s;
        }}
        .action-btn:hover {{ background: #0369A1; transform: translateY(-1px); }}
        .action-btn:active {{ transform: translateY(0); }}

        /* Accessibility Hints Bar */
        #hint-bar {{
            position: absolute;
            bottom: 12px;
            left: 16px;
            font-size: 11px;
            color: {textMuted};
            background: {panelBg};
            padding: 4px 10px;
            border-radius: 6px;
            border: 1px solid {cardBorder};
            backdrop-filter: blur(8px);
            pointer-events: none;
        }}
    </style>
</head>
<body>
    <div id=""graph-container"">
        <svg></svg>

        <!-- Top Left: Search & Filter Pills -->
        <div id=""top-controls"">
            <div id=""search-box-container"">
                <span>🔍</span>
                <input id=""graph-search"" type=""text"" placeholder=""Filter nodes (papers, projects, topics)..."" oninput=""handleSearch(this.value)"" />
                <span id=""search-count""></span>
            </div>

            <div id=""filter-pills"">
                <div class=""pill active"" onclick=""filterCategory('all', this)"">
                    <span>All</span>
                </div>
                <div class=""pill"" onclick=""filterCategory('Paper', this)"">
                    <span class=""pill-dot"" style=""background: #0078D4;""></span>
                    <span>Papers</span>
                </div>
                <div class=""pill"" onclick=""filterCategory('Project', this)"">
                    <span class=""pill-dot"" style=""background: #8E44AD;""></span>
                    <span>Projects</span>
                </div>
                <div class=""pill"" onclick=""filterCategory('Chat', this)"">
                    <span class=""pill-dot"" style=""background: #0284C7;""></span>
                    <span>Chats</span>
                </div>
                <div class=""pill"" onclick=""filterCategory('Author', this)"">
                    <span class=""pill-dot"" style=""background: #F39C12;""></span>
                    <span>Authors</span>
                </div>
                <div class=""pill"" onclick=""filterCategory('Topic', this)"">
                    <span class=""pill-dot"" style=""background: #10B981;""></span>
                    <span>Topics</span>
                </div>
                <div class=""pill"" onclick=""filterCategory('Note', this)"">
                    <span class=""pill-dot"" style=""background: #D35400;""></span>
                    <span>Notes</span>
                </div>
            </div>
        </div>

        <!-- Top Right: Accessibility & Navigation Toolbar -->
        <div id=""toolbar"">
            <div class=""control-group"">
                <button class=""tool-btn"" title=""Zoom In (+)"" onclick=""zoomIn()"">➕</button>
                <button class=""tool-btn"" title=""Zoom Out (-)"" onclick=""zoomOut()"">➖</button>
                <button class=""tool-btn"" title=""Fit to Screen / Center (0)"" onclick=""fitToScreen()"">⛶</button>
                <button class=""tool-btn"" title=""Re-center & Stabilize (R)"" onclick=""stabilizeGraph()"">↻</button>
            </div>

            <!-- Directional Pan Controls for Direct Accessibility -->
            <div class=""control-group"">
                <div class=""d-pad"">
                    <div></div>
                    <button class=""tool-btn"" title=""Pan Up (↑)"" onclick=""pan(0, 70)"">▲</button>
                    <div></div>
                    <button class=""tool-btn"" title=""Pan Left (←)"" onclick=""pan(70, 0)"">◀</button>
                    <button class=""tool-btn"" title=""Reset View"" onclick=""fitToScreen()"">•</button>
                    <button class=""tool-btn"" title=""Pan Right (→)"" onclick=""pan(-70, 0)"">▶</button>
                    <div></div>
                    <button class=""tool-btn"" title=""Pan Down (↓)"" onclick=""pan(0, -70)"">▼</button>
                    <div></div>
                </div>
            </div>

            <div class=""control-group"">
                <button id=""btn-labels"" class=""tool-btn active"" title=""Toggle Labels (L)"" onclick=""toggleLabels()"">Aa</button>
                <button id=""btn-physics"" class=""tool-btn active"" title=""Toggle Physics (Space)"" onclick=""togglePhysics()"">⏸</button>
            </div>
        </div>

        <!-- Bottom Right: Node Details Inspector Drawer -->
        <div id=""inspector"">
            <div id=""insp-header"">
                <span id=""insp-type"">PAPER</span>
                <button id=""insp-close"" onclick=""closeInspector()"">✕</button>
            </div>
            <h3 id=""insp-title"">Title</h3>
            <p id=""insp-sub"">Subtitle</p>
            <p id=""insp-details""></p>
            
            <div id=""insp-connections"">
                <div id=""insp-connections-title"">Connected Nodes (<span id=""insp-conn-count"">0</span>)</div>
                <div id=""insp-conn-list"" class=""conn-chips""></div>
            </div>

            <button id=""insp-action"" class=""action-btn"" onclick=""executeCurrentNodeAction()"">
                <span id=""insp-action-icon"">📄</span>
                <span id=""insp-action-text"">Open in Library</span>
            </button>
        </div>

        <!-- Bottom Left: Keyboard Hints -->
        <div id=""hint-bar"">
            🖱️ Scroll to zoom • Drag to pan • Double-click node to focus • [+][-] Zoom • [0] Fit
        </div>
    </div>

    <script>
        const nodesData = {nodesJson};
        const linksData = {edgesJson};

        let selectedNode = null;
        let showLabels = true;
        let isPhysicsRunning = true;
        let activeCategory = 'all';

        const width = window.innerWidth;
        const height = window.innerHeight;

        const svg = d3.select(""svg"")
            .attr(""viewBox"", [0, 0, width, height]);

        const g = svg.append(""g"");

        // Zoom Behavior
        const zoom = d3.zoom()
            .scaleExtent([0.15, 6])
            .on(""zoom"", (event) => g.attr(""transform"", event.transform));

        svg.call(zoom);

        // Simulation setup
        const simulation = d3.forceSimulation(nodesData)
            .force(""link"", d3.forceLink(linksData).id(d => d.id).distance(d => Math.max(50, 90 / (d.weight || 1))))
            .force(""charge"", d3.forceManyBody().strength(-240).distanceMax(600))
            .force(""center"", d3.forceCenter(width / 2, height / 2))
            .force(""collide"", d3.forceCollide().radius(d => d.size + 14).iterations(2));

        // Links
        const link = g.append(""g"")
            .selectAll("".link"")
            .data(linksData)
            .join(""line"")
            .attr(""class"", ""link"")
            .attr(""stroke-width"", d => Math.max(1.2, (d.weight || 1) * 1.5));

        // Nodes
        const node = g.append(""g"")
            .selectAll("".node"")
            .data(nodesData)
            .join(""g"")
            .attr(""class"", ""node"")
            .call(d3.drag()
                .on(""start"", dragstarted)
                .on(""drag"", dragged)
                .on(""end"", dragended));

        node.append(""circle"")
            .attr(""r"", d => d.size)
            .attr(""fill"", d => d.color)
            .on(""click"", (event, d) => {{
                event.stopPropagation();
                selectNode(d);
            }})
            .on(""dblclick"", (event, d) => {{
                event.stopPropagation();
                focusNode(d);
            }})
            .on(""mouseover"", (event, d) => highlightNeighbors(d))
            .on(""mouseout"", () => resetHighlight());

        const labels = node.append(""text"")
            .attr(""dx"", d => d.size + 5)
            .attr(""dy"", "".35em"")
            .text(d => d.label);

        simulation.on(""tick"", () => {{
            link
                .attr(""x1"", d => d.source.x)
                .attr(""y1"", d => d.source.y)
                .attr(""x2"", d => d.target.x)
                .attr(""y2"", d => d.target.y);

            node
                .attr(""transform"", d => `translate(${{d.x}},${{d.y}})`);
        }});

        // Background click clears selection
        svg.on(""click"", () => {{
            closeInspector();
            resetHighlight();
        }});

        // Auto-fit on initial load after simulation warms up
        setTimeout(() => {{
            fitToScreen();
        }}, 400);

        // Accessibility & Zoom Controls
        function zoomIn() {{
            svg.transition().duration(300).call(zoom.scaleBy, 1.35);
        }}

        function zoomOut() {{
            svg.transition().duration(300).call(zoom.scaleBy, 0.75);
        }}

        function pan(dx, dy) {{
            svg.transition().duration(250).call(zoom.translateBy, dx, dy);
        }}

        function fitToScreen() {{
            if (nodesData.length === 0) return;

            let minX = Infinity, maxX = -Infinity, minY = Infinity, maxY = -Infinity;
            nodesData.forEach(d => {{
                if (d.x < minX) minX = d.x;
                if (d.x > maxX) maxX = d.x;
                if (d.y < minY) minY = d.y;
                if (d.y > maxY) maxY = d.y;
            }});

            const dx = Math.max(maxX - minX, 100);
            const dy = Math.max(maxY - minY, 100);
            const midX = (minX + maxX) / 2;
            const midY = (minY + maxY) / 2;

            const scale = Math.min(width / (dx + 160), height / (dy + 160), 2.2);
            const transform = d3.zoomIdentity
                .translate(width / 2, height / 2)
                .scale(scale)
                .translate(-midX, -midY);

            svg.transition().duration(600).call(zoom.transform, transform);
        }}

        function focusNode(d) {{
            const transform = d3.zoomIdentity
                .translate(width / 2, height / 2)
                .scale(1.8)
                .translate(-d.x, -d.y);

            svg.transition().duration(500).call(zoom.transform, transform);
            selectNode(d);
        }}

        function stabilizeGraph() {{
            simulation.alpha(0.8).restart();
            fitToScreen();
        }}

        function toggleLabels() {{
            showLabels = !showLabels;
            labels.style(""opacity"", showLabels ? 1 : 0);
            document.getElementById('btn-labels').classList.toggle('active', showLabels);
        }}

        function togglePhysics() {{
            isPhysicsRunning = !isPhysicsRunning;
            if (isPhysicsRunning) {{
                simulation.restart();
                document.getElementById('btn-physics').innerText = '⏸';
                document.getElementById('btn-physics').classList.add('active');
            }} else {{
                simulation.stop();
                document.getElementById('btn-physics').innerText = '▶';
                document.getElementById('btn-physics').classList.remove('active');
            }}
        }}

        // Neighbor Highlighting
        function highlightNeighbors(d) {{
            if (selectedNode) return;

            const neighborIds = new Set();
            neighborIds.add(d.id);

            link.each(function(l) {{
                const isConnected = l.source.id === d.id || l.target.id === d.id;
                if (isConnected) {{
                    neighborIds.add(l.source.id);
                    neighborIds.add(l.target.id);
                }}
            }});

            node.classed(""dimmed"", n => !neighborIds.has(n.id));
            node.classed(""highlight"", n => neighborIds.has(n.id) && n.id !== d.id);
            link.classed(""highlight"", l => l.source.id === d.id || l.target.id === d.id);
            link.classed(""dimmed"", l => l.source.id !== d.id && l.target.id !== d.id);
        }}

        function resetHighlight() {{
            if (selectedNode) return;
            node.classed(""dimmed"", false).classed(""highlight"", false);
            link.classed(""dimmed"", false).classed(""highlight"", false);
        }}

        // Node Selection & Inspector
        function selectNode(d) {{
            selectedNode = d;
            node.classed(""selected"", n => n.id === d.id);

            const connectedNodes = [];
            link.each(function(l) {{
                if (l.source.id === d.id) connectedNodes.push(l.target);
                else if (l.target.id === d.id) connectedNodes.push(l.source);
            }});

            const neighborIds = new Set(connectedNodes.map(n => n.id));
            neighborIds.add(d.id);
            node.classed(""dimmed"", n => !neighborIds.has(n.id));
            link.classed(""highlight"", l => l.source.id === d.id || l.target.id === d.id);
            link.classed(""dimmed"", l => l.source.id !== d.id && l.target.id !== d.id);

            const insp = document.getElementById('inspector');
            insp.style.display = 'block';
            document.getElementById('insp-title').innerText = d.label;
            document.getElementById('insp-sub').innerText = d.subtitle || '';
            document.getElementById('insp-details').innerText = d.details || '';

            const typeBadge = document.getElementById('insp-type');
            typeBadge.innerText = d.type.toUpperCase();
            typeBadge.style.backgroundColor = d.color;

            // Render Connected Chips
            document.getElementById('insp-conn-count').innerText = connectedNodes.length;
            const connList = document.getElementById('insp-conn-list');
            connList.innerHTML = '';
            connectedNodes.slice(0, 10).forEach(cn => {{
                const chip = document.createElement('span');
                chip.className = 'conn-chip';
                chip.innerText = cn.label;
                chip.onclick = (e) => {{
                    e.stopPropagation();
                    focusNode(cn);
                }};
                connList.appendChild(chip);
            }});

            // Action Button configuration
            const actionBtn = document.getElementById('insp-action');
            const actionIcon = document.getElementById('insp-action-icon');
            const actionText = document.getElementById('insp-action-text');

            if (d.type === 'Paper' && d.paperId) {{
                actionBtn.style.display = 'flex';
                actionIcon.innerText = '📄';
                actionText.innerText = 'Open in Library';
            }} else if (d.type === 'Project' && d.projectId) {{
                actionBtn.style.display = 'flex';
                actionIcon.innerText = '📁';
                actionText.innerText = 'Open Project Binder';
            }} else if (d.type === 'Chat' && d.chatSessionId) {{
                actionBtn.style.display = 'flex';
                actionIcon.innerText = '💬';
                actionText.innerText = 'Open Research Chat';
            }} else if (d.type === 'Note' && d.projectId) {{
                actionBtn.style.display = 'flex';
                actionIcon.innerText = '📝';
                actionText.innerText = 'Open in Project';
            }} else {{
                actionBtn.style.display = 'none';
            }}
        }}

        function closeInspector() {{
            selectedNode = null;
            document.getElementById('inspector').style.display = 'none';
            node.classed(""selected"", false).classed(""dimmed"", false).classed(""highlight"", false);
            link.classed(""dimmed"", false).classed(""highlight"", false);
        }}

        function executeCurrentNodeAction() {{
            if (!selectedNode || !window.chrome || !window.chrome.webview) return;

            if (selectedNode.type === 'Paper' && selectedNode.paperId) {{
                window.chrome.webview.postMessage(JSON.stringify({{ action: 'openPaper', paperId: selectedNode.paperId }}));
            }} else if (selectedNode.type === 'Project' && selectedNode.projectId) {{
                window.chrome.webview.postMessage(JSON.stringify({{ action: 'openProject', projectId: selectedNode.projectId }}));
            }} else if (selectedNode.type === 'Chat' && selectedNode.chatSessionId) {{
                window.chrome.webview.postMessage(JSON.stringify({{ action: 'openChat', sessionId: selectedNode.chatSessionId }}));
            }} else if (selectedNode.type === 'Note' && selectedNode.projectId) {{
                window.chrome.webview.postMessage(JSON.stringify({{ action: 'openProject', projectId: selectedNode.projectId }}));
            }}
        }}

        // Category Filter
        function filterCategory(type, pillEl) {{
            activeCategory = type;
            document.querySelectorAll('.pill').forEach(p => p.classList.remove('active'));
            pillEl.classList.add('active');

            if (type === 'all') {{
                node.style(""display"", ""block"");
                link.style(""display"", ""block"");
            }} else {{
                const matchedNodeIds = new Set();
                node.each(function(d) {{
                    const match = d.type === type;
                    d3.select(this).style(""display"", match ? ""block"" : ""none"");
                    if (match) matchedNodeIds.add(d.id);
                }});

                link.each(function(l) {{
                    const match = matchedNodeIds.has(l.source.id) || matchedNodeIds.has(l.target.id);
                    d3.select(this).style(""display"", match ? ""block"" : ""none"");
                }});
            }}
        }}

        // Instant Search
        function handleSearch(query) {{
            const q = query.trim().toLowerCase();
            const countEl = document.getElementById('search-count');

            if (!q) {{
                countEl.innerText = '';
                node.classed(""dimmed"", false);
                link.classed(""dimmed"", false);
                return;
            }}

            let matches = 0;
            const matchIds = new Set();

            node.each(function(d) {{
                const isMatch = d.label.toLowerCase().includes(q) ||
                                (d.subtitle && d.subtitle.toLowerCase().includes(q)) ||
                                (d.details && d.details.toLowerCase().includes(q));
                if (isMatch) {{
                    matches++;
                    matchIds.add(d.id);
                }}
            }});

            countEl.innerText = `${{matches}} found`;
            node.classed(""dimmed"", d => !matchIds.has(d.id));
            link.classed(""dimmed"", l => !matchIds.has(l.source.id) && !matchIds.has(l.target.id));
        }}

        // Keyboard Shortcuts
        window.addEventListener('keydown', (e) => {{
            if (e.target.tagName === 'INPUT') return;

            if (e.key === '+' || e.key === '=') zoomIn();
            else if (e.key === '-' || e.key === '_') zoomOut();
            else if (e.key === '0' || e.key === 'Home') fitToScreen();
            else if (e.key === 'r' || e.key === 'R') stabilizeGraph();
            else if (e.key === 'l' || e.key === 'L') toggleLabels();
            else if (e.key === ' ') {{ e.preventDefault(); togglePhysics(); }}
            else if (e.key === 'ArrowUp') pan(0, 50);
            else if (e.key === 'ArrowDown') pan(0, -50);
            else if (e.key === 'ArrowLeft') pan(50, 0);
            else if (e.key === 'ArrowRight') pan(-50, 0);
            else if (e.key === 'Escape') closeInspector();
        }});

        // D3 Drag Event Handlers
        function dragstarted(event) {{
            if (!event.active && isPhysicsRunning) simulation.alphaTarget(0.3).restart();
            event.subject.fx = event.subject.x;
            event.subject.fy = event.subject.y;
        }}

        function dragged(event) {{
            event.subject.fx = event.x;
            event.subject.fy = event.y;
        }}

        function dragended(event) {{
            if (!event.active && isPhysicsRunning) simulation.alphaTarget(0);
            event.subject.fx = null;
            event.subject.fy = null;
        }}
    </script>
</body>
</html>";
        }

        public Task ExtractRelationshipsAsync(string documentId, string textContent)
        {
            return Task.CompletedTask;
        }

        public Task<List<GraphNode>> GetGraphAsync()
        {
            return Task.FromResult(_inMemoryGraph);
        }
    }
}
