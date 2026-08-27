using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MyResearchAssistant.Models;
using MyResearchAssistant.Services;

namespace MyResearchAssistant.Views
{
    public sealed partial class ProjectsPage : Page
    {
        private readonly IProjectService _projectService;
        private readonly IZoteroSyncService _zoteroSync;
        private readonly ICustomPaperService _customPaperService;
        private readonly IChatHistoryService _chatHistoryService;

        public ObservableCollection<ProjectModel> Projects { get; } = new();
        public ObservableCollection<PaperModel> ProjectResources { get; } = new();
        public ObservableCollection<ProjectNoteModel> ProjectNotes { get; } = new();
        public ObservableCollection<ProjectAnnotationModel> ProjectAnnotations { get; } = new();
        public ObservableCollection<ChatSession> ProjectChats { get; } = new();

        private ProjectModel? _selectedProject;
        private ProjectNoteModel? _selectedNote;
        private List<ProjectModel> _allProjects = new();

        public ProjectsPage()
        {
            InitializeComponent();

            var host = ((App)Application.Current).Host;
            _projectService = host.Services.GetRequiredService<IProjectService>();
            _zoteroSync = host.Services.GetRequiredService<IZoteroSyncService>();
            _customPaperService = host.Services.GetRequiredService<ICustomPaperService>();
            _chatHistoryService = host.Services.GetRequiredService<IChatHistoryService>();

            ProjectsListView.ItemsSource = Projects;
            ProjectResourcesListView.ItemsSource = ProjectResources;
            ProjectNotesListView.ItemsSource = ProjectNotes;
            ProjectAnnotationsListView.ItemsSource = ProjectAnnotations;
            ProjectChatsListView.ItemsSource = ProjectChats;

            this.Loaded += async (s, e) => await LoadProjectsAsync();
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter is string targetProjectId && !string.IsNullOrWhiteSpace(targetProjectId))
            {
                if (targetProjectId == "NEW_PROJECT")
                {
                    await LoadProjectsAsync();
                    NewProject_Click(this, new RoutedEventArgs());
                }
                else
                {
                    await LoadProjectsAsync(targetProjectId);
                }
            }
            else if (e.Parameter is ProjectModel proj)
            {
                await LoadProjectsAsync(proj.Id);
            }
        }

        private async Task LoadProjectsAsync(string? selectProjectId = null)
        {
            _allProjects = await _projectService.GetProjectsAsync();
            FilterProjects();

            if (_allProjects.Count > 0)
            {
                var toSelect = !string.IsNullOrWhiteSpace(selectProjectId)
                    ? _allProjects.FirstOrDefault(p => p.Id == selectProjectId) ?? _allProjects[0]
                    : _allProjects[0];
                ProjectsListView.SelectedItem = toSelect;
            }
            else
            {
                _selectedProject = null;
                UpdateDetailView();
            }
        }

        private void FilterProjects()
        {
            var q = ProjectSearchBox?.Text?.Trim().ToLowerInvariant() ?? "";
            Projects.Clear();

            var matches = string.IsNullOrWhiteSpace(q)
                ? _allProjects
                : _allProjects.Where(p => p.Name.ToLowerInvariant().Contains(q) || (p.Description != null && p.Description.ToLowerInvariant().Contains(q)));

            foreach (var p in matches)
            {
                Projects.Add(p);
            }
        }

