using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;

namespace MyResearchAssistant.Models
{
    public class ChatMessageModel : INotifyPropertyChanged
    {
        private string _content = string.Empty;
        private bool _isThinking;
        private string _thinkingStep = "Processing research query...";
        private double _durationSeconds;
        private double _elapsedSeconds;
        private List<string> _citations = new();

        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string SessionId { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty; // "You" or "Assistant"
        public bool IsUser => Role == "You";
        public bool IsAssistant => Role == "Assistant";

        public Visibility UserAvatarVisibility => IsUser ? Visibility.Visible : Visibility.Collapsed;
        public Visibility AssistantAvatarVisibility => IsAssistant ? Visibility.Visible : Visibility.Collapsed;

        public string Content
        {
            get => _content;
            set { if (_content != value) { _content = value; OnPropertyChanged(); } }
        }

        public bool IsThinking
        {
            get => _isThinking;
            set 
            { 
                if (_isThinking != value) 
                { 
                    _isThinking = value; 
                    OnPropertyChanged(); 
                    OnPropertyChanged(nameof(IsNotThinking)); 
                    OnPropertyChanged(nameof(ThinkingVisibility)); 
                    OnPropertyChanged(nameof(ContentVisibility)); 
                } 
            }
        }

        public bool IsNotThinking => !IsThinking;
        public Visibility ThinkingVisibility => IsThinking ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ContentVisibility => IsThinking ? Visibility.Collapsed : Visibility.Visible;

        public string ThinkingStep
        {
            get => _thinkingStep;
            set { if (_thinkingStep != value) { _thinkingStep = value; OnPropertyChanged(); } }
        }

        public double ElapsedSeconds
        {
            get => _elapsedSeconds;
            set 
            { 
                if (Math.Abs(_elapsedSeconds - value) > 0.01) 
                { 
                    _elapsedSeconds = value; 
                    OnPropertyChanged(); 
                    OnPropertyChanged(nameof(LiveElapsedFormatted)); 
                } 
            }
        }

        public string LiveElapsedFormatted => $"{ElapsedSeconds:F1}s";

        public DateTime Timestamp { get; set; } = DateTime.Now;
        public string FormattedTime => Timestamp.ToString("h:mm tt");
        public string Mode { get; set; } = "RAG"; // "RAG" or "General"

        public double DurationSeconds
        {
            get => _durationSeconds;
            set 
            { 
                if (Math.Abs(_durationSeconds - value) > 0.01) 
                { 
                    _durationSeconds = value; 
                    OnPropertyChanged(); 
                    OnPropertyChanged(nameof(ResponseStats)); 
                    OnPropertyChanged(nameof(HasStats)); 
                } 
            }
        }

        public string ResponseStats => DurationSeconds > 0 ? $"{DurationSeconds:F1}s" : string.Empty;
        public bool HasStats => !string.IsNullOrEmpty(ResponseStats) && Role == "Assistant";

        public List<string> Citations
        {
            get => _citations;
            set { _citations = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasCitations)); }
        }

        public bool HasCitations => Citations != null && Citations.Count > 0;
        public string ActionLabel => IsUser ? "Prompt" : "Response";
        public string CopyTooltip => IsUser ? "Copy prompt text to clipboard" : "Copy AI response to clipboard";

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public class ChatSession : INotifyPropertyChanged
    {
        private string _title = "New Research Chat";
        private DateTime _updatedAt = DateTime.Now;

        public string Id { get; set; } = Guid.NewGuid().ToString();

        public string Title
        {
            get => _title;
            set { if (_title != value) { _title = value; OnPropertyChanged(); } }
        }

        public DateTime CreatedAt { get; set; } = DateTime.Now;

        public DateTime UpdatedAt
        {
            get => _updatedAt;
            set { if (_updatedAt != value) { _updatedAt = value; OnPropertyChanged(); } }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
