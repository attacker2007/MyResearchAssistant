using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace MyResearchAssistant.Models
{
    public class ProjectNoteModel : INotifyPropertyChanged
    {
        private string _id = Guid.NewGuid().ToString();
        private string _title = "Untitled Note";
        private string _content = string.Empty;
        private DateTime _createdAt = DateTime.Now;
        private DateTime _updatedAt = DateTime.Now;

        public string Id
        {
            get => _id;
            set { if (_id != value) { _id = value; OnPropertyChanged(); } }
        }

        public string Title
        {
            get => _title;
            set { if (_title != value) { _title = value; OnPropertyChanged(); } }
        }

        public string Content
        {
            get => _content;
            set { if (_content != value) { _content = value; OnPropertyChanged(); } }
        }

        public DateTime CreatedAt
        {
            get => _createdAt;
            set { if (_createdAt != value) { _createdAt = value; OnPropertyChanged(); } }
        }

        public DateTime UpdatedAt
        {
            get => _updatedAt;
            set { if (_updatedAt != value) { _updatedAt = value; OnPropertyChanged(); OnPropertyChanged(nameof(FormattedUpdatedAt)); } }
        }

        public string FormattedUpdatedAt => UpdatedAt.ToString("MMM d, yyyy h:mm tt");

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public class ProjectAnnotationModel : INotifyPropertyChanged
    {
        private string _id = Guid.NewGuid().ToString();
        private string _targetDocId = string.Empty;
        private string _targetDocTitle = string.Empty;
        private string _excerpt = string.Empty;
        private string _comment = string.Empty;
        private string _color = "#FFD700"; // Yellow default
        private DateTime _createdAt = DateTime.Now;

        public string Id
        {
            get => _id;
            set { if (_id != value) { _id = value; OnPropertyChanged(); } }
        }

        public string TargetDocId
        {
            get => _targetDocId;
            set { if (_targetDocId != value) { _targetDocId = value; OnPropertyChanged(); } }
        }

        public string TargetDocTitle
        {
            get => _targetDocTitle;
            set { if (_targetDocTitle != value) { _targetDocTitle = value; OnPropertyChanged(); } }
        }

        public string Excerpt
        {
            get => _excerpt;
            set { if (_excerpt != value) { _excerpt = value; OnPropertyChanged(); } }
        }

        public string Comment
        {
            get => _comment;
            set { if (_comment != value) { _comment = value; OnPropertyChanged(); } }
        }

        public string Color
        {
            get => _color;
            set { if (_color != value) { _color = value; OnPropertyChanged(); } }
        }

        public DateTime CreatedAt
        {
            get => _createdAt;
            set { if (_createdAt != value) { _createdAt = value; OnPropertyChanged(); OnPropertyChanged(nameof(FormattedCreatedAt)); } }
        }

        public string FormattedCreatedAt => CreatedAt.ToString("MMM d, yyyy h:mm tt");

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public class ProjectModel : INotifyPropertyChanged
    {
        private string _id = Guid.NewGuid().ToString();
        private string _name = "New Research Project";
        private string _description = string.Empty;
        private DateTime _createdAt = DateTime.Now;
        private DateTime _updatedAt = DateTime.Now;
        private List<string> _resourceItemIds = new();
        private List<string> _chatSessionIds = new();
        private List<ProjectNoteModel> _notes = new();
        private List<ProjectAnnotationModel> _annotations = new();

        public string Id
        {
            get => _id;
            set { if (_id != value) { _id = value; OnPropertyChanged(); } }
        }

        public string Name
        {
            get => _name;
            set { if (_name != value) { _name = value; OnPropertyChanged(); } }
        }

        public string Description
        {
            get => _description;
            set { if (_description != value) { _description = value; OnPropertyChanged(); } }
        }

        public DateTime CreatedAt
        {
            get => _createdAt;
            set { if (_createdAt != value) { _createdAt = value; OnPropertyChanged(); } }
        }

        public DateTime UpdatedAt
        {
            get => _updatedAt;
            set { if (_updatedAt != value) { _updatedAt = value; OnPropertyChanged(); OnPropertyChanged(nameof(FormattedUpdatedAt)); } }
        }

        public string FormattedUpdatedAt => UpdatedAt.ToString("MMM d, yyyy");

        public List<string> ResourceItemIds
        {
            get => _resourceItemIds;
            set { if (_resourceItemIds != value) { _resourceItemIds = value; OnPropertyChanged(); OnPropertyChanged(nameof(ResourceCount)); } }
        }

        public int ResourceCount => ResourceItemIds?.Count ?? 0;

        public List<string> ChatSessionIds
        {
            get => _chatSessionIds;
            set { if (_chatSessionIds != value) { _chatSessionIds = value; OnPropertyChanged(); OnPropertyChanged(nameof(ChatCount)); } }
        }

        public int ChatCount => ChatSessionIds?.Count ?? 0;

        public List<ProjectNoteModel> Notes
        {
            get => _notes;
            set { if (_notes != value) { _notes = value; OnPropertyChanged(); OnPropertyChanged(nameof(NoteCount)); } }
        }

        public int NoteCount => Notes?.Count ?? 0;

        public List<ProjectAnnotationModel> Annotations
        {
            get => _annotations;
            set { if (_annotations != value) { _annotations = value; OnPropertyChanged(); OnPropertyChanged(nameof(AnnotationCount)); } }
        }

        public int AnnotationCount => Annotations?.Count ?? 0;

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
