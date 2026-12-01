using Microsoft.Data.Sqlite;
using MRA.Core.Models;

namespace MRA.Core.Storage;

/// <summary>
/// Lightweight embedded SQLite + FTS5 database that works identically on Windows and Android.
/// Stores documents, full-text search index, chats, attachments, provider profiles, and plugin state.
/// </summary>
public sealed class MraDatabase : IDisposable
{
    private readonly string _connectionString;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public string DatabasePath { get; }

    public MraDatabase(string databasePath)
    {
        DatabasePath = databasePath;
        var dir = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();

        InitializeSchema();
    }

    private SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        return conn;
    }

    private void InitializeSchema()
    {
        using var conn = OpenConnection();
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON;";
        pragma.ExecuteNonQuery();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS documents (
                id TEXT PRIMARY KEY,
                title TEXT NOT NULL,
                authors TEXT NOT NULL DEFAULT '',
                year INTEGER NULL,
                source_kind INTEGER NOT NULL DEFAULT 0,
                file_type TEXT NOT NULL DEFAULT 'TXT',
                file_path TEXT NULL,
                folder_root TEXT NULL,
                doi TEXT NULL,
                external_id TEXT NULL,
                source_url TEXT NULL,
                pdf_url TEXT NULL,
                abstract TEXT NOT NULL DEFAULT '',
                full_text TEXT NOT NULL DEFAULT '',
                citation_count INTEGER NOT NULL DEFAULT 0,
                content_hash TEXT NOT NULL DEFAULT '',
                added_utc TEXT NOT NULL
            );

            CREATE VIRTUAL TABLE IF NOT EXISTS documents_fts USING fts5(
                doc_id UNINDEXED,
                title,
                authors,
                abstract,
                full_text
            );

            CREATE TABLE IF NOT EXISTS chat_sessions (
                id TEXT PRIMARY KEY,
                title TEXT NOT NULL,
                created_utc TEXT NOT NULL,
                updated_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS chat_attachments (
                session_id TEXT NOT NULL,
                document_id TEXT NOT NULL,
                PRIMARY KEY (session_id, document_id),
                FOREIGN KEY (session_id) REFERENCES chat_sessions(id) ON DELETE CASCADE,
                FOREIGN KEY (document_id) REFERENCES documents(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS chat_messages (
                id TEXT PRIMARY KEY,
                session_id TEXT NOT NULL,
                role TEXT NOT NULL,
                content TEXT NOT NULL,
                model_label TEXT NULL,
                created_utc TEXT NOT NULL,
                FOREIGN KEY (session_id) REFERENCES chat_sessions(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS provider_profiles (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                kind INTEGER NOT NULL,
                base_url TEXT NOT NULL,
                model TEXT NOT NULL,
                api_key TEXT NOT NULL DEFAULT '',
                is_default INTEGER NOT NULL DEFAULT 0,
                temperature REAL NOT NULL DEFAULT 0.4,
                max_tokens INTEGER NOT NULL DEFAULT 4096
            );

            CREATE TABLE IF NOT EXISTS settings (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS watched_folders (
                folder_path TEXT PRIMARY KEY,
                last_synced_utc TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();
    }

    // ── Documents ─────────────────────────────────────────────────────────────

    public async Task UpsertDocumentAsync(ResearchDocument doc, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO documents (
                        id, title, authors, year, source_kind, file_type, file_path, folder_root,
                        doi, external_id, source_url, pdf_url, abstract, full_text, citation_count, content_hash, added_utc
                    ) VALUES (
                        $id, $title, $authors, $year, $source_kind, $file_type, $file_path, $folder_root,
                        $doi, $external_id, $source_url, $pdf_url, $abstract, $full_text, $citation_count, $content_hash, $added_utc
                    )
                    ON CONFLICT(id) DO UPDATE SET
                        title = excluded.title,
                        authors = excluded.authors,
                        year = excluded.year,
                        file_type = excluded.file_type,
                        file_path = excluded.file_path,
                        folder_root = excluded.folder_root,
                        doi = excluded.doi,
                        external_id = excluded.external_id,
                        source_url = excluded.source_url,
                        pdf_url = excluded.pdf_url,
                        abstract = excluded.abstract,
                        full_text = excluded.full_text,
                        citation_count = excluded.citation_count,
                        content_hash = excluded.content_hash;
                    """;
                cmd.Parameters.AddWithValue("$id", doc.Id);
                cmd.Parameters.AddWithValue("$title", doc.Title);
                cmd.Parameters.AddWithValue("$authors", doc.Authors);
                cmd.Parameters.AddWithValue("$year", (object?)doc.Year ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$source_kind", (int)doc.SourceKind);
                cmd.Parameters.AddWithValue("$file_type", doc.FileType);
                cmd.Parameters.AddWithValue("$file_path", (object?)doc.FilePath ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$folder_root", (object?)doc.FolderRoot ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$doi", (object?)doc.Doi ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$external_id", (object?)doc.ExternalId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$source_url", (object?)doc.SourceUrl ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$pdf_url", (object?)doc.PdfUrl ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$abstract", doc.Abstract);
                cmd.Parameters.AddWithValue("$full_text", doc.FullText);
                cmd.Parameters.AddWithValue("$citation_count", doc.CitationCount);
                cmd.Parameters.AddWithValue("$content_hash", doc.ContentHash);
                cmd.Parameters.AddWithValue("$added_utc", doc.AddedUtc.ToString("O"));
                await cmd.ExecuteNonQueryAsync(ct);
            }

            using (var delFts = conn.CreateCommand())
            {
                delFts.Transaction = tx;
                delFts.CommandText = "DELETE FROM documents_fts WHERE doc_id = $id;";
                delFts.Parameters.AddWithValue("$id", doc.Id);
                await delFts.ExecuteNonQueryAsync(ct);
            }

            using (var insFts = conn.CreateCommand())
            {
                insFts.Transaction = tx;
                insFts.CommandText = """
                    INSERT INTO documents_fts (doc_id, title, authors, abstract, full_text)
                    VALUES ($id, $title, $authors, $abstract, $full_text);
                    """;
                insFts.Parameters.AddWithValue("$id", doc.Id);
                insFts.Parameters.AddWithValue("$title", doc.Title);
                insFts.Parameters.AddWithValue("$authors", doc.Authors);
                insFts.Parameters.AddWithValue("$abstract", doc.Abstract);
                insFts.Parameters.AddWithValue("$full_text", doc.FullText);
                await insFts.ExecuteNonQueryAsync(ct);
            }

            tx.Commit();
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<ResearchDocument?> GetDocumentByFilePathAsync(string filePath, CancellationToken ct = default)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM documents WHERE file_path = $path LIMIT 1;";
        cmd.Parameters.AddWithValue("$path", filePath);
        using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadDocument(reader) : null;
    }

    public async Task<List<ResearchDocument>> GetDocumentsAsync(string? folderRoot = null, CancellationToken ct = default)
    {
        var results = new List<ResearchDocument>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        if (string.IsNullOrWhiteSpace(folderRoot))
        {
            cmd.CommandText = "SELECT * FROM documents ORDER BY added_utc DESC;";
        }
        else
        {
            cmd.CommandText = "SELECT * FROM documents WHERE folder_root = $folder ORDER BY title ASC;";
            cmd.Parameters.AddWithValue("$folder", folderRoot);
        }
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            results.Add(ReadDocument(reader));
        return results;
    }

    public async Task<List<ResearchDocument>> GetDocumentsByIdsAsync(IEnumerable<string> ids, CancellationToken ct = default)
    {
        var idList = ids.Distinct().ToList();
        if (idList.Count == 0) return [];

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        var paramNames = idList.Select((_, i) => $"$id{i}").ToList();
        cmd.CommandText = $"SELECT * FROM documents WHERE id IN ({string.Join(",", paramNames)});";
        for (int i = 0; i < idList.Count; i++)
            cmd.Parameters.AddWithValue(paramNames[i], idList[i]);

        var results = new List<ResearchDocument>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            results.Add(ReadDocument(reader));
        return results;
    }

    public async Task<List<(string DocumentId, string Snippet)>> SearchDocumentsFtsAsync(
        string query,
        IEnumerable<string>? restrictToDocIds = null,
        int limit = 12,
        CancellationToken ct = default)
    {
        var sanitized = SanitizeFtsQuery(query);
        if (string.IsNullOrWhiteSpace(sanitized)) return [];

        var restricted = restrictToDocIds?.Distinct().ToList();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();

        var filterSql = "";
        if (restricted is { Count: > 0 })
        {
            var names = restricted.Select((_, i) => $"$d{i}").ToList();
            filterSql = $" AND doc_id IN ({string.Join(",", names)})";
            for (int i = 0; i < restricted.Count; i++)
                cmd.Parameters.AddWithValue(names[i], restricted[i]);
        }

        cmd.CommandText = $"""
            SELECT doc_id, snippet(documents_fts, 4, '[', ']', ' ... ', 48)
            FROM documents_fts
            WHERE documents_fts MATCH $q{filterSql}
            ORDER BY bm25(documents_fts)
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$q", sanitized);
        cmd.Parameters.AddWithValue("$limit", limit);

        var hits = new List<(string, string)>();
        try
        {
            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                hits.Add((reader.GetString(0), reader.IsDBNull(1) ? "" : reader.GetString(1)));
        }
        catch (SqliteException)
        {
            // Fallback gracefully if query syntax isn't valid FTS5
        }
        return hits;
    }

    public async Task DeleteDocumentAsync(string docId, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using (var c1 = conn.CreateCommand())
            {
                c1.Transaction = tx;
                c1.CommandText = "DELETE FROM documents_fts WHERE doc_id = $id;";
                c1.Parameters.AddWithValue("$id", docId);
                await c1.ExecuteNonQueryAsync(ct);
            }
            using (var c2 = conn.CreateCommand())
            {
                c2.Transaction = tx;
                c2.CommandText = "DELETE FROM documents WHERE id = $id;";
                c2.Parameters.AddWithValue("$id", docId);
                await c2.ExecuteNonQueryAsync(ct);
            }
            tx.Commit();
        }
        finally { _writeLock.Release(); }
    }

    // ── Watched Folders ───────────────────────────────────────────────────────

    public async Task SaveWatchedFolderAsync(string folderPath, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO watched_folders (folder_path, last_synced_utc)
                VALUES ($p, $t)
                ON CONFLICT(folder_path) DO UPDATE SET last_synced_utc = excluded.last_synced_utc;
                """;
            cmd.Parameters.AddWithValue("$p", folderPath);
            cmd.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O"));
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task<List<string>> GetWatchedFoldersAsync(CancellationToken ct = default)
    {
        var list = new List<string>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT folder_path FROM watched_folders ORDER BY last_synced_utc DESC;";
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(reader.GetString(0));
        return list;
    }

    public async Task<int> DeleteFolderDocumentsAsync(string folderRoot, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using (var fts = conn.CreateCommand())
            {
                fts.Transaction = tx;
                fts.CommandText = "DELETE FROM documents_fts WHERE doc_id IN (SELECT id FROM documents WHERE folder_root = $f);";
                fts.Parameters.AddWithValue("$f", folderRoot);
                await fts.ExecuteNonQueryAsync(ct);
            }
            int removed;
            using (var docs = conn.CreateCommand())
            {
                docs.Transaction = tx;
                docs.CommandText = "DELETE FROM documents WHERE folder_root = $f;";
                docs.Parameters.AddWithValue("$f", folderRoot);
                removed = await docs.ExecuteNonQueryAsync(ct);
            }
            using (var wf = conn.CreateCommand())
            {
                wf.Transaction = tx;
                wf.CommandText = "DELETE FROM watched_folders WHERE folder_path = $f;";
                wf.Parameters.AddWithValue("$f", folderRoot);
                await wf.ExecuteNonQueryAsync(ct);
            }
            tx.Commit();
            return removed;
        }
        finally { _writeLock.Release(); }
    }

    // ── Chat Sessions & Attachments ───────────────────────────────────────────

    public async Task UpsertChatSessionAsync(ChatSession session, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO chat_sessions (id, title, created_utc, updated_utc)
                VALUES ($id, $title, $c, $u)
                ON CONFLICT(id) DO UPDATE SET title = excluded.title, updated_utc = excluded.updated_utc;
                """;
            cmd.Parameters.AddWithValue("$id", session.Id);
            cmd.Parameters.AddWithValue("$title", session.Title);
            cmd.Parameters.AddWithValue("$c", session.CreatedUtc.ToString("O"));
            cmd.Parameters.AddWithValue("$u", session.UpdatedUtc.ToString("O"));
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task<List<ChatSession>> GetChatSessionsAsync(CancellationToken ct = default)
    {
        var list = new List<ChatSession>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, title, created_utc, updated_utc FROM chat_sessions ORDER BY updated_utc DESC;";
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new ChatSession
            {
                Id = reader.GetString(0),
                Title = reader.GetString(1),
                CreatedUtc = DateTime.Parse(reader.GetString(2)),
                UpdatedUtc = DateTime.Parse(reader.GetString(3))
            });
        }

        foreach (var session in list)
            session.AttachedDocumentIds = await GetChatAttachmentsAsync(session.Id, ct);

        return list;
    }

    public async Task RenameChatSessionAsync(string sessionId, string newTitle, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE chat_sessions SET title = $t, updated_utc = $u WHERE id = $id;";
            cmd.Parameters.AddWithValue("$t", newTitle.Trim());
            cmd.Parameters.AddWithValue("$u", DateTime.UtcNow.ToString("O"));
            cmd.Parameters.AddWithValue("$id", sessionId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task DeleteChatSessionAsync(string sessionId, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM chat_sessions WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", sessionId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task AttachDocumentsToChatAsync(string sessionId, IEnumerable<string> documentIds, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            foreach (var docId in documentIds.Distinct())
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT OR IGNORE INTO chat_attachments (session_id, document_id) VALUES ($s, $d);";
                cmd.Parameters.AddWithValue("$s", sessionId);
                cmd.Parameters.AddWithValue("$d", docId);
                await cmd.ExecuteNonQueryAsync(ct);
            }
            tx.Commit();
        }
        finally { _writeLock.Release(); }
    }

    public async Task DetachDocumentFromChatAsync(string sessionId, string documentId, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM chat_attachments WHERE session_id = $s AND document_id = $d;";
            cmd.Parameters.AddWithValue("$s", sessionId);
            cmd.Parameters.AddWithValue("$d", documentId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task<List<string>> GetChatAttachmentsAsync(string sessionId, CancellationToken ct = default)
    {
        var list = new List<string>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT document_id FROM chat_attachments WHERE session_id = $s;";
        cmd.Parameters.AddWithValue("$s", sessionId);
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(reader.GetString(0));
        return list;
    }

    public async Task AddChatMessageAsync(ChatMessage message, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO chat_messages (id, session_id, role, content, model_label, created_utc)
                VALUES ($id, $s, $r, $c, $m, $t);
                UPDATE chat_sessions SET updated_utc = $t WHERE id = $s;
                """;
            cmd.Parameters.AddWithValue("$id", message.Id);
            cmd.Parameters.AddWithValue("$s", message.SessionId);
            cmd.Parameters.AddWithValue("$r", message.Role);
            cmd.Parameters.AddWithValue("$c", message.Content);
            cmd.Parameters.AddWithValue("$m", (object?)message.ModelLabel ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$t", message.CreatedUtc.ToString("O"));
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task<List<ChatMessage>> GetChatMessagesAsync(string sessionId, CancellationToken ct = default)
    {
        var list = new List<ChatMessage>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, session_id, role, content, model_label, created_utc FROM chat_messages WHERE session_id = $s ORDER BY created_utc ASC;";
        cmd.Parameters.AddWithValue("$s", sessionId);
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new ChatMessage
            {
                Id = reader.GetString(0),
                SessionId = reader.GetString(1),
                Role = reader.GetString(2),
                Content = reader.GetString(3),
                ModelLabel = reader.IsDBNull(4) ? null : reader.GetString(4),
                CreatedUtc = DateTime.Parse(reader.GetString(5))
            });
        }
        return list;
    }

    // ── Provider Profiles ─────────────────────────────────────────────────────

    public async Task UpsertProviderProfileAsync(AiProviderProfile profile, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            if (profile.IsDefault)
            {
                using var clear = conn.CreateCommand();
                clear.Transaction = tx;
                clear.CommandText = "UPDATE provider_profiles SET is_default = 0;";
                await clear.ExecuteNonQueryAsync(ct);
            }
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO provider_profiles (id, name, kind, base_url, model, api_key, is_default, temperature, max_tokens)
                    VALUES ($id, $n, $k, $u, $m, $a, $d, $t, $mx)
                    ON CONFLICT(id) DO UPDATE SET
                        name = excluded.name, kind = excluded.kind, base_url = excluded.base_url,
                        model = excluded.model, api_key = excluded.api_key, is_default = excluded.is_default,
                        temperature = excluded.temperature, max_tokens = excluded.max_tokens;
                    """;
                cmd.Parameters.AddWithValue("$id", profile.Id);
                cmd.Parameters.AddWithValue("$n", profile.Name);
                cmd.Parameters.AddWithValue("$k", (int)profile.Kind);
                cmd.Parameters.AddWithValue("$u", profile.BaseUrl);
                cmd.Parameters.AddWithValue("$m", profile.Model);
                cmd.Parameters.AddWithValue("$a", profile.ApiKey);
                cmd.Parameters.AddWithValue("$d", profile.IsDefault ? 1 : 0);
                cmd.Parameters.AddWithValue("$t", profile.Temperature);
                cmd.Parameters.AddWithValue("$mx", profile.MaxTokens);
                await cmd.ExecuteNonQueryAsync(ct);
            }
            tx.Commit();
        }
        finally { _writeLock.Release(); }
    }

    public async Task<List<AiProviderProfile>> GetProviderProfilesAsync(CancellationToken ct = default)
    {
        var list = new List<AiProviderProfile>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, kind, base_url, model, api_key, is_default, temperature, max_tokens FROM provider_profiles ORDER BY is_default DESC, name ASC;";
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new AiProviderProfile
            {
                Id = reader.GetString(0),
                Name = reader.GetString(1),
                Kind = (AiProviderKind)reader.GetInt32(2),
                BaseUrl = reader.GetString(3),
                Model = reader.GetString(4),
                ApiKey = reader.GetString(5),
                IsDefault = reader.GetInt32(6) == 1,
                Temperature = reader.GetDouble(7),
                MaxTokens = reader.GetInt32(8)
            });
        }
        return list;
    }

    public async Task DeleteProviderProfileAsync(string id, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM provider_profiles WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    // ── Key-Value Settings (App & Plugins) ────────────────────────────────────

    public async Task<string?> GetSettingAsync(string key, CancellationToken ct = default)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key = $k LIMIT 1;";
        cmd.Parameters.AddWithValue("$k", key);
        var result = await cmd.ExecuteScalarAsync(ct);
        return result == null || result == DBNull.Value ? null : Convert.ToString(result);
    }

    public async Task SetSettingAsync(string key, string value, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO settings (key, value) VALUES ($k, $v)
                ON CONFLICT(key) DO UPDATE SET value = excluded.value;
                """;
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$v", value);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    private static ResearchDocument ReadDocument(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        Title = r.GetString(1),
        Authors = r.GetString(2),
        Year = r.IsDBNull(3) ? null : r.GetInt32(3),
        SourceKind = (DocumentSourceKind)r.GetInt32(4),
        FileType = r.GetString(5),
        FilePath = r.IsDBNull(6) ? null : r.GetString(6),
        FolderRoot = r.IsDBNull(7) ? null : r.GetString(7),
        Doi = r.IsDBNull(8) ? null : r.GetString(8),
        ExternalId = r.IsDBNull(9) ? null : r.GetString(9),
        SourceUrl = r.IsDBNull(10) ? null : r.GetString(10),
        PdfUrl = r.IsDBNull(11) ? null : r.GetString(11),
        Abstract = r.GetString(12),
        FullText = r.GetString(13),
        CitationCount = r.GetInt32(14),
        ContentHash = r.GetString(15),
        AddedUtc = DateTime.Parse(r.GetString(16))
    };

    private static string SanitizeFtsQuery(string query)
    {
        var tokens = query
            .Split([' ', '\t', '\r', '\n', ',', '.', ';', ':', '?', '!', '(', ')', '"', '\'', '-', '/'],
                StringSplitOptions.RemoveEmptyEntries)
            .Select(t => new string(t.Where(char.IsLetterOrDigit).ToArray()))
            .Where(t => t.Length >= 2)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .ToList();

        return tokens.Count == 0 ? string.Empty : string.Join(" OR ", tokens.Select(t => $"{t}*"));
    }

    public void Dispose() => _writeLock.Dispose();
}
