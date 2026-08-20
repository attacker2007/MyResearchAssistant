using System.Collections.Generic;
using System.Threading.Tasks;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public interface IProjectService
    {
        Task<List<ProjectModel>> GetProjectsAsync();
        Task<ProjectModel?> GetProjectByIdAsync(string id);
        Task<ProjectModel> CreateProjectAsync(string name, string description = "");
        Task UpdateProjectAsync(ProjectModel project);
        Task DeleteProjectAsync(string id);

        Task AddResourceToProjectAsync(string projectId, string paperId);
        Task RemoveResourceFromProjectAsync(string projectId, string paperId);
        Task<List<PaperModel>> GetProjectResourcesAsync(string projectId);

        Task AddNoteToProjectAsync(string projectId, ProjectNoteModel note);
        Task UpdateNoteInProjectAsync(string projectId, ProjectNoteModel note);
        Task DeleteNoteFromProjectAsync(string projectId, string noteId);

        Task AddAnnotationToProjectAsync(string projectId, ProjectAnnotationModel annotation);
        Task DeleteAnnotationFromProjectAsync(string projectId, string annotationId);

        Task AddChatSessionToProjectAsync(string projectId, string chatSessionId);
        Task RemoveChatSessionFromProjectAsync(string projectId, string chatSessionId);
    }
}
