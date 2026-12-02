using Microsoft.Data.Sqlite;
using MRA.Core.Models;
using MRA.Core.Security;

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
            Cache = SqliteCacheMode.Shared,
            ForeignKeys = true
        }.ToString();

        InitializeSchema();
    }

    private SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;";
        pragma.ExecuteNonQuery();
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

            CREATE TABLE IF NOT EXISTS document_chunks (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                doc_id TEXT NOT NULL,
                chunk_index INTEGER NOT NULL,
                page_range TEXT NOT NULL DEFAULT '',
                heading TEXT NOT NULL DEFAULT '',
                content TEXT NOT NULL,
                FOREIGN KEY (doc_id) REFERENCES documents(id) ON DELETE CASCADE
            );

            CREATE VIRTUAL TABLE IF NOT EXISTS document_chunks_fts USING fts5(
                chunk_id UNINDEXED,
                doc_id UNINDEXED,
                heading,
                content
            );

            CREATE TABLE IF NOT EXISTS ai_usage_stats (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                timestamp_utc TEXT NOT NULL,
                provider_name TEXT NOT NULL,
                model TEXT NOT NULL,
                est_input_tokens INTEGER NOT NULL,
                est_output_tokens INTEGER NOT NULL,
                latency_ms INTEGER NOT NULL,
                success INTEGER NOT NULL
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
                // Cap main FTS full_text at 120K chars; large textbooks are fully indexed via document_chunks_fts!
                insFts.Parameters.AddWithValue("$full_text", doc.FullText.Length > 120000 ? doc.FullText[..120000] : doc.FullText);
                await insFts.ExecuteNonQueryAsync(ct);
            }

            // Rebuild indexed chunks for fast textbook / large-file retrieval
            using (var delChunkFts = conn.CreateCommand())
            {
                delChunkFts.Transaction = tx;
                delChunkFts.CommandText = "DELETE FROM document_chunks_fts WHERE doc_id = $id;";
                delChunkFts.Parameters.AddWithValue("$id", doc.Id);
                await delChunkFts.ExecuteNonQueryAsync(ct);
            }
            using (var delChunks = conn.CreateCommand())
            {
                delChunks.Transaction = tx;
                delChunks.CommandText = "DELETE FROM document_chunks WHERE doc_id = $id;";
                delChunks.Parameters.AddWithValue("$id", doc.Id);
                await delChunks.ExecuteNonQueryAsync(ct);
            }

            var chunks = BuildDocumentChunks(doc.FullText);
            for (int ci = 0; ci < chunks.Count; ci++)
            {
                var (pageRange, heading, body) = chunks[ci];
                long chunkRowId;
                using (var insChunk = conn.CreateCommand())
                {
                    insChunk.Transaction = tx;
                    insChunk.CommandText = """
                        INSERT INTO document_chunks (doc_id, chunk_index, page_range, heading, content)
                        VALUES ($docId, $idx, $pr, $hd, $body);
                        SELECT last_insert_rowid();
                        """;
                    insChunk.Parameters.AddWithValue("$docId", doc.Id);
                    insChunk.Parameters.AddWithValue("$idx", ci);
                    insChunk.Parameters.AddWithValue("$pr", pageRange);
                    insChunk.Parameters.AddWithValue("$hd", heading);
                    insChunk.Parameters.AddWithValue("$body", body);
                    chunkRowId = Convert.ToInt64(await insChunk.ExecuteScalarAsync(ct));
                }
                using (var insChunkFts = conn.CreateCommand())
                {
                    insChunkFts.Transaction = tx;
                    insChunkFts.CommandText = """
                        INSERT INTO document_chunks_fts (chunk_id, doc_id, heading, content)
                        VALUES ($cid, $docId, $hd, $body);
                        """;
                    insChunkFts.Parameters.AddWithValue("$cid", chunkRowId);
                    insChunkFts.Parameters.AddWithValue("$docId", doc.Id);
                    insChunkFts.Parameters.AddWithValue("$hd", heading);
                    insChunkFts.Parameters.AddWithValue("$body", body);
                    await insChunkFts.ExecuteNonQueryAsync(ct);
                }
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

    /// <summary>
    /// Fast metadata-only query (omits multi-MB full_text) so listing libraries with large textbooks stays instant and low-RAM.
    /// </summary>
    public async Task<List<ResearchDocument>> GetDocumentsMetadataAsync(string? folderRoot = null, CancellationToken ct = default)
    {
        var results = new List<ResearchDocument>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        const string cols = "id, title, authors, year, source_kind, file_type, file_path, folder_root, doi, external_id, source_url, pdf_url, abstract, '' AS full_text, citation_count, content_hash, added_utc";
        if (string.IsNullOrWhiteSpace(folderRoot))
        {
            cmd.CommandText = $"SELECT {cols} FROM documents ORDER BY added_utc DESC;";
        }
        else
        {
            cmd.CommandText = $"SELECT {cols} FROM documents WHERE folder_root = $folder ORDER BY title ASC;";
            cmd.Parameters.AddWithValue("$folder", folderRoot);
        }
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            results.Add(ReadDocument(reader));
        return results;
    }

    public async Task<ResearchDocument?> GetDocumentByIdAsync(string docId, CancellationToken ct = default)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM documents WHERE id = $id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", docId);
        using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadDocument(reader) : null;
    }

    public async Task<List<(string DocumentId, string PageRange, string Heading, string Content)>> SearchChunksFtsAsync(
        string query,
        IEnumerable<string> restrictToDocIds,
        int limit = 10,
        CancellationToken ct = default)
    {
        var sanitized = SanitizeFtsQuery(query);
        var restricted = restrictToDocIds.Distinct().ToList();
        if (restricted.Count == 0) return [];

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        var names = restricted.Select((_, i) => $"$d{i}").ToList();
        for (int i = 0; i < restricted.Count; i++)
            cmd.Parameters.AddWithValue(names[i], restricted[i]);

        if (!string.IsNullOrWhiteSpace(sanitized))
        {
            cmd.CommandText = $"""
                SELECT c.doc_id, c.page_range, c.heading, c.content
                FROM document_chunks_fts f
                JOIN document_chunks c ON c.id = f.chunk_id
                WHERE document_chunks_fts MATCH $q AND f.doc_id IN ({string.Join(",", names)})
                ORDER BY bm25(document_chunks_fts)
                LIMIT $limit;
                """;
            cmd.Parameters.AddWithValue("$q", sanitized);
            cmd.Parameters.AddWithValue("$limit", limit);
        }
        else
        {
            cmd.CommandText = $"""
                SELECT doc_id, page_range, heading, content
                FROM document_chunks
                WHERE doc_id IN ({string.Join(",", names)}) AND chunk_index = 0
                LIMIT $limit;
                """;
            cmd.Parameters.AddWithValue("$limit", limit);
        }

        var hits = new List<(string, string, string, string)>();
        try
        {
            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                hits.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
        }
        catch (SqliteException) { }
        return hits;
    }

    // ── AI Usage Stats ────────────────────────────────────────────────────────

    public async Task RecordAiUsageAsync(
        string providerName, string model, int estInputTokens, int estOutputTokens, long latencyMs, bool success, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO ai_usage_stats (timestamp_utc, provider_name, model, est_input_tokens, est_output_tokens, latency_ms, success)
                VALUES ($t, $p, $m, $in, $out, $lat, $ok);
                """;
            cmd.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O"));
            cmd.Parameters.AddWithValue("$p", providerName);
            cmd.Parameters.AddWithValue("$m", model);
            cmd.Parameters.AddWithValue("$in", estInputTokens);
            cmd.Parameters.AddWithValue("$out", estOutputTokens);
            cmd.Parameters.AddWithValue("$lat", latencyMs);
            cmd.Parameters.AddWithValue("$ok", success ? 1 : 0);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    public async Task<List<(string Model, int Calls, int SuccessCalls, long InputTokens, long OutputTokens, double AvgLatencyMs)>> GetAiUsageSummaryAsync(CancellationToken ct = default)
    {
        var list = new List<(string, int, int, long, long, double)>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT model, COUNT(*), SUM(success), SUM(est_input_tokens), SUM(est_output_tokens), AVG(latency_ms)
            FROM ai_usage_stats
            GROUP BY model
            ORDER BY COUNT(*) DESC;
            """;
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add((
                reader.GetString(0),
                reader.GetInt32(1),
                reader.IsDBNull(2) ? 0 : reader.GetInt32(2),
                reader.IsDBNull(3) ? 0 : reader.GetInt64(3),
                reader.IsDBNull(4) ? 0 : reader.GetInt64(4),
                reader.IsDBNull(5) ? 0 : reader.GetDouble(5)
            ));
        }
        return list;
    }

    public async Task ClearAiUsageStatsAsync(CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM ai_usage_stats;";
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    private static List<(string PageRange, string Heading, string Body)> BuildDocumentChunks(string fullText, int chunkSize = 1800)
    {
        var result = new List<(string, string, string)>();
        if (string.IsNullOrWhiteSpace(fullText)) return result;

        // Split by [Page N] markers if present (PDF textbooks), otherwise by character slices
        var pageBlocks = System.Text.RegularExpressions.Regex.Split(fullText, @"(?=\[Page \d+\])")
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToList();

        if (pageBlocks.Count > 1)
        {
            var sb = new System.Text.StringBuilder();
            int startPage = 1, endPage = 1;
            string currentHeading = "";
            foreach (var block in pageBlocks)
            {
                var pm = System.Text.RegularExpressions.Regex.Match(block, @"^\[Page (\d+)\]");
                int pNum = pm.Success ? int.Parse(pm.Groups[1].Value) : endPage;
                if (sb.Length == 0)
                {
                    startPage = pNum;
                    currentHeading = ExtractFirstHeading(block);
                }
                endPage = pNum;
                sb.AppendLine(block.Trim());

                if (sb.Length >= chunkSize)
                {
                    var range = startPage == endPage ? $"p.{startPage}" : $"p.{startPage}-{endPage}";
                    result.Add((range, currentHeading, sb.ToString()));
                    sb.Clear();
                }
            }
            if (sb.Length > 0)
            {
                var range = startPage == endPage ? $"p.{startPage}" : $"p.{startPage}-{endPage}";
                result.Add((range, currentHeading, sb.ToString()));
            }
            return result;
        }

        for (int i = 0; i < fullText.Length; i += chunkSize)
        {
            var len = Math.Min(chunkSize, fullText.Length - i);
            var slice = fullText.Substring(i, len).Trim();
            if (!string.IsNullOrWhiteSpace(slice))
                result.Add(($"sec.{result.Count + 1}", ExtractFirstHeading(slice), slice));
        }
        return result;
    }

    private static string ExtractFirstHeading(string block)
    {
        foreach (var raw in block.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length >= 4 && line.Length <= 80 && !line.StartsWith("[Page "))
                return line;
        }
        return "";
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
                cmd.Parameters.AddWithValue("$a", SecretProtector.Protect(profile.ApiKey));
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
                ApiKey = SecretProtector.Unprotect(reader.GetString(5)),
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
        var raw = result == null || result == DBNull.Value ? null : Convert.ToString(result);
        return raw is null ? null : (SecretProtector.IsSecretKeyName(key) ? SecretProtector.Unprotect(raw) : raw);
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
            cmd.Parameters.AddWithValue("$v", SecretProtector.IsSecretKeyName(key) ? SecretProtector.Protect(value) : value);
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

    public long GetDatabaseSizeBytes()
    {
        try
        {
            long total = File.Exists(DatabasePath) ? new FileInfo(DatabasePath).Length : 0;
            var wal = DatabasePath + "-wal";
            if (File.Exists(wal)) total += new FileInfo(wal).Length;
            return total;
        }
        catch { return 0; }
    }

    public async Task<(long BeforeBytes, long AfterBytes)> CompactDatabaseAsync(CancellationToken ct = default)
    {
        var before = GetDatabaseSizeBytes();
        await _writeLock.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection();
            using var prune = conn.CreateCommand();
            prune.CommandText = "DELETE FROM ai_usage_stats WHERE timestamp_utc < $cutoff;";
            prune.Parameters.AddWithValue("$cutoff", DateTime.UtcNow.AddDays(-90).ToString("O"));
            await prune.ExecuteNonQueryAsync(ct);

            using var vac = conn.CreateCommand();
            vac.CommandText = "PRAGMA wal_checkpoint(TRUNCATE); VACUUM;";
            await vac.ExecuteNonQueryAsync(ct);
        }
        finally { _writeLock.Release(); }

        return (before, GetDatabaseSizeBytes());
    }

    public void Dispose() => _writeLock.Dispose();
}
