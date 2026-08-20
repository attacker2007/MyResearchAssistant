using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public class ProjectService : IProjectService
    {
        private readonly ILogger<ProjectService> _logger;
        private readonly IZoteroSyncService _zoteroSync;
        private readonly ICustomPaperService _customPaperService;
        private readonly string _storageFilePath;
        private readonly List<ProjectModel> _projects = new();
        private readonly object _lockObj = new();

        public ProjectService(
            ILogger<ProjectService> logger,
            IZoteroSyncService zoteroSync,
            ICustomPaperService customPaperService)
        {
            _logger = logger;
            _zoteroSync = zoteroSync;
            _customPaperService = customPaperService;

            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var folder = Path.Combine(appData, "MyResearchAssistant");
            Directory.CreateDirectory(folder);
            _storageFilePath = Path.Combine(folder, "projects.json");

            LoadProjectsFromFile();
        }

        private void LoadProjectsFromFile()
        {
            lock (_lockObj)
            {
                try
                {
                    if (File.Exists(_storageFilePath))
                    {
                        var json = File.ReadAllText(_storageFilePath);
                        var list = JsonSerializer.Deserialize<List<ProjectModel>>(json);
                        if (list != null)
                        {
                            _projects.Clear();
                            _projects.AddRange(list);
                        }
                    }

                    if (_projects.Count == 0)
                    {
                        // Create a default initial project
                        var defaultProj = new ProjectModel
                        {
                            Id = Guid.NewGuid().ToString(),
                            Name = "Literature Review & Synthesis",
                            Description = "Primary workspace for cross-paper literature review, research notes, and synthesis.",
                            CreatedAt = DateTime.Now,
                            UpdatedAt = DateTime.Now,
                            Notes = new List<ProjectNoteModel>
                            {
                                new ProjectNoteModel
                                {
                                    Title = "Research Objectives",
                                    Content = "Key questions to investigate:\n1. What are the latest state-of-the-art architectures?\n2. How do empirical benchmarks compare?\n3. Identify core methodology gaps.",
                                    CreatedAt = DateTime.Now,
                                    UpdatedAt = DateTime.Now
                                }
                            }
                        };
                        _projects.Add(defaultProj);
                        SaveProjectsToFile();
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to load projects from file.");
                }
            }
        }

        private void SaveProjectsToFile()
        {
            try
            {
                var json = JsonSerializer.Serialize(_projects, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_storageFilePath, json);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to save projects to disk.");
            }
        }

        public Task<List<ProjectModel>> GetProjectsAsync()
        {
            lock (_lockObj)
            {
                return Task.FromResult(_projects.OrderByDescending(p => p.UpdatedAt).ToList());
            }
        }

        public Task<ProjectModel?> GetProjectByIdAsync(string id)
        {
            lock (_lockObj)
            {
                var project = _projects.FirstOrDefault(p => p.Id == id);
                return Task.FromResult(project);
            }
        }

        public Task<ProjectModel> CreateProjectAsync(string name, string description = "")
        {
            lock (_lockObj)
            {
                var project = new ProjectModel
                {
                    Id = Guid.NewGuid().ToString(),
                    Name = !string.IsNullOrWhiteSpace(name) ? name : $"Project {DateTime.Now:yyyy-MM-dd}",
                    Description = description ?? string.Empty,
                    CreatedAt = DateTime.Now,
                    UpdatedAt = DateTime.Now,
                    ResourceItemIds = new List<string>(),
                    ChatSessionIds = new List<string>(),
                    Notes = new List<ProjectNoteModel>(),
                    Annotations = new List<ProjectAnnotationModel>()
                };

                _projects.Add(project);
                SaveProjectsToFile();
                return Task.FromResult(project);
            }
        }

        public Task UpdateProjectAsync(ProjectModel project)
        {
            lock (_lockObj)
            {
                var existing = _projects.FirstOrDefault(p => p.Id == project.Id);
                if (existing != null)
                {
                    existing.Name = project.Name;
                    existing.Description = project.Description;
                    existing.UpdatedAt = DateTime.Now;
                    existing.ResourceItemIds = project.ResourceItemIds;
                    existing.ChatSessionIds = project.ChatSessionIds;
                    existing.Notes = project.Notes;
                    existing.Annotations = project.Annotations;
                    SaveProjectsToFile();
                }
            }
            return Task.CompletedTask;
        }

        public Task DeleteProjectAsync(string id)
        {
            lock (_lockObj)
            {
                _projects.RemoveAll(p => p.Id == id);
                SaveProjectsToFile();
            }
            return Task.CompletedTask;
        }

        public Task AddResourceToProjectAsync(string projectId, string paperId)
        {
            lock (_lockObj)
            {
                var project = _projects.FirstOrDefault(p => p.Id == projectId);
                if (project != null)
                {
                    if (!project.ResourceItemIds.Contains(paperId))
                    {
                        project.ResourceItemIds.Add(paperId);
                        project.UpdatedAt = DateTime.Now;
                        SaveProjectsToFile();
                    }
                }
            }
            return Task.CompletedTask;
        }

        public Task RemoveResourceFromProjectAsync(string projectId, string paperId)
        {
            lock (_lockObj)
            {
                var project = _projects.FirstOrDefault(p => p.Id == projectId);
                if (project != null)
                {
                    if (project.ResourceItemIds.Remove(paperId))
                    {
                        project.UpdatedAt = DateTime.Now;
                        SaveProjectsToFile();
                    }
                }
            }
            return Task.CompletedTask;
        }

        public async Task<List<PaperModel>> GetProjectResourcesAsync(string projectId)
        {
            List<string> ids;
            lock (_lockObj)
            {
                var project = _projects.FirstOrDefault(p => p.Id == projectId);
                if (project == null || project.ResourceItemIds.Count == 0)
                {
                    return new List<PaperModel>();
                }
                ids = new List<string>(project.ResourceItemIds);
            }

            var allPapers = await _zoteroSync.GetPapersAsync();
            var idSet = new HashSet<string>(ids);
            return allPapers.Where(p => idSet.Contains(p.ItemId)).ToList();
        }

        public Task AddNoteToProjectAsync(string projectId, ProjectNoteModel note)
        {
            lock (_lockObj)
            {
                var project = _projects.FirstOrDefault(p => p.Id == projectId);
                if (project != null)
                {
                    note.Id = string.IsNullOrWhiteSpace(note.Id) ? Guid.NewGuid().ToString() : note.Id;
                    note.CreatedAt = DateTime.Now;
                    note.UpdatedAt = DateTime.Now;
                    project.Notes.Add(note);
                    project.UpdatedAt = DateTime.Now;
                    SaveProjectsToFile();
                }
            }
            return Task.CompletedTask;
        }

        public Task UpdateNoteInProjectAsync(string projectId, ProjectNoteModel note)
        {
            lock (_lockObj)
            {
                var project = _projects.FirstOrDefault(p => p.Id == projectId);
                if (project != null)
                {
                    var existing = project.Notes.FirstOrDefault(n => n.Id == note.Id);
                    if (existing != null)
                    {
                        existing.Title = note.Title;
                        existing.Content = note.Content;
                        existing.UpdatedAt = DateTime.Now;
                        project.UpdatedAt = DateTime.Now;
                        SaveProjectsToFile();
                    }
                }
            }
            return Task.CompletedTask;
        }

        public Task DeleteNoteFromProjectAsync(string projectId, string noteId)
        {
            lock (_lockObj)
            {
                var project = _projects.FirstOrDefault(p => p.Id == projectId);
                if (project != null)
                {
                    project.Notes.RemoveAll(n => n.Id == noteId);
                    project.UpdatedAt = DateTime.Now;
                    SaveProjectsToFile();
                }
            }
            return Task.CompletedTask;
        }

        public Task AddAnnotationToProjectAsync(string projectId, ProjectAnnotationModel annotation)
        {
            lock (_lockObj)
            {
                var project = _projects.FirstOrDefault(p => p.Id == projectId);
                if (project != null)
                {
                    annotation.Id = string.IsNullOrWhiteSpace(annotation.Id) ? Guid.NewGuid().ToString() : annotation.Id;
                    annotation.CreatedAt = DateTime.Now;
                    project.Annotations.Add(annotation);
                    project.UpdatedAt = DateTime.Now;
                    SaveProjectsToFile();
                }
            }
            return Task.CompletedTask;
        }

        public Task DeleteAnnotationFromProjectAsync(string projectId, string annotationId)
        {
            lock (_lockObj)
            {
                var project = _projects.FirstOrDefault(p => p.Id == projectId);
                if (project != null)
                {
                    project.Annotations.RemoveAll(a => a.Id == annotationId);
                    project.UpdatedAt = DateTime.Now;
                    SaveProjectsToFile();
                }
            }
            return Task.CompletedTask;
        }

        public Task AddChatSessionToProjectAsync(string projectId, string chatSessionId)
        {
            lock (_lockObj)
            {
                var project = _projects.FirstOrDefault(p => p.Id == projectId);
                if (project != null)
                {
                    if (!project.ChatSessionIds.Contains(chatSessionId))
                    {
                        project.ChatSessionIds.Add(chatSessionId);
                        project.UpdatedAt = DateTime.Now;
                        SaveProjectsToFile();
                    }
                }
            }
            return Task.CompletedTask;
        }

        public Task RemoveChatSessionFromProjectAsync(string projectId, string chatSessionId)
        {
            lock (_lockObj)
            {
                var project = _projects.FirstOrDefault(p => p.Id == projectId);
                if (project != null)
                {
                    if (project.ChatSessionIds.Remove(chatSessionId))
                    {
                        project.UpdatedAt = DateTime.Now;
                        SaveProjectsToFile();
                    }
                }
            }
            return Task.CompletedTask;
        }
    }
}
