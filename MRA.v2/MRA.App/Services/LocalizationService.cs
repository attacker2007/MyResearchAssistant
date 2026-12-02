using System.ComponentModel;
using System.Globalization;

namespace MRA.App.Services;

/// <summary>
/// Reactive i18n localization service with full RTL support (e.g., Arabic) and zero hardcoded UI strings.
/// </summary>
public sealed class LocalizationService : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private string _currentCulture = "en";

    private static readonly Dictionary<string, Dictionary<string, string>> Catalog = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["App_Title"] = "MyResearchAssistant",
            ["Nav_Chat"] = "Chat",
            ["Nav_Documents"] = "Documents",
            ["Nav_Plugins"] = "Plugins",
            ["Nav_Settings"] = "Settings",
            ["Chat_Placeholder"] = "Ask a research question about your attached documents...",
            ["Chat_Send"] = "Send",
            ["Chat_AttachDocs"] = "Attach Docs",
            ["Chat_NoDocs"] = "No documents attached — attach any number from Documents or chat directly.",
            ["Chat_EmptyState"] = "Start a lightweight research conversation. Attach offline folders or online papers anytime.",
            ["Chat_NewSession"] = "New Chat",
            ["Chat_BasicAnalysis"] = "Basic Analysis",
            ["Analysis_Summary"] = "Summary",
            ["Analysis_Findings"] = "Key Findings",
            ["Analysis_Methodology"] = "Methodology",
            ["Analysis_Glossary"] = "Glossary",
            ["Analysis_Citations"] = "Citations",
            ["Docs_OfflineTab"] = "Offline Folders",
            ["Docs_OnlineTab"] = "Online Search",
            ["Docs_FolderPlaceholder"] = "Enter folder path (Windows or Android storage)...",
            ["Docs_ScanFolder"] = "Scan Folder",
            ["Docs_AddSelectedToChat"] = "Attach Selected to Chat",
            ["Docs_AttachAll"] = "Attach All",
            ["Docs_SearchPlaceholder"] = "Search papers, DOIs, authors (OpenAlex, arXiv, CrossRef)...",
            ["Docs_Search"] = "Search",
            ["Docs_References"] = "References",
            ["Docs_CitedBy"] = "Cited By",
            ["Docs_Related"] = "Related",
            ["Docs_DownloadAttach"] = "Save & Attach",
            ["Docs_CopyBibTeX"] = "BibTeX",
            ["Docs_EmptyOffline"] = "No offline documents indexed yet. Scan any folder to begin.",
            ["Docs_EmptyOnline"] = "Search scholarly repositories to discover papers, references, citations, and related work.",
            ["Plugins_Title"] = "Optional Plugins",
            ["Plugins_Subtitle"] = "Enable only what you need. Disabled plugins use zero resources.",
            ["Plugins_Run"] = "Run",
            ["Plugins_Enabled"] = "Enabled",
            ["Plugins_Disabled"] = "Disabled",
            ["Settings_Title"] = "Settings",
            ["Settings_Providers"] = "AI Providers (Local & Cloud)",
            ["Settings_AddPreset"] = "Add Provider Preset",
            ["Settings_Test"] = "Test",
            ["Settings_Save"] = "Save",
            ["Settings_SetDefault"] = "Default",
            ["Settings_Appearance"] = "Theme & Language",
            ["Settings_Theme"] = "Theme",
            ["Settings_Language"] = "Language",
            ["Bg_Activities"] = "Background Activities",
            ["Bg_None"] = "All background tasks idle.",
            ["Bg_Clear"] = "Clear Finished",
            ["Bg_Cancel"] = "Cancel",
            ["Common_Loading"] = "Working...",
            ["Common_Error"] = "Error",
            ["Common_Close"] = "Close",
            ["Chat_AnalyzeDropdown"] = "Analyze ▾",
            ["Chat_DiagramDropdown"] = "❖ Diagram ▾",
            ["Chat_MultiAiShortcut"] = "⊞ Multi-AI Arena →",
            ["Chat_Copy"] = "Copy",
            ["Chat_Copied"] = "Copied ✓",
            ["Chat_Regenerate"] = "↻ Retry",
            ["Chat_Listen"] = "▶ Listen",
            ["Chat_LoadOlder"] = "Load Older Messages",
            ["Chat_FirstRunPrompt"] = "No AI connector configured yet — add Ollama, OpenRouter, OpenAI, or Gemini in Settings to start chatting.",
            ["Chat_OpenSettings"] = "Open Settings →",
            ["Settings_FontSize"] = "Reading Font Size",
            ["Settings_SystemPrompt"] = "Custom System Prompt / Persona",
            ["Settings_CompactDb"] = "Compact Database (VACUUM)",
            ["Settings_Maintenance"] = "Database & Maintenance"
        },
        ["ar"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["App_Title"] = "مساعد البحث العلمي",
            ["Nav_Chat"] = "المحادثة",
            ["Nav_Documents"] = "المستندات",
            ["Nav_Plugins"] = "الإضافات",
            ["Nav_Settings"] = "الإعدادات",
            ["Chat_Placeholder"] = "اطرح سؤالاً بحثياً حول المستندات المرفقة...",
            ["Chat_Send"] = "إرسال",
            ["Chat_AttachDocs"] = "إرفاق مستندات",
            ["Chat_NoDocs"] = "لا توجد مستندات مرفقة — أرفق أي عدد من المستندات أو ابدأ المحادثة مباشرة.",
            ["Chat_EmptyState"] = "ابدأ محادثة بحثية خفيفة. يمكنك إرفاق مجلدات محلية أو أوراق عبر الإنترنت.",
            ["Chat_NewSession"] = "محادثة جديدة",
            ["Chat_BasicAnalysis"] = "تحليل أساسي",
            ["Analysis_Summary"] = "ملخص",
            ["Analysis_Findings"] = "النتائج الرئيسية",
            ["Analysis_Methodology"] = "المنهجية",
            ["Analysis_Glossary"] = "المصطلحات",
            ["Analysis_Citations"] = "الاستشهادات",
            ["Docs_OfflineTab"] = "المجلدات المحلية",
            ["Docs_OnlineTab"] = "البحث عبر الإنترنت",
            ["Docs_FolderPlaceholder"] = "أدخل مسار المجلد...",
            ["Docs_ScanFolder"] = "فحص المجلد",
            ["Docs_AddSelectedToChat"] = "إرفاق المحدد للمحادثة",
            ["Docs_AttachAll"] = "إرفاق الكل",
            ["Docs_SearchPlaceholder"] = "ابحث عن الأوراق العلمية والمؤلفين و DOI...",
            ["Docs_Search"] = "بحث",
            ["Docs_References"] = "المراجع",
            ["Docs_CitedBy"] = "المستشهدون بها",
            ["Docs_Related"] = "مواد ذات صلة",
            ["Docs_DownloadAttach"] = "حفظ وإرفاق",
            ["Docs_CopyBibTeX"] = "BibTeX",
            ["Docs_EmptyOffline"] = "لا توجد مستندات محلية مفهرسة بعد. افحص أي مجلد للبدء.",
            ["Docs_EmptyOnline"] = "ابحث في المستودعات العلمية لاكتشاف الأوراق والمراجع والاستشهادات.",
            ["Plugins_Title"] = "الإضافات الاختيارية",
            ["Plugins_Subtitle"] = "فعّل ما تحتاجه فقط. الإضافات المعطلة لا تستهلك أي موارد.",
            ["Plugins_Run"] = "تشغيل",
            ["Plugins_Enabled"] = "مفعّل",
            ["Plugins_Disabled"] = "معطّل",
            ["Settings_Title"] = "الإعدادات",
            ["Settings_Providers"] = "مزودو الذكاء الاصطناعي (محلي وسحابي)",
            ["Settings_AddPreset"] = "إضافة مزود",
            ["Settings_Test"] = "اختبار",
            ["Settings_Save"] = "حفظ",
            ["Settings_SetDefault"] = "افتراضي",
            ["Settings_Appearance"] = "المظهر واللغة",
            ["Settings_Theme"] = "المظهر",
            ["Settings_Language"] = "اللغة",
            ["Bg_Activities"] = "الأنشطة في الخلفية",
            ["Bg_None"] = "لا توجد مهام نشطة في الخلفية.",
            ["Bg_Clear"] = "مسح المكتملة",
            ["Bg_Cancel"] = "إلغاء",
            ["Common_Loading"] = "جارٍ العمل...",
            ["Common_Error"] = "خطأ",
            ["Common_Close"] = "إغلاق",
            ["Chat_AnalyzeDropdown"] = "تحليل ▾",
            ["Chat_DiagramDropdown"] = "❖ مخطط ▾",
            ["Chat_MultiAiShortcut"] = "⊞ مقارنة النماذج →",
            ["Chat_Copy"] = "نسخ",
            ["Chat_Copied"] = "تم النسخ ✓",
            ["Chat_Regenerate"] = "↻ إعادة",
            ["Chat_Listen"] = "▶ استماع",
            ["Chat_LoadOlder"] = "تحميل الرسائل الأقدم",
            ["Chat_FirstRunPrompt"] = "لم يتم إعداد أي مزود ذكاء اصطناعي بعد — أضف Ollama أو OpenRouter أو OpenAI أو Gemini من الإعدادات للبدء.",
            ["Chat_OpenSettings"] = "فتح الإعدادات ←",
            ["Settings_FontSize"] = "حجم خط القراءة",
            ["Settings_SystemPrompt"] = "تعليمات النظام المخصصة (الشخصية)",
            ["Settings_CompactDb"] = "ضغط قاعدة البيانات (VACUUM)",
            ["Settings_Maintenance"] = "قاعدة البيانات والصيانة"
        }
    };

    public string CurrentCulture => _currentCulture;
    public bool IsRtl => _currentCulture.Equals("ar", StringComparison.OrdinalIgnoreCase);
    public FlowDirection FlowDirection => IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    public IReadOnlyList<(string Code, string DisplayName)> SupportedLanguages { get; } =
        new (string Code, string DisplayName)[]
        {
            ("en", "English"),
            ("ar", "العربية (RTL)")
        };

    public string this[string key] => Get(key);

    public string Get(string key, string? fallback = null)
    {
        if (Catalog.TryGetValue(_currentCulture, out var table) && table.TryGetValue(key, out var val))
            return val;
        if (Catalog["en"].TryGetValue(key, out var enVal))
            return enVal;
        return fallback ?? key;
    }

    public void SetCulture(string cultureCode)
    {
        if (!Catalog.ContainsKey(cultureCode)) cultureCode = "en";
        _currentCulture = cultureCode;
        var ci = new CultureInfo(cultureCode);
        CultureInfo.DefaultThreadCurrentCulture = ci;
        CultureInfo.DefaultThreadCurrentUICulture = ci;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}