        private void ProjectSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            FilterProjects();
        }

        private async void ProjectsListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ProjectsListView.SelectedItem is ProjectModel proj)
            {
                _selectedProject = proj;
                await RefreshSelectedProjectViewAsync();
            }
        }

        private async Task RefreshSelectedProjectViewAsync()
        {
            if (_selectedProject == null)
            {
                UpdateDetailView();
                return;
            }

            ProjectTitleBox.Text = _selectedProject.Name;
            ProjectDescBox.Text = _selectedProject.Description ?? string.Empty;

            // Load Resources
            var resources = await _projectService.GetProjectResourcesAsync(_selectedProject.Id);
            ProjectResources.Clear();
            foreach (var r in resources)
            {
                ProjectResources.Add(r);
            }
            ResourceCountSummaryText.Text = $"{ProjectResources.Count} Attached Resources";

            // Load Notes
            ProjectNotes.Clear();
            if (_selectedProject.Notes != null)
            {
                foreach (var n in _selectedProject.Notes.OrderByDescending(x => x.UpdatedAt))
                {
                    ProjectNotes.Add(n);
                }
            }

            if (ProjectNotes.Count > 0)
            {
                ProjectNotesListView.SelectedItem = ProjectNotes[0];
            }
            else
            {
                _selectedNote = null;
                NoteTitleBox.Text = string.Empty;
                NoteContentBox.Text = string.Empty;
                NoteStatusText.Text = string.Empty;
            }

            // Load Annotations
            ProjectAnnotations.Clear();
            if (_selectedProject.Annotations != null)
            {
                foreach (var a in _selectedProject.Annotations.OrderByDescending(x => x.CreatedAt))
                {
                    ProjectAnnotations.Add(a);
                }
            }

            // Load Linked Chats
            ProjectChats.Clear();
            var allSessions = await _chatHistoryService.GetSessionsAsync();
            var linkedIds = new HashSet<string>(_selectedProject.ChatSessionIds ?? new List<string>());
            foreach (var s in allSessions.Where(x => linkedIds.Contains(x.Id)))
            {
                ProjectChats.Add(s);
            }

            UpdateDetailView();
        }

        private void UpdateDetailView()
        {
            if (_selectedProject == null)
            {
                ProjectTabView.Visibility = Visibility.Collapsed;
                NoProjectSelectedState.Visibility = Visibility.Visible;
            }
            else
            {
                ProjectTabView.Visibility = Visibility.Visible;
                NoProjectSelectedState.Visibility = Visibility.Collapsed;
            }
        }

        private async void ProjectDetails_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_selectedProject == null) return;
            var name = ProjectTitleBox.Text.Trim();
            var desc = ProjectDescBox.Text.Trim();

            if (!string.IsNullOrWhiteSpace(name))
            {
                _selectedProject.Name = name;
                _selectedProject.Description = desc;
                await _projectService.UpdateProjectAsync(_selectedProject);
            }
        }

        private async void NewProject_Click(object sender, RoutedEventArgs e)
        {
            var nameBox = new TextBox { PlaceholderText = "e.g., Quantum Machine Learning Review", Header = "Project Name", Margin = new Thickness(0, 0, 0, 10) };
            var descBox = new TextBox { PlaceholderText = "Optional brief description or research goals...", Header = "Description", AcceptsReturn = true, Height = 80, TextWrapping = TextWrapping.Wrap };

            var panel = new StackPanel { Spacing = 8, Width = 380 };
            panel.Children.Add(nameBox);
            panel.Children.Add(descBox);

            var dialog = new ContentDialog
            {
                Title = "Create New Research Project",
                Content = panel,
                PrimaryButtonText = "Create Project",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = this.XamlRoot
            };

            var res = await dialog.ShowAsync();
            if (res == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
            {
                var newProj = await _projectService.CreateProjectAsync(nameBox.Text.Trim(), descBox.Text.Trim());
                _allProjects = await _projectService.GetProjectsAsync();
                FilterProjects();
                ProjectsListView.SelectedItem = _allProjects.FirstOrDefault(p => p.Id == newProj.Id);
            }
        }

        private async void DeleteProject_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedProject == null) return;

            var dialog = new ContentDialog
            {
                Title = "Delete Project?",
                Content = $"Are you sure you want to delete '{_selectedProject.Name}'? Attached resources and chat histories will remain safely in your library.",
                PrimaryButtonText = "Delete",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = this.XamlRoot
            };

            var res = await dialog.ShowAsync();
            if (res == ContentDialogResult.Primary)
            {
                await _projectService.DeleteProjectAsync(_selectedProject.Id);
                await LoadProjectsAsync();
            }
        }

        #region Resources Management

        private async void AddResourcesDialog_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedProject == null) return;

            var allPapers = await _zoteroSync.GetPapersAsync();
            var attachedIds = new HashSet<string>(_selectedProject.ResourceItemIds ?? new List<string>());

            var panel = new Grid { Width = 550, Height = 420 };
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var searchBox = new TextBox { PlaceholderText = "Filter library papers...", Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(searchBox, 0);
            panel.Children.Add(searchBox);

            var list = new ListView { SelectionMode = ListViewSelectionMode.None };
            var itemCheckStates = new Dictionary<string, CheckBox>();

            void RefreshList(string filter)
            {
                list.Items.Clear();
                var filtered = string.IsNullOrWhiteSpace(filter)
                    ? allPapers
                    : allPapers.Where(p => p.Title.Contains(filter, StringComparison.OrdinalIgnoreCase) || p.Author.Contains(filter, StringComparison.OrdinalIgnoreCase) || p.Category.Contains(filter, StringComparison.OrdinalIgnoreCase));

                foreach (var paper in filtered)
                {
                    var cb = new CheckBox
                    {
                        IsChecked = attachedIds.Contains(paper.ItemId),
                        Content = new StackPanel
                        {
                            Spacing = 2,
                            Children =
                            {
                                new TextBlock { Text = paper.Title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 },
                                new TextBlock { Text = $"{paper.Author} • {paper.Year} • {paper.Category}", FontSize = 11, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemControlPageTextBaseMediumBrush"] }
                            }
                        },
                        Tag = paper.ItemId,
                        Margin = new Thickness(0, 4, 0, 4)
                    };
                    itemCheckStates[paper.ItemId] = cb;
                    list.Items.Add(cb);
                }
            }

            RefreshList(string.Empty);
            searchBox.TextChanged += (s, args) => RefreshList(searchBox.Text.Trim());

            var scroll = new ScrollViewer { Content = list };
            Grid.SetRow(scroll, 1);
            panel.Children.Add(scroll);

            var dialog = new ContentDialog
            {
                Title = $"Manage Resources: {_selectedProject.Name}",
                Content = panel,
                PrimaryButtonText = "Save Changes",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = this.XamlRoot
            };

            var res = await dialog.ShowAsync();
            if (res == ContentDialogResult.Primary)
            {
                foreach (var kvp in itemCheckStates)
                {
                    var paperId = kvp.Key;
                    var isChecked = kvp.Value.IsChecked == true;
                    if (isChecked && !attachedIds.Contains(paperId))
                    {
                        await _projectService.AddResourceToProjectAsync(_selectedProject.Id, paperId);
                    }
                    else if (!isChecked && attachedIds.Contains(paperId))
                    {
                        await _projectService.RemoveResourceFromProjectAsync(_selectedProject.Id, paperId);
                    }
                }

                _selectedProject = await _projectService.GetProjectByIdAsync(_selectedProject.Id);
                await RefreshSelectedProjectViewAsync();
            }
        }

        private async void ImportDirectDocument_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedProject == null) return;

            try
            {
                var picker = new Windows.Storage.Pickers.FileOpenPicker();
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindowInstance);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

                picker.ViewMode = Windows.Storage.Pickers.PickerViewMode.List;
                picker.FileTypeFilter.Add(".pdf");
                picker.FileTypeFilter.Add(".html");
                picker.FileTypeFilter.Add(".htm");
                picker.FileTypeFilter.Add(".txt");
                picker.FileTypeFilter.Add(".md");

                var file = await picker.PickSingleFileAsync();
                if (file != null)
                {
                    var paper = await _customPaperService.ImportDocumentAsync(file.Path, category: _selectedProject.Name);
                    await _projectService.AddResourceToProjectAsync(_selectedProject.Id, paper.ItemId);
                    _selectedProject = await _projectService.GetProjectByIdAsync(_selectedProject.Id);
                    await RefreshSelectedProjectViewAsync();
                }
            }
            catch { }
        }

        private async void RemoveResource_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedProject == null) return;
            if (sender is Button btn && btn.Tag is string paperId)
            {
                await _projectService.RemoveResourceFromProjectAsync(_selectedProject.Id, paperId);
                _selectedProject = await _projectService.GetProjectByIdAsync(_selectedProject.Id);
                await RefreshSelectedProjectViewAsync();
            }
        }

        private void OpenResource_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is PaperModel paper)
            {
                // Open in Library Page
                MainWindow.Current?.Navigate(typeof(LibraryPage), paper);
            }
        }

        #endregion

        #region Notes Management

        private void ProjectNotesListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ProjectNotesListView.SelectedItem is ProjectNoteModel note)
            {
                _selectedNote = note;
                NoteTitleBox.Text = note.Title;
                NoteContentBox.Text = note.Content;
                NoteStatusText.Text = string.Empty;
            }
        }

        private async void NewNote_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedProject == null) return;

            var newNote = new ProjectNoteModel
            {
                Title = $"Research Note {DateTime.Now:MM/dd HH:mm}",
                Content = "",
                CreatedAt = DateTime.Now,
                UpdatedAt = DateTime.Now
            };

            await _projectService.AddNoteToProjectAsync(_selectedProject.Id, newNote);
            _selectedProject = await _projectService.GetProjectByIdAsync(_selectedProject.Id);
            await RefreshSelectedProjectViewAsync();

            var match = ProjectNotes.FirstOrDefault(n => n.Id == newNote.Id);
            if (match != null)
            {
                ProjectNotesListView.SelectedItem = match;
            }
        }

        private async void SaveNote_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedProject == null || _selectedNote == null) return;

            _selectedNote.Title = !string.IsNullOrWhiteSpace(NoteTitleBox.Text) ? NoteTitleBox.Text.Trim() : "Untitled Note";
            _selectedNote.Content = NoteContentBox.Text;
            _selectedNote.UpdatedAt = DateTime.Now;

            await _projectService.UpdateNoteInProjectAsync(_selectedProject.Id, _selectedNote);
            NoteStatusText.Text = "Note saved!";
        }

        private async void DeleteNote_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedProject == null || _selectedNote == null) return;

            await _projectService.DeleteNoteFromProjectAsync(_selectedProject.Id, _selectedNote.Id);
            _selectedProject = await _projectService.GetProjectByIdAsync(_selectedProject.Id);
            await RefreshSelectedProjectViewAsync();
        }

        #endregion

        #region Annotations Management

        private async void NewAnnotation_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedProject == null) return;

            var resources = await _projectService.GetProjectResourcesAsync(_selectedProject.Id);
            if (resources.Count == 0)
            {
                var noResDialog = new ContentDialog
                {
                    Title = "No Resources Attached",
                    Content = "Please add at least one paper/document to this project before creating annotations.",
                    CloseButtonText = "OK",
                    XamlRoot = this.XamlRoot
                };
                await noResDialog.ShowAsync();
                return;
            }

            var docCombo = new ComboBox { Header = "Select Document", Width = 380, Margin = new Thickness(0, 0, 0, 10) };
            foreach (var r in resources)
            {
                docCombo.Items.Add(r.Title);
            }
            docCombo.SelectedIndex = 0;

            var quoteBox = new TextBox { Header = "Quoted Text / Highlight Excerpt", PlaceholderText = "Paste the sentence or paragraph...", AcceptsReturn = true, Height = 70, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
            var commentBox = new TextBox { Header = "My Synthesis / Remark / Analysis", PlaceholderText = "Why this is important, critiques, takeaways...", AcceptsReturn = true, Height = 70, TextWrapping = TextWrapping.Wrap };

            var panel = new StackPanel { Spacing = 6, Width = 380 };
            panel.Children.Add(docCombo);
            panel.Children.Add(quoteBox);
            panel.Children.Add(commentBox);

            var dialog = new ContentDialog
            {
                Title = "Add Annotation / Highlight",
                Content = panel,
                PrimaryButtonText = "Save Annotation",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = this.XamlRoot
            };

            var res = await dialog.ShowAsync();
            if (res == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(quoteBox.Text))
            {
                var chosenDoc = resources[Math.Max(0, docCombo.SelectedIndex)];
                var annotation = new ProjectAnnotationModel
                {
                    TargetDocId = chosenDoc.ItemId,
                    TargetDocTitle = chosenDoc.Title,
                    Excerpt = quoteBox.Text.Trim(),
                    Comment = commentBox.Text.Trim(),
                    CreatedAt = DateTime.Now
                };

                await _projectService.AddAnnotationToProjectAsync(_selectedProject.Id, annotation);
                _selectedProject = await _projectService.GetProjectByIdAsync(_selectedProject.Id);
                await RefreshSelectedProjectViewAsync();
            }
        }

        private async void DeleteAnnotation_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedProject == null) return;
            if (sender is Button btn && btn.Tag is string annotId)
            {
                await _projectService.DeleteAnnotationFromProjectAsync(_selectedProject.Id, annotId);
                _selectedProject = await _projectService.GetProjectByIdAsync(_selectedProject.Id);
                await RefreshSelectedProjectViewAsync();
            }
        }

        #endregion

        #region Chats Management

        private void ChatWithProject_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedProject == null) return;

            // Navigate to ChatPage with Project Scope
            var scopeArgs = new ChatScopeNavigationArgs
            {
                ScopeType = ChatScopeType.Project,
                ScopeId = _selectedProject.Id,
                ScopeName = _selectedProject.Name,
                ResourceDocIds = new HashSet<string>(_selectedProject.ResourceItemIds ?? new List<string>())
            };

            MainWindow.Current?.Navigate(typeof(ChatPage), scopeArgs);
        }

        private async void NewProjectChat_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedProject == null) return;

            var newSession = await _chatHistoryService.CreateSessionAsync($"{_selectedProject.Name} - Chat");
            await _projectService.AddChatSessionToProjectAsync(_selectedProject.Id, newSession.Id);

            var scopeArgs = new ChatScopeNavigationArgs
            {
                ScopeType = ChatScopeType.Project,
                ScopeId = _selectedProject.Id,
                ScopeName = _selectedProject.Name,
                SessionId = newSession.Id,
                ResourceDocIds = new HashSet<string>(_selectedProject.ResourceItemIds ?? new List<string>())
            };

            MainWindow.Current?.Navigate(typeof(ChatPage), scopeArgs);
        }

        private void OpenProjectChat_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedProject == null) return;
            if (sender is Button btn && btn.Tag is string sessionId)
            {
                var scopeArgs = new ChatScopeNavigationArgs
                {
                    ScopeType = ChatScopeType.Project,
                    ScopeId = _selectedProject.Id,
                    ScopeName = _selectedProject.Name,
                    SessionId = sessionId,
                    ResourceDocIds = new HashSet<string>(_selectedProject.ResourceItemIds ?? new List<string>())
                };

                MainWindow.Current?.Navigate(typeof(ChatPage), scopeArgs);
            }
        }

        #endregion
    }

    public enum ChatScopeType
    {
        AllLibrary,
        Collection,
        Project,
        Document
    }

    public class ChatScopeNavigationArgs
    {
        public ChatScopeType ScopeType { get; set; } = ChatScopeType.AllLibrary;
        public string? ScopeId { get; set; }
        public string? ScopeName { get; set; }
        public string? SessionId { get; set; }
        public HashSet<string>? ResourceDocIds { get; set; }
    }
}
