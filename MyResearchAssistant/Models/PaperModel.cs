using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;

namespace MyResearchAssistant.Models
{
    public class PaperModel : INotifyPropertyChanged
    {
        private string _title = string.Empty;
        private string _author = string.Empty;
        private string _year = string.Empty;
        private string _category = "General";
        private string _pdfPath = string.Empty;
        private string _abstract = string.Empty;
        private string _publication = string.Empty;
        private string _doi = string.Empty;
        private bool _isCustom;
        private bool _isEdited;

        public string ItemId { get; set; } = string.Empty;

        public string Title
        {
            get => _title;
            set { if (_title != value) { _title = value; OnPropertyChanged(); } }
        }

        public string Author
        {
            get => _author;
            set { if (_author != value) { _author = value; OnPropertyChanged(); } }
        }

        public string Year
        {
            get => _year;
            set { if (_year != value) { _year = value; OnPropertyChanged(); } }
        }

        public string Category
        {
            get => _category;
            set { if (_category != value) { _category = value; OnPropertyChanged(); } }
        }

        public string PdfPath
        {
            get => _pdfPath;
            set 
            { 
                if (_pdfPath != value) 
                { 
                    _pdfPath = value; 
                    OnPropertyChanged(); 
                    OnPropertyChanged(nameof(HasPdf)); 
                    OnPropertyChanged(nameof(FileName));
                    OnPropertyChanged(nameof(FileSizeFormatted));
                } 
            }
        }

        public string Abstract
        {
            get => _abstract;
            set { if (_abstract != value) { _abstract = value; OnPropertyChanged(); } }
        }

        public string Publication
        {
            get => _publication;
            set { if (_publication != value) { _publication = value; OnPropertyChanged(); } }
        }

        public string Doi
        {
            get => _doi;
            set { if (_doi != value) { _doi = value; OnPropertyChanged(); } }
        }

        private string _url = string.Empty;

        public string Url
        {
            get => _url;
            set 
            { 
                if (_url != value) 
                { 
                    _url = value; 
                    OnPropertyChanged(); 
                    OnPropertyChanged(nameof(IsWebPage)); 
                } 
            }
        }

        public bool IsWebPage => !string.IsNullOrWhiteSpace(Url) && (Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

        public bool IsCustom
        {
            get => _isCustom;
            set { if (_isCustom != value) { _isCustom = value; OnPropertyChanged(); } }
        }

        public bool IsEdited
        {
            get => _isEdited;
            set { if (_isEdited != value) { _isEdited = value; OnPropertyChanged(); } }
        }

        public bool HasPdf => !string.IsNullOrWhiteSpace(PdfPath) && File.Exists(PdfPath);

        public string FileName => !string.IsNullOrWhiteSpace(PdfPath) ? Path.GetFileName(PdfPath) : "No file attached";

        public string FileSizeFormatted
        {
            get
            {
                try
                {
                    if (HasPdf)
                    {
                        var len = new FileInfo(PdfPath).Length;
                        if (len < 1024) return $"{len} B";
                        if (len < 1024 * 1024) return $"{len / 1024.0:F1} KB";
                        return $"{len / (1024.0 * 1024.0):F1} MB";
                    }
                }
                catch { }
                return "N/A";
            }
        }

        private string _bibtexOverride = string.Empty;

        public string BibTex
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(_bibtexOverride)) return _bibtexOverride;

                var authClean = !string.IsNullOrWhiteSpace(Author) ? Author.Split(',')[0].Split(' ')[0] : "Author";
                var citeKey = authClean + (Year != "Unknown" ? Year : "2024");
                citeKey = new string(System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Where(citeKey, char.IsLetterOrDigit)));
                if (string.IsNullOrWhiteSpace(citeKey)) citeKey = "article";

                return $"@article{{{citeKey},\n" +
                       $"  title={{{Title}}},\n" +
                       $"  author={{{Author}}},\n" +
                       $"  year={{{Year}}},\n" +
                       $"  journal={{{(!string.IsNullOrWhiteSpace(Publication) ? Publication : "Research Archive")}}},\n" +
                       (!string.IsNullOrWhiteSpace(Doi) ? $"  doi={{{Doi}}},\n" : "") +
                       $"  category={{{Category}}}\n" +
                       $"}}";
            }
            set
            {
                if (_bibtexOverride != value)
                {
                    _bibtexOverride = value;
                    OnPropertyChanged();
                }
            }
        }

        public string ApaCitation
        {
            get
            {
                var auth = !string.IsNullOrWhiteSpace(Author) ? Author : "Unknown Author";
                var yr = !string.IsNullOrWhiteSpace(Year) ? Year : "n.d.";
                var pub = !string.IsNullOrWhiteSpace(Publication) ? $" {Publication}." : "";
                var d = !string.IsNullOrWhiteSpace(Doi) ? $" https://doi.org/{Doi}" : "";
                return $"{auth} ({yr}). {Title}.{pub}{d}";
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
