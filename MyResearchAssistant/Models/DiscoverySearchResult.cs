using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace MyResearchAssistant.Models
{
    public enum SearchResultDownloadState
    {
        Idle,
        Downloading,
        Downloaded,
        Failed
    }

    public enum SearchResultImportState
    {
        NotImported,
        Importing,
        Imported,
        Failed
    }

    public class DiscoverySearchResult : INotifyPropertyChanged
    {
        private string _id = string.Empty;
        private string _title = string.Empty;
        private List<string> _authors = new();
        private int _year = DateTime.Now.Year;
        private string _venue = string.Empty;
        private string _publisher = string.Empty;
        private string _abstract = string.Empty;
        private string _doi = string.Empty;
        private string _url = string.Empty;
        private string _pdfUrl = string.Empty;
        private int _citationCount;
        private int _influentialCitationCount;
        private string _source = "Academic Search";
        private string _resourceType = "Journal Article";
        private List<string> _fieldsOfStudy = new();
        private bool _isOpenAccess;
        private SearchResultDownloadState _downloadState = SearchResultDownloadState.Idle;
        private double _downloadProgress;
        private string _downloadProgressText = string.Empty;
        private string _localDownloadedPath = string.Empty;
        private SearchResultImportState _importState = SearchResultImportState.NotImported;
        private bool _isSelected;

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

        public List<string> Authors
        {
            get => _authors;
            set 
            { 
                if (_authors != value) 
                { 
                    _authors = value; 
                    OnPropertyChanged(); 
                    OnPropertyChanged(nameof(AuthorsFormatted));
                    OnPropertyChanged(nameof(FirstAuthorShort));
                } 
            }
        }

        public string AuthorsFormatted
        {
            get
            {
                if (_authors == null || _authors.Count == 0) return "Unknown Author(s)";
                if (_authors.Count <= 3) return string.Join(", ", _authors);
                return $"{_authors[0]}, {_authors[1]} et al. ({_authors.Count} authors)";
            }
        }

        public string FirstAuthorShort
        {
            get
            {
                if (_authors == null || _authors.Count == 0) return "Unknown";
                var first = _authors[0];
                var parts = first.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                return parts.Length > 0 ? parts.Last() : first;
            }
        }

        public int Year
        {
            get => _year;
            set { if (_year != value) { _year = value; OnPropertyChanged(); OnPropertyChanged(nameof(YearDisplay)); } }
        }

        public string YearDisplay => _year > 0 ? _year.ToString() : "N/A";

        public string Venue
        {
            get => _venue;
            set { if (_venue != value) { _venue = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasVenue)); } }
        }

        public bool HasVenue => !string.IsNullOrWhiteSpace(_venue);

        public string Publisher
        {
            get => _publisher;
            set { if (_publisher != value) { _publisher = value; OnPropertyChanged(); } }
        }

        public string Abstract
        {
            get => _abstract;
            set 
            { 
                if (_abstract != value) 
                { 
                    _abstract = value; 
                    OnPropertyChanged(); 
                    OnPropertyChanged(nameof(HasAbstract));
                    OnPropertyChanged(nameof(AbstractShort));
                } 
            }
        }

        public bool HasAbstract => !string.IsNullOrWhiteSpace(_abstract);

        public string AbstractShort
        {
            get
            {
                if (string.IsNullOrWhiteSpace(_abstract)) return "No abstract available.";
                if (_abstract.Length <= 240) return _abstract;
                return _abstract.Substring(0, 240) + "...";
            }
        }

        public string Doi
        {
            get => _doi;
            set 
            { 
                if (_doi != value) 
                { 
                    _doi = value; 
                    OnPropertyChanged(); 
                    OnPropertyChanged(nameof(HasDoi));
                    OnPropertyChanged(nameof(DoiUrl));
                } 
            }
        }

        public bool HasDoi => !string.IsNullOrWhiteSpace(_doi);
        public string DoiUrl => HasDoi ? (_doi.StartsWith("http") ? _doi : $"https://doi.org/{_doi.Trim()}") : string.Empty;

        public string Url
        {
            get => _url;
            set { if (_url != value) { _url = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasUrl)); } }
        }

        public bool HasUrl => !string.IsNullOrWhiteSpace(_url);

        public string PdfUrl
        {
            get => _pdfUrl;
            set 
            { 
                if (_pdfUrl != value) 
                { 
                    _pdfUrl = value; 
                    OnPropertyChanged(); 
                    OnPropertyChanged(nameof(HasPdfUrl));
                } 
            }
        }

        public bool HasPdfUrl => !string.IsNullOrWhiteSpace(_pdfUrl) || (!string.IsNullOrWhiteSpace(_url) && _url.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));

        public int CitationCount
        {
            get => _citationCount;
            set { if (_citationCount != value) { _citationCount = value; OnPropertyChanged(); OnPropertyChanged(nameof(CitationCountFormatted)); } }
        }

        public string CitationCountFormatted => _citationCount > 0 ? $"{_citationCount:N0} citations" : "0 citations";

        public int InfluentialCitationCount
        {
            get => _influentialCitationCount;
            set { if (_influentialCitationCount != value) { _influentialCitationCount = value; OnPropertyChanged(); } }
        }

        public string Source
        {
            get => _source;
            set { if (_source != value) { _source = value; OnPropertyChanged(); } }
        }

        public string ResourceType
        {
            get => _resourceType;
            set { if (_resourceType != value) { _resourceType = value; OnPropertyChanged(); } }
        }

        public List<string> FieldsOfStudy
        {
            get => _fieldsOfStudy;
            set { if (_fieldsOfStudy != value) { _fieldsOfStudy = value; OnPropertyChanged(); } }
        }

        public bool IsOpenAccess
        {
            get => _isOpenAccess;
            set { if (_isOpenAccess != value) { _isOpenAccess = value; OnPropertyChanged(); } }
        }

        public SearchResultDownloadState DownloadState
        {
            get => _downloadState;
            set 
            { 
                if (_downloadState != value) 
                { 
                    _downloadState = value; 
                    OnPropertyChanged(); 
                    OnPropertyChanged(nameof(IsDownloading));
                    OnPropertyChanged(nameof(IsDownloaded));
                } 
            }
        }

        public bool IsDownloading => _downloadState == SearchResultDownloadState.Downloading;
        public bool IsDownloaded => _downloadState == SearchResultDownloadState.Downloaded;
        public string DownloadButtonLabel => IsDownloaded ? "Open PDF" : (HasPdfUrl ? "Download PDF" : "Fetch PDF");

        public double DownloadProgress
        {
            get => _downloadProgress;
            set { if (Math.Abs(_downloadProgress - value) > 0.001) { _downloadProgress = value; OnPropertyChanged(); } }
        }

        public string DownloadProgressText
        {
            get => _downloadProgressText;
            set { if (_downloadProgressText != value) { _downloadProgressText = value; OnPropertyChanged(); } }
        }

        public string LocalDownloadedPath
        {
            get => _localDownloadedPath;
            set { if (_localDownloadedPath != value) { _localDownloadedPath = value; OnPropertyChanged(); } }
        }

        public SearchResultImportState ImportState
        {
            get => _importState;
            set { if (_importState != value) { _importState = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsImported)); } }
        }

        public bool IsImported => _importState == SearchResultImportState.Imported;

        public bool IsSelected
        {
            get => _isSelected;
            set { if (_isSelected != value) { _isSelected = value; OnPropertyChanged(); } }
        }

        // --- Standardized Citations & BibTeX Generator ---

        public string GenerateCiteKey()
        {
            var firstAuthor = FirstAuthorShort.ToLowerInvariant();
            firstAuthor = Regex.Replace(firstAuthor, @"[^a-z0-9]", string.Empty);
            if (string.IsNullOrWhiteSpace(firstAuthor)) firstAuthor = "paper";

            var cleanTitleWords = Regex.Replace(Title, @"[^a-zA-Z0-9\s]", string.Empty)
                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Take(2)
                .Select(w => w.ToLowerInvariant());
            var titleSnippet = string.Join(string.Empty, cleanTitleWords);
            if (string.IsNullOrWhiteSpace(titleSnippet)) titleSnippet = "ref";

            return $"{firstAuthor}{Year}{titleSnippet}";
        }

        public string BibTex
        {
            get
            {
                var entryType = ResourceType.ToLowerInvariant() switch
                {
                    var t when t.Contains("conference") || t.Contains("proceedings") => "inproceedings",
                    var t when t.Contains("book") => "book",
                    var t when t.Contains("report") || t.Contains("stats") || t.Contains("statistic") => "techreport",
                    var t when t.Contains("preprint") || Source.Equals("arXiv", StringComparison.OrdinalIgnoreCase) => "misc",
                    _ => "article"
                };

                var citeKey = GenerateCiteKey();
                var authorsStr = Authors.Count > 0 ? string.Join(" and ", Authors) : "Anonymous";
                var venueField = entryType == "inproceedings" ? "booktitle" : (entryType == "techreport" ? "institution" : "journal");

                var lines = new List<string>
                {
                    $"@{entryType}{{{citeKey},",
                    $"  title = {{{Title}}},",
                    $"  author = {{{authorsStr}}},",
                    $"  year = {{{Year}}}"
                };

                if (!string.IsNullOrWhiteSpace(Venue))
                {
                    lines.Add($"  {venueField} = {{{Venue}}},");
                }
                else if (entryType == "misc" && Source.Equals("arXiv", StringComparison.OrdinalIgnoreCase))
                {
                    lines.Add($"  howpublished = {{arXiv preprint {Id}}},");
                }

                if (!string.IsNullOrWhiteSpace(Publisher))
                {
                    lines.Add($"  publisher = {{{Publisher}}},");
                }

                if (!string.IsNullOrWhiteSpace(Doi))
                {
                    lines.Add($"  doi = {{{Doi}}},");
                }

                if (!string.IsNullOrWhiteSpace(Url))
                {
                    lines.Add($"  url = {{{Url}}},");
                }

                if (!string.IsNullOrWhiteSpace(Abstract))
                {
                    var cleanAbs = Abstract.Replace("\r", " ").Replace("\n", " ").Replace("\"", "'");
                    lines.Add($"  abstract = {{{cleanAbs}}},");
                }

                lines.Add("}");
                return string.Join("\n", lines);
            }
        }

        public string RisFormat
        {
            get
            {
                var risType = ResourceType.ToLowerInvariant() switch
                {
                    var t when t.Contains("conference") || t.Contains("proceedings") => "CONF",
                    var t when t.Contains("book") => "BOOK",
                    var t when t.Contains("report") || t.Contains("stats") => "RPRT",
                    _ => "JOUR"
                };

                var lines = new List<string>
                {
                    $"TY  - {risType}",
                    $"TI  - {Title}"
                };

                foreach (var author in Authors)
                {
                    lines.Add($"AU  - {author}");
                }

                if (Year > 0)
                {
                    lines.Add($"PY  - {Year}");
                }

                if (!string.IsNullOrWhiteSpace(Venue))
                {
                    lines.Add($"JO  - {Venue}");
                }

                if (!string.IsNullOrWhiteSpace(Publisher))
                {
                    lines.Add($"PB  - {Publisher}");
                }

                if (!string.IsNullOrWhiteSpace(Doi))
                {
                    lines.Add($"DO  - {Doi}");
                }

                if (!string.IsNullOrWhiteSpace(Url))
                {
                    lines.Add($"UR  - {Url}");
                }

                if (!string.IsNullOrWhiteSpace(Abstract))
                {
                    lines.Add($"AB  - {Abstract.Replace("\r", " ").Replace("\n", " ")}");
                }

                lines.Add("ER  - ");
                return string.Join("\n", lines);
            }
        }

        public string ApaCitation
        {
            get
            {
                var auth = Authors.Count > 0 ? string.Join(", ", Authors) : "Unknown Author";
                var yr = Year > 0 ? Year.ToString() : "n.d.";
                var ven = !string.IsNullOrWhiteSpace(Venue) ? $" *{Venue}*." : "";
                var d = !string.IsNullOrWhiteSpace(Doi) ? $" https://doi.org/{Doi}" : (!string.IsNullOrWhiteSpace(Url) ? $" {Url}" : "");
                return $"{auth} ({yr}). {Title}.{ven}{d}";
            }
        }

        public string IeeeCitation
        {
            get
            {
                var auth = Authors.Count > 0 ? (Authors.Count > 2 ? $"{Authors[0]} et al." : string.Join(" and ", Authors)) : "Unknown Author";
                var yr = Year > 0 ? Year.ToString() : "n.d.";
                var ven = !string.IsNullOrWhiteSpace(Venue) ? $", in *{Venue}*" : "";
                return $"{auth}, \"{Title},\"{ven}, {yr}.";
            }
        }

        public string MlaCitation
        {
            get
            {
                var auth = Authors.Count > 0 ? Authors[0] + (Authors.Count > 1 ? ", et al." : "") : "Unknown Author";
                var yr = Year > 0 ? Year.ToString() : "n.d.";
                var ven = !string.IsNullOrWhiteSpace(Venue) ? $" *{Venue}*," : "";
                return $"{auth}. \"{Title}.\"{ven} {yr}.";
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
