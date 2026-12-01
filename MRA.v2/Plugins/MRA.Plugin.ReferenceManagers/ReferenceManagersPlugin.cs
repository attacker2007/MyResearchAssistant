using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MRA.PluginAbstractions;

namespace MRA.Plugin.ReferenceManagers;

public sealed record ReferenceItem(
    string Source,
    string Title,
    string Authors,
    string Year,
    string Venue,
    string Doi,
    string Abstract
);

/// <summary>
/// Standalone downloadable plugin connecting MRA to Zotero (Local API & Web API),
/// Mendeley (Web API), and universal BibTeX (.bib) / RIS (.ris) libraries.
/// </summary>
public sealed class ReferenceManagersPlugin : IResearchToolPlugin, IConfigurablePlugin
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private IPluginContext? _context;

    public PluginManifest Manifest { get; } = new(
        Id: "mra.plugin.refmanagers",
        NameKey: "Plugin_RefManagers_Name",
        DescriptionKey: "Plugin_RefManagers_Desc",
        FallbackName: "Reference Managers (Zotero / Mendeley / BibTeX)",
        FallbackDescription: "Sync items from Zotero (Local API or Web API), Mendeley Web API, or import .bib / .ris libraries.",
        Version: "2.7.0",
        Category: PluginCategory.ResearchTool,
        IconGlyph: "▤",
        IsBuiltIn: false,
        RequiresNetwork: false,
        PrimarySlot: PluginIntegrationSlot.DocumentsToolbar
    );

    public string ConfigurationTitle => "Reference Manager Accounts";
    public string ConfigurationSubtitle => "Sign in once to sync your Zotero Web or Mendeley library with one click. Local Zotero Desktop and .bib/.ris imports do not require signing in.";

    public IReadOnlyList<PluginSettingField> SettingFields { get; } =
    [
        new("zotero_user_id", "Zotero User ID", "e.g. 1234567", IsSecret: false,
            HelpText: "Find your numeric User ID at the top of zotero.org/settings/keys.",
            HelpUrl: "https://www.zotero.org/settings/keys"),
        new("zotero_api_key", "Zotero API Key", "Paste your Zotero private API key", IsSecret: true,
            HelpText: "Create a private key with 'Allow library access' enabled.",
            HelpUrl: "https://www.zotero.org/settings/keys/new"),
        new("mendeley_token", "Mendeley OAuth Token (Optional)", "Paste Mendeley Bearer token", IsSecret: true,
            HelpText: "Optional — or export .bib / .ris from Mendeley Desktop and import locally.")
    ];

    public async Task<(bool IsConnected, string StatusText)> GetConnectionStatusAsync(CancellationToken ct = default)
    {
        if (_context is null) return (false, "Not initialized");
        var zUser = await _context.GetSettingAsync(Manifest.Id, "zotero_user_id", ct);
        var zKey = await _context.GetSettingAsync(Manifest.Id, "zotero_api_key", ct);
        var mToken = await _context.GetSettingAsync(Manifest.Id, "mendeley_token", ct);

        var connected = new List<string>();
        if (!string.IsNullOrWhiteSpace(zUser) && !string.IsNullOrWhiteSpace(zKey))
            connected.Add($"Zotero (#{zUser.Trim()})");
        if (!string.IsNullOrWhiteSpace(mToken))
            connected.Add("Mendeley");

        return connected.Count > 0
            ? (true, $"Connected: {string.Join(", ", connected)}")
            : (false, "Not signed in (Local Zotero & .bib/.ris work offline)");
    }

    public IReadOnlyList<PluginActionDescriptor> Tools { get; } =
    [
        new("zotero_web", "Ref_ZoteroWeb_Title", "Sync Zotero Web Library", "Ref_ZoteroWeb_Desc",
            "Sync papers from your signed-in Zotero Web account.", "▤", false),
        new("zotero_local", "Ref_ZoteroLocal_Title", "Sync Local Zotero Desktop", "Ref_ZoteroLocal_Desc",
            "Connect to running Zotero Desktop local API (http://localhost:23119).", "▤", false),
        new("mendeley_web", "Ref_Mendeley_Title", "Sync Mendeley Web Library", "Ref_Mendeley_Desc",
            "Sync papers from your signed-in Mendeley account.", "▤", false),
        new("parse_bib_ris", "Ref_BibRis_Title", "Import BibTeX (.bib) / RIS (.ris)", "Ref_BibRis_Desc",
            "Import a .bib or .ris file exported from Zotero, Mendeley, or EndNote.", "▤", false)
    ];

    public Task InitializeAsync(IPluginContext context, CancellationToken ct = default) { _context = context; return Task.CompletedTask; }
    public Task ShutdownAsync(CancellationToken ct = default) { _context = null; return Task.CompletedTask; }

    public async Task<PluginExecutionResult> RunToolAsync(
        string toolId,
        IReadOnlyList<PluginDocumentInput> documents,
        string? input = null,
        CancellationToken ct = default)
    {
        try
        {
            return toolId switch
            {
                "zotero_web" => await FetchZoteroWebAsync(input, ct),
                "zotero_local" => await FetchZoteroLocalAsync(ct),
                "mendeley_web" => await FetchMendeleyAsync(input, ct),
                "parse_bib_ris" => await ParseBibOrRisAsync(input, ct),
                _ => await ParseBibOrRisAsync(input, ct)
            };
        }
        catch (Exception ex)
        {
            return new PluginExecutionResult(false, "Reference Managers", "",
                $"Reference manager error: {ex.Message}\n\nQuick tip: For Zotero Web use `userId|apiKey`; for Local Zotero ensure Zotero Desktop is open; or provide a `.bib` / `.ris` file path.");
        }
    }

    private async Task<PluginExecutionResult> FetchZoteroWebAsync(string? input, CancellationToken ct)
    {
        string? userId = null;
        string? apiKey = null;

        var raw = input?.Trim();
        if (!string.IsNullOrWhiteSpace(raw) && raw.Contains('|'))
        {
            var parts = raw.Split('|', 2);
            userId = parts[0].Trim();
            apiKey = parts[1].Trim();
            if (_context is not null)
            {
                await _context.SetSettingAsync(Manifest.Id, "zotero_user_id", userId, ct);
                await _context.SetSettingAsync(Manifest.Id, "zotero_api_key", apiKey, ct);
            }
        }
        else if (_context is not null)
        {
            userId = (await _context.GetSettingAsync(Manifest.Id, "zotero_user_id", ct))?.Trim();
            apiKey = (await _context.GetSettingAsync(Manifest.Id, "zotero_api_key", ct))?.Trim();

            // Backward compatibility with legacy combined zotero_web_creds
            if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(apiKey))
            {
                var legacy = await _context.GetSettingAsync(Manifest.Id, "zotero_web_creds", ct);
                if (!string.IsNullOrWhiteSpace(legacy) && legacy.Contains('|'))
                {
                    var parts = legacy.Split('|', 2);
                    userId = parts[0].Trim();
                    apiKey = parts[1].Trim();
                }
            }
        }

        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(apiKey))
            return new PluginExecutionResult(false, "Zotero Web API", "",
                "Please sign in to Zotero Web first (tap 'Sign In / Configure' to enter your User ID and API Key from zotero.org/settings/keys).");

        var allItems = new List<ReferenceItem>();
        for (int start = 0; start < 200; start += 100)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.zotero.org/users/{Uri.EscapeDataString(userId)}/items/top?limit=100&start={start}");
            req.Headers.TryAddWithoutValidation("Zotero-API-Key", apiKey);
            req.Headers.TryAddWithoutValidation("Zotero-API-Version", "3");

            using var resp = await Http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                if (start == 0)
                    return new PluginExecutionResult(false, "Zotero Web API", "",
                        $"Zotero API returned HTTP {(int)resp.StatusCode}. Verify your User ID and API Key permissions.");
                break;
            }

            var batch = ParseZoteroJson(await resp.Content.ReadAsStringAsync(ct), "Zotero Web");
            allItems.AddRange(batch);
            if (batch.Count < 100) break;
        }

        return BuildImportResult("Zotero Web Library", "Zotero Library", allItems);
    }

    private async Task<PluginExecutionResult> FetchZoteroLocalAsync(CancellationToken ct)
    {
        try
        {
            var allItems = new List<ReferenceItem>();
            for (int start = 0; start < 200; start += 100)
            {
                using var resp = await Http.GetAsync($"http://localhost:23119/api/users/0/items/top?limit=100&start={start}", ct);
                if (!resp.IsSuccessStatusCode)
                {
                    if (start == 0)
                        return new PluginExecutionResult(false, "Local Zotero", "",
                            $"Local Zotero API returned HTTP {(int)resp.StatusCode}. Enable Zotero Settings → Advanced → 'Allow other applications on this computer to communicate with Zotero'.");
                    break;
                }
                var batch = ParseZoteroJson(await resp.Content.ReadAsStringAsync(ct), "Zotero Local");
                allItems.AddRange(batch);
                if (batch.Count < 100) break;
            }
            return BuildImportResult("Local Zotero Desktop", "Zotero Local", allItems);
        }
        catch (HttpRequestException)
        {
            return new PluginExecutionResult(false, "Local Zotero", "",
                "Could not connect to Zotero Desktop at http://localhost:23119.\n\nQuick tips:\n• Open Zotero 7 Desktop on this machine.\n• Enable Zotero Settings → Advanced → 'Allow other applications on this computer to communicate with Zotero'.\n• Or export your library as `.bib` / `.ris` and import it directly.");
        }
    }

    private async Task<PluginExecutionResult> FetchMendeleyAsync(string? input, CancellationToken ct)
    {
        var token = input?.Trim();
        if (string.IsNullOrWhiteSpace(token) && _context is not null)
            token = await _context.GetSettingAsync(Manifest.Id, "mendeley_token", ct);

        if (string.IsNullOrWhiteSpace(token))
            return new PluginExecutionResult(false, "Mendeley", "",
                "Enter your Mendeley OAuth Bearer token (or export your Mendeley library as `.bib` / `.ris` and use 'Import BibTeX / RIS').");

        if (_context is not null)
            await _context.SetSettingAsync(Manifest.Id, "mendeley_token", token, ct);

        using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.mendeley.com/documents?limit=30&view=all");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await Http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
            return new PluginExecutionResult(false, "Mendeley", "",
                $"Mendeley API returned HTTP {(int)resp.StatusCode}. Check that your OAuth token is valid and not expired.");

        var json = await resp.Content.ReadAsStringAsync(ct);
        var items = new List<ReferenceItem>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                var title = el.TryGetProperty("title", out var t) ? t.GetString() ?? "Untitled" : "Untitled";
                var year = el.TryGetProperty("year", out var y) ? y.ToString() : "";
                var venue = el.TryGetProperty("source", out var s) ? s.GetString() ?? "" : "";
                var abs = el.TryGetProperty("abstract", out var a) ? a.GetString() ?? "" : "";
                var doi = "";
                if (el.TryGetProperty("identifiers", out var ids) && ids.TryGetProperty("doi", out var d))
                    doi = d.GetString() ?? "";
                var authors = new List<string>();
                if (el.TryGetProperty("authors", out var aArr) && aArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var au in aArr.EnumerateArray())
                    {
                        var fn = au.TryGetProperty("first_name", out var f) ? f.GetString() : "";
                        var ln = au.TryGetProperty("last_name", out var l) ? l.GetString() : "";
                        var name = $"{fn} {ln}".Trim();
                        if (!string.IsNullOrEmpty(name)) authors.Add(name);
                    }
                }
                items.Add(new ReferenceItem("Mendeley", title, string.Join(", ", authors), year, venue, doi, abs));
            }
        }

        return BuildImportResult("Mendeley Library", "Mendeley Library", items);
    }

    public static async Task<PluginExecutionResult> ParseBibOrRisAsync(string? input, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input))
            return new PluginExecutionResult(false, "BibTeX / RIS Import", "", "Provide a `.bib` or `.ris` file path, or paste BibTeX / RIS text.");

        var text = File.Exists(input.Trim().Trim('"'))
            ? await File.ReadAllTextAsync(input.Trim().Trim('"'), ct)
            : input;

        var items = text.Contains("TY  -", StringComparison.Ordinal)
            ? ParseRis(text)
            : ParseBibTeX(text);

        if (items.Count == 0)
            return new PluginExecutionResult(false, "BibTeX / RIS Import", "", "No valid BibTeX (@article/@inproceedings/...) or RIS (TY  - ...) entries were found.");

        return BuildImportResult("Imported Reference Library", "Imported References", items);
    }

    private static PluginExecutionResult BuildImportResult(string heading, string folderName, List<ReferenceItem> items)
    {
        var meta = new Dictionary<string, string>
        {
            ["folder_name"] = folderName,
            ["imported_items_json"] = JsonSerializer.Serialize(items)
        };
        return new PluginExecutionResult(true, $"{heading} ({items.Count})", FormatItemsMarkdown(heading, items), Metadata: meta);
    }

    public static List<ReferenceItem> ParseBibTeX(string bib)
    {
        var list = new List<ReferenceItem>();
        var entries = Regex.Split(bib, @"(?=@\w+\s*\{)").Where(e => e.TrimStart().StartsWith('@'));
        foreach (var entry in entries)
        {
            string Field(string name)
            {
                var m = Regex.Match(entry, $@"\b{name}\s*=\s*(?:\{{([^{{}}]*)\}}|""([^""]*)""|(\d+))", RegexOptions.IgnoreCase);
                if (!m.Success) return "";
                return (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value).Trim();
            }

            var title = Field("title");
            if (string.IsNullOrWhiteSpace(title)) continue;
            list.Add(new ReferenceItem("BibTeX", title, Field("author"), Field("year"), Field("journal") is { Length: > 0 } j ? j : Field("booktitle"), Field("doi"), Field("abstract")));
        }
        return list;
    }

    public static List<ReferenceItem> ParseRis(string ris)
    {
        var list = new List<ReferenceItem>();
        var records = Regex.Split(ris, @"^\s*ER\s*-.*$", RegexOptions.Multiline);
        foreach (var rec in records)
        {
            string title = "", year = "", venue = "", doi = "", abs = "";
            var authors = new List<string>();
            foreach (var rawLine in rec.Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.Length < 6 || line[2] != ' ' || line[4] != '-') continue;
                var tag = line[..2];
                var val = line[5..].Trim();
                switch (tag)
                {
                    case "TI": case "T1": title = val; break;
                    case "AU": case "A1": authors.Add(val); break;
                    case "PY": case "Y1": year = val.Length >= 4 ? val[..4] : val; break;
                    case "JO": case "JF": case "T2": venue = val; break;
                    case "DO": doi = val; break;
                    case "AB": abs = val; break;
                }
            }
            if (!string.IsNullOrWhiteSpace(title))
                list.Add(new ReferenceItem("RIS", title, string.Join(", ", authors), year, venue, doi, abs));
        }
        return list;
    }

    private static List<ReferenceItem> ParseZoteroJson(string json, string source)
    {
        var items = new List<ReferenceItem>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return items;
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            if (!el.TryGetProperty("data", out var data)) continue;
            var title = data.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(title)) continue;
            var date = data.TryGetProperty("date", out var dt) ? dt.GetString() ?? "" : "";
            var venue = data.TryGetProperty("publicationTitle", out var pub) ? pub.GetString() ?? "" : "";
            var doi = data.TryGetProperty("DOI", out var d) ? d.GetString() ?? "" : "";
            var abs = data.TryGetProperty("abstractNote", out var ab) ? ab.GetString() ?? "" : "";
            var authors = new List<string>();
            if (data.TryGetProperty("creators", out var cr) && cr.ValueKind == JsonValueKind.Array)
            {
                foreach (var c in cr.EnumerateArray())
                {
                    var fn = c.TryGetProperty("firstName", out var f) ? f.GetString() : "";
                    var ln = c.TryGetProperty("lastName", out var l) ? l.GetString() : "";
                    var full = $"{fn} {ln}".Trim();
                    if (!string.IsNullOrEmpty(full)) authors.Add(full);
                }
            }
            items.Add(new ReferenceItem(source, title, string.Join(", ", authors), date, venue, doi, abs));
        }
        return items;
    }

    private static string FormatItemsMarkdown(string heading, List<ReferenceItem> items)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"## {heading} ({items.Count} references)\n");
        foreach (var it in items)
        {
            sb.AppendLine($"- **{it.Title}** ({(string.IsNullOrWhiteSpace(it.Year) ? "n.d." : it.Year)})");
            if (!string.IsNullOrWhiteSpace(it.Authors)) sb.AppendLine($"  - Authors: {it.Authors}");
            if (!string.IsNullOrWhiteSpace(it.Venue)) sb.AppendLine($"  - Venue: {it.Venue}");
            if (!string.IsNullOrWhiteSpace(it.Doi)) sb.AppendLine($"  - DOI: `{it.Doi}`");
        }
        return sb.ToString();
    }
}
