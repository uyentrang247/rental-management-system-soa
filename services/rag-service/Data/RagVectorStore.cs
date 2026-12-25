using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using RentalManagement.Services.Rag.Models;
using RentalManagement.Services.Rag.Services;

namespace RentalManagement.Services.Rag.Data;

/// <summary>
/// Vector Store + Document Store độc lập của RAG Service trên SQLite (rag.db):
/// - Lưu KnowledgeDocuments với versioning (Version, EffectiveDate, Status) & phân quyền (LandlordId, BranchId, AccessScope)
/// - Lưu KnowledgeChunks kèm EmbeddingBlob (float32[]), EmbeddingModel/Dimension (chống Embedding Drift) và ParentContent
/// - Chỉ mục FTS5 (KnowledgeChunksFts) phục vụ Sparse BM25 Search cho tiếng Việt có dấu & không dấu
/// - Lưu ChatMessages phục vụ lịch sử đa lượt, thống kê câu hỏi chưa trả lời được và phản hồi người dùng
/// </summary>
public class RagVectorStore
{
    private readonly string _connectionString;

    public RagVectorStore(string dbPath)
    {
        var dir = Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();

        InitializeSchema();
    }

    private SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL;";
        pragma.ExecuteNonQuery();
        return conn;
    }

    private void InitializeSchema()
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS KnowledgeDocuments (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                LandlordId INTEGER NOT NULL,
                BranchId INTEGER NULL,
                Title TEXT NOT NULL,
                Category TEXT NOT NULL,
                FileName TEXT NOT NULL,
                Version INTEGER NOT NULL DEFAULT 1,
                EffectiveDate TEXT NOT NULL,
                Status TEXT NOT NULL DEFAULT 'ACTIVE',
                AccessScope TEXT NOT NULL DEFAULT 'TENANT_BRANCH',
                ChunkingStrategyName TEXT NOT NULL DEFAULT 'StructureAware',
                ChunkCount INTEGER NOT NULL DEFAULT 0,
                EmbeddingModel TEXT NOT NULL DEFAULT '',
                EmbeddingDimension INTEGER NOT NULL DEFAULT 0,
                RawContent TEXT NOT NULL,
                CreatedBy TEXT NOT NULL,
                CreatedAt TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_KnowledgeDocuments_Scope
                ON KnowledgeDocuments (LandlordId, BranchId, Status, AccessScope);

            CREATE TABLE IF NOT EXISTS KnowledgeChunks (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ChunkKey TEXT NOT NULL UNIQUE,
                DocumentId INTEGER NOT NULL REFERENCES KnowledgeDocuments(Id) ON DELETE CASCADE,
                LandlordId INTEGER NOT NULL,
                BranchId INTEGER NULL,
                Category TEXT NOT NULL,
                DocumentTitle TEXT NOT NULL,
                FileName TEXT NOT NULL,
                HeadingPath TEXT NOT NULL,
                ArticleNumber TEXT NULL,
                PageNumber INTEGER NULL,
                ChunkIndex INTEGER NOT NULL,
                Content TEXT NOT NULL,
                NormalizedContent TEXT NOT NULL,
                ParentContent TEXT NOT NULL,
                TokenCount INTEGER NOT NULL,
                EmbeddingModel TEXT NOT NULL DEFAULT '',
                EmbeddingDimension INTEGER NOT NULL DEFAULT 0,
                EmbeddingBlob BLOB NULL,
                EmbeddedAt TEXT NULL,
                IsActive INTEGER NOT NULL DEFAULT 1
            );

            CREATE INDEX IF NOT EXISTS IX_KnowledgeChunks_Scope
                ON KnowledgeChunks (LandlordId, BranchId, IsActive);

            CREATE VIRTUAL TABLE IF NOT EXISTS KnowledgeChunksFts USING fts5(
                ChunkId UNINDEXED,
                HeadingPath,
                Content,
                NormalizedContent
            );

            CREATE TABLE IF NOT EXISTS ChatMessages (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                SessionId TEXT NOT NULL,
                TenantUserId INTEGER NOT NULL,
                LandlordId INTEGER NULL,
                BranchId INTEGER NULL,
                Question TEXT NOT NULL,
                RewrittenQuery TEXT NULL,
                Intent TEXT NOT NULL,
                Answer TEXT NOT NULL,
                CitedSourcesJson TEXT NOT NULL,
                TopScore REAL NOT NULL DEFAULT 0,
                IsAnswered INTEGER NOT NULL DEFAULT 1,
                Feedback INTEGER NOT NULL DEFAULT 0,
                LatencyMs INTEGER NOT NULL DEFAULT 0,
                CreatedAt TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_ChatMessages_Session
                ON ChatMessages (SessionId, TenantUserId, Id DESC);
            """;
        cmd.ExecuteNonQuery();
    }

    public int CountActiveDocuments()
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM KnowledgeDocuments WHERE Status = 'ACTIVE';";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public KnowledgeDocument SaveDocumentWithChunks(
        long landlordId,
        long? branchId,
        string title,
        string category,
        string fileName,
        string effectiveDate,
        string accessScope,
        ChunkingStrategy strategy,
        string rawContent,
        string createdBy,
        IReadOnlyList<ChunkDraft> drafts,
        IReadOnlyList<float[]?> embeddings,
        string embeddingModel)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();

        // 1. Archive previous active versions of the same (LandlordId, BranchId, Title)
        int nextVersion = 1;
        using (var verCmd = conn.CreateCommand())
        {
            verCmd.Transaction = tx;
            verCmd.CommandText = """
                SELECT COALESCE(MAX(Version), 0) FROM KnowledgeDocuments
                WHERE LandlordId = $landlordId
                  AND ((BranchId IS NULL AND $branchId IS NULL) OR BranchId = $branchId)
                  AND LOWER(Title) = LOWER($title);
                """;
            verCmd.Parameters.AddWithValue("$landlordId", landlordId);
            verCmd.Parameters.AddWithValue("$branchId", (object?)branchId ?? DBNull.Value);
            verCmd.Parameters.AddWithValue("$title", title);
            nextVersion = Convert.ToInt32(verCmd.ExecuteScalar()) + 1;
        }

        if (nextVersion > 1)
        {
            using var archDoc = conn.CreateCommand();
            archDoc.Transaction = tx;
            archDoc.CommandText = """
                UPDATE KnowledgeDocuments SET Status = 'ARCHIVED'
                WHERE LandlordId = $landlordId
                  AND ((BranchId IS NULL AND $branchId IS NULL) OR BranchId = $branchId)
                  AND LOWER(Title) = LOWER($title)
                  AND Status = 'ACTIVE';
                """;
            archDoc.Parameters.AddWithValue("$landlordId", landlordId);
            archDoc.Parameters.AddWithValue("$branchId", (object?)branchId ?? DBNull.Value);
            archDoc.Parameters.AddWithValue("$title", title);
            archDoc.ExecuteNonQuery();

            using var archChunks = conn.CreateCommand();
            archChunks.Transaction = tx;
            archChunks.CommandText = """
                UPDATE KnowledgeChunks SET IsActive = 0
                WHERE DocumentId IN (
                    SELECT Id FROM KnowledgeDocuments
                    WHERE LandlordId = $landlordId
                      AND ((BranchId IS NULL AND $branchId IS NULL) OR BranchId = $branchId)
                      AND LOWER(Title) = LOWER($title)
                      AND Status = 'ARCHIVED'
                );
                """;
            archChunks.Parameters.AddWithValue("$landlordId", landlordId);
            archChunks.Parameters.AddWithValue("$branchId", (object?)branchId ?? DBNull.Value);
            archChunks.Parameters.AddWithValue("$title", title);
            archChunks.ExecuteNonQuery();

            using var delFts = conn.CreateCommand();
            delFts.Transaction = tx;
            delFts.CommandText = """
                DELETE FROM KnowledgeChunksFts
                WHERE ChunkId IN (SELECT Id FROM KnowledgeChunks WHERE IsActive = 0);
                """;
            delFts.ExecuteNonQuery();
        }

        var firstEmb = embeddings.FirstOrDefault(e => e is { Length: > 0 });
        int dim = firstEmb?.Length ?? 0;
        var now = DateTime.UtcNow;
        var nowStr = now.ToString("O", CultureInfo.InvariantCulture);

        long docId;
        using (var insDoc = conn.CreateCommand())
        {
            insDoc.Transaction = tx;
            insDoc.CommandText = """
                INSERT INTO KnowledgeDocuments
                (LandlordId, BranchId, Title, Category, FileName, Version, EffectiveDate, Status, AccessScope,
                 ChunkingStrategyName, ChunkCount, EmbeddingModel, EmbeddingDimension, RawContent, CreatedBy, CreatedAt)
                VALUES
                ($landlordId, $branchId, $title, $category, $fileName, $version, $effectiveDate, 'ACTIVE', $accessScope,
                 $strategy, $chunkCount, $embModel, $embDim, $rawContent, $createdBy, $createdAt);
                SELECT last_insert_rowid();
                """;
            insDoc.Parameters.AddWithValue("$landlordId", landlordId);
            insDoc.Parameters.AddWithValue("$branchId", (object?)branchId ?? DBNull.Value);
            insDoc.Parameters.AddWithValue("$title", title);
            insDoc.Parameters.AddWithValue("$category", category);
            insDoc.Parameters.AddWithValue("$fileName", fileName);
            insDoc.Parameters.AddWithValue("$version", nextVersion);
            insDoc.Parameters.AddWithValue("$effectiveDate", effectiveDate);
            insDoc.Parameters.AddWithValue("$accessScope", accessScope);
            insDoc.Parameters.AddWithValue("$strategy", strategy.ToString());
            insDoc.Parameters.AddWithValue("$chunkCount", drafts.Count);
            insDoc.Parameters.AddWithValue("$embModel", dim > 0 ? embeddingModel : "");
            insDoc.Parameters.AddWithValue("$embDim", dim);
            insDoc.Parameters.AddWithValue("$rawContent", rawContent);
            insDoc.Parameters.AddWithValue("$createdBy", createdBy);
            insDoc.Parameters.AddWithValue("$createdAt", nowStr);
            docId = Convert.ToInt64(insDoc.ExecuteScalar());
        }

        for (int i = 0; i < drafts.Count; i++)
        {
            var draft = drafts[i];
            var emb = i < embeddings.Count ? embeddings[i] : null;
            var chunkKey = $"doc{docId}_v{nextVersion}_c{i + 1:D3}";
            var normalized = TextChunker.NormalizeVietnamese($"{draft.HeadingPath} {draft.Content}");

            long chunkId;
            using (var insChunk = conn.CreateCommand())
            {
                insChunk.Transaction = tx;
                insChunk.CommandText = """
                    INSERT INTO KnowledgeChunks
                    (ChunkKey, DocumentId, LandlordId, BranchId, Category, DocumentTitle, FileName,
                     HeadingPath, ArticleNumber, PageNumber, ChunkIndex, Content, NormalizedContent,
                     ParentContent, TokenCount, EmbeddingModel, EmbeddingDimension, EmbeddingBlob, EmbeddedAt, IsActive)
                    VALUES
                    ($chunkKey, $docId, $landlordId, $branchId, $category, $docTitle, $fileName,
                     $headingPath, $articleNumber, $pageNumber, $chunkIndex, $content, $normalizedContent,
                     $parentContent, $tokenCount, $embModel, $embDim, $embBlob, $embeddedAt, 1);
                    SELECT last_insert_rowid();
                    """;
                insChunk.Parameters.AddWithValue("$chunkKey", chunkKey);
                insChunk.Parameters.AddWithValue("$docId", docId);
                insChunk.Parameters.AddWithValue("$landlordId", landlordId);
                insChunk.Parameters.AddWithValue("$branchId", (object?)branchId ?? DBNull.Value);
                insChunk.Parameters.AddWithValue("$category", category);
                insChunk.Parameters.AddWithValue("$docTitle", title);
                insChunk.Parameters.AddWithValue("$fileName", fileName);
                insChunk.Parameters.AddWithValue("$headingPath", draft.HeadingPath);
                insChunk.Parameters.AddWithValue("$articleNumber", (object?)draft.ArticleNumber ?? DBNull.Value);
                insChunk.Parameters.AddWithValue("$pageNumber", (object?)draft.PageNumber ?? DBNull.Value);
                insChunk.Parameters.AddWithValue("$chunkIndex", draft.ChunkIndex);
                insChunk.Parameters.AddWithValue("$content", draft.Content);
                insChunk.Parameters.AddWithValue("$normalizedContent", normalized);
                insChunk.Parameters.AddWithValue("$parentContent", draft.ParentContent);
                insChunk.Parameters.AddWithValue("$tokenCount", draft.TokenCount);
                insChunk.Parameters.AddWithValue("$embModel", emb is { Length: > 0 } ? embeddingModel : "");
                insChunk.Parameters.AddWithValue("$embDim", emb?.Length ?? 0);
                insChunk.Parameters.AddWithValue("$embBlob", emb is { Length: > 0 } ? ToBytes(emb) : DBNull.Value);
                insChunk.Parameters.AddWithValue("$embeddedAt", emb is { Length: > 0 } ? nowStr : DBNull.Value);
                chunkId = Convert.ToInt64(insChunk.ExecuteScalar());
            }

            using var insFts = conn.CreateCommand();
            insFts.Transaction = tx;
            insFts.CommandText = """
                INSERT INTO KnowledgeChunksFts (ChunkId, HeadingPath, Content, NormalizedContent)
                VALUES ($chunkId, $headingPath, $content, $normalizedContent);
                """;
            insFts.Parameters.AddWithValue("$chunkId", chunkId);
            insFts.Parameters.AddWithValue("$headingPath", draft.HeadingPath);
            insFts.Parameters.AddWithValue("$content", draft.Content);
            insFts.Parameters.AddWithValue("$normalizedContent", normalized);
            insFts.ExecuteNonQuery();
        }

        tx.Commit();

        return new KnowledgeDocument(
            docId, landlordId, branchId, title, category, fileName, nextVersion,
            effectiveDate, "ACTIVE", accessScope, strategy.ToString(), drafts.Count,
            dim > 0 ? embeddingModel : "", dim, createdBy, now);
    }

    public List<KnowledgeDocument> GetDocuments(long? landlordIdFilter, bool includeArchived = false)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        var where = new List<string>();
        if (!includeArchived) where.Add("Status = 'ACTIVE'");
        if (landlordIdFilter.HasValue)
        {
            where.Add("(LandlordId = $landlordId OR AccessScope = 'SYSTEM_PUBLIC')");
            cmd.Parameters.AddWithValue("$landlordId", landlordIdFilter.Value);
        }

        var whereSql = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "";
        cmd.CommandText = $"""
            SELECT Id, LandlordId, BranchId, Title, Category, FileName, Version, EffectiveDate,
                   Status, AccessScope, ChunkingStrategyName, ChunkCount, EmbeddingModel,
                   EmbeddingDimension, CreatedBy, CreatedAt
            FROM KnowledgeDocuments
            {whereSql}
            ORDER BY Status ASC, CreatedAt DESC;
            """;

        var list = new List<KnowledgeDocument>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new KnowledgeDocument(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.IsDBNull(2) ? null : reader.GetInt64(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetInt32(6),
                reader.GetString(7),
                reader.GetString(8),
                reader.GetString(9),
                reader.GetString(10),
                reader.GetInt32(11),
                reader.GetString(12),
                reader.GetInt32(13),
                reader.GetString(14),
                DateTime.Parse(reader.GetString(15), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)));
        }

        return list;
    }

    public bool HasDocumentContent(long documentId, string content)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT RawContent = $content FROM KnowledgeDocuments WHERE Id = $id AND Status = 'ACTIVE'";
        cmd.Parameters.AddWithValue("$id", documentId);
        cmd.Parameters.AddWithValue("$content", content);
        return Convert.ToInt32(cmd.ExecuteScalar() ?? 0) == 1;
    }

    public bool DeleteDocument(long documentId, long? ownerLandlordId)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();

        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText = "SELECT LandlordId, AccessScope FROM KnowledgeDocuments WHERE Id = $id;";
            check.Parameters.AddWithValue("$id", documentId);
            using var reader = check.ExecuteReader();
            if (!reader.Read())
                return false;

            var docLandlordId = reader.GetInt64(0);
            var scope = reader.GetString(1);
            if (ownerLandlordId.HasValue && (docLandlordId != ownerLandlordId.Value || scope == "SYSTEM_PUBLIC"))
                return false;
        }

        using (var delFts = conn.CreateCommand())
        {
            delFts.Transaction = tx;
            delFts.CommandText = """
                DELETE FROM KnowledgeChunksFts
                WHERE ChunkId IN (SELECT Id FROM KnowledgeChunks WHERE DocumentId = $id);
                """;
            delFts.Parameters.AddWithValue("$id", documentId);
            delFts.ExecuteNonQuery();
        }

        using (var delDoc = conn.CreateCommand())
        {
            delDoc.Transaction = tx;
            delDoc.CommandText = "DELETE FROM KnowledgeDocuments WHERE Id = $id;";
            delDoc.Parameters.AddWithValue("$id", documentId);
            delDoc.ExecuteNonQuery();
        }

        tx.Commit();
        return true;
    }

    /// <summary>
    /// Lấy toàn bộ chunk đang ACTIVE trên mọi khu trọ/chủ trọ và tài liệu công khai
    /// dành riêng cho Chatbot tư vấn đa nguồn của Khách vãng lai (Guest).
    /// </summary>
    public List<KnowledgeChunk> GetAllActiveChunks()
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT c.Id, c.ChunkKey, c.DocumentId, c.LandlordId, c.BranchId, c.Category,
                   c.DocumentTitle, c.FileName, c.HeadingPath, c.ArticleNumber, c.PageNumber,
                   c.ChunkIndex, c.Content, c.NormalizedContent, c.ParentContent, c.TokenCount,
                   c.EmbeddingModel, c.EmbeddingDimension, c.EmbeddingBlob, c.IsActive
            FROM KnowledgeChunks c
            INNER JOIN KnowledgeDocuments d ON d.Id = c.DocumentId
            WHERE c.IsActive = 1 AND d.Status = 'ACTIVE';
            """;

        var list = new List<KnowledgeChunk>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            float[]? embedding = null;
            if (!reader.IsDBNull(18))
            {
                var bytes = (byte[])reader[18];
                embedding = FromBytes(bytes);
            }

            list.Add(new KnowledgeChunk(
                Id: reader.GetInt64(0),
                ChunkKey: reader.GetString(1),
                DocumentId: reader.GetInt64(2),
                LandlordId: reader.GetInt64(3),
                BranchId: reader.IsDBNull(4) ? null : reader.GetInt64(4),
                Category: reader.GetString(5),
                DocumentTitle: reader.GetString(6),
                FileName: reader.GetString(7),
                HeadingPath: reader.GetString(8),
                ArticleNumber: reader.IsDBNull(9) ? null : reader.GetString(9),
                PageNumber: reader.IsDBNull(10) ? null : reader.GetInt32(10),
                ChunkIndex: reader.GetInt32(11),
                Content: reader.GetString(12),
                NormalizedContent: reader.GetString(13),
                ParentContent: reader.GetString(14),
                TokenCount: reader.GetInt32(15),
                EmbeddingModel: reader.IsDBNull(16) ? string.Empty : reader.GetString(16),
                EmbeddingDimension: reader.GetInt32(17),
                Embedding: embedding,
                IsActive: reader.GetInt32(19) == 1));
        }

        return list;
    }

    /// <summary>
    /// Lấy các chunk được phép truy cập theo Metadata Pre-Filtering (RBAC ngay ở tầng Retrieval!).
    /// </summary>
    public List<KnowledgeChunk> GetAccessibleChunks(long? landlordId, long? branchId)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        if (landlordId.HasValue)
        {
            bool hasBranchOverride = false;
            if (branchId.HasValue)
            {
                using var checkCmd = conn.CreateCommand();
                checkCmd.CommandText = """
                    SELECT 1 FROM KnowledgeDocuments
                    WHERE Status = 'ACTIVE' AND LandlordId = $landlordId AND BranchId = $branchId
                    LIMIT 1;
                    """;
                checkCmd.Parameters.AddWithValue("$landlordId", landlordId.Value);
                checkCmd.Parameters.AddWithValue("$branchId", branchId.Value);
                hasBranchOverride = checkCmd.ExecuteScalar() is not null;
            }

            // Nếu chi nhánh đã có tài liệu nội quy riêng -> ưu tiên ghi đè riêng chi nhánh đó (tránh lẫn giá/giờ với bản chung toàn chuỗi).
            // Nếu chi nhánh mới chưa có tài liệu riêng (VD các chi nhánh từ tools/DemoData) -> tự động kế thừa bản toàn chuỗi (BranchId IS NULL).
            var landlordClause = hasBranchOverride
                ? "(c.LandlordId = $landlordId AND c.BranchId = $branchId)"
                : "(c.LandlordId = $landlordId AND c.BranchId IS NULL)";

            cmd.CommandText = $"""
                SELECT c.Id, c.ChunkKey, c.DocumentId, c.LandlordId, c.BranchId, c.Category,
                       c.DocumentTitle, c.FileName, c.HeadingPath, c.ArticleNumber, c.PageNumber,
                       c.ChunkIndex, c.Content, c.NormalizedContent, c.ParentContent, c.TokenCount,
                       c.EmbeddingModel, c.EmbeddingDimension, c.EmbeddingBlob, c.IsActive
                FROM KnowledgeChunks c
                INNER JOIN KnowledgeDocuments d ON d.Id = c.DocumentId
                WHERE c.IsActive = 1 AND d.Status = 'ACTIVE'
                  AND (
                      d.AccessScope = 'SYSTEM_PUBLIC'
                      OR {landlordClause}
                  );
                """;
            cmd.Parameters.AddWithValue("$landlordId", landlordId.Value);
            if (hasBranchOverride)
                cmd.Parameters.AddWithValue("$branchId", branchId!.Value);
        }
        else
        {
            cmd.CommandText = """
                SELECT c.Id, c.ChunkKey, c.DocumentId, c.LandlordId, c.BranchId, c.Category,
                       c.DocumentTitle, c.FileName, c.HeadingPath, c.ArticleNumber, c.PageNumber,
                       c.ChunkIndex, c.Content, c.NormalizedContent, c.ParentContent, c.TokenCount,
                       c.EmbeddingModel, c.EmbeddingDimension, c.EmbeddingBlob, c.IsActive
                FROM KnowledgeChunks c
                INNER JOIN KnowledgeDocuments d ON d.Id = c.DocumentId
                WHERE c.IsActive = 1 AND d.Status = 'ACTIVE'
                  AND d.AccessScope = 'SYSTEM_PUBLIC';
                """;
        }

        var list = new List<KnowledgeChunk>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            float[]? embedding = null;
            if (!reader.IsDBNull(18))
            {
                var bytes = (byte[])reader[18];
                embedding = FromBytes(bytes);
            }

            list.Add(new KnowledgeChunk(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetInt64(2),
                reader.GetInt64(3),
                reader.IsDBNull(4) ? null : reader.GetInt64(4),
                reader.GetString(5),
                reader.GetString(6),
                reader.GetString(7),
                reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                reader.IsDBNull(10) ? null : reader.GetInt32(10),
                reader.GetInt32(11),
                reader.GetString(12),
                reader.GetString(13),
                reader.GetString(14),
                reader.GetInt32(15),
                reader.GetString(16),
                reader.GetInt32(17),
                embedding,
                reader.GetInt32(19) == 1));
        }

        return list;
    }

    /// <summary>
    /// Tìm kiếm Sparse BM25 trực tiếp trên SQLite FTS5, trả về map ChunkId -> BM25 positive score.
    /// </summary>
    public Dictionary<long, double> SearchBm25(string normalizedQuery, HashSet<long> allowedChunkIds, int limit = 30)
    {
        var scores = new Dictionary<long, double>();
        if (string.IsNullOrWhiteSpace(normalizedQuery) || allowedChunkIds.Count == 0)
            return scores;

        var terms = normalizedQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Distinct()
            .Where(t => t.Length >= 2)
            .Take(16)
            .ToArray();

        if (terms.Length == 0)
            return scores;

        var ftsQuery = string.Join(" OR ", terms.Select(t => $"\"{t}\""));

        try
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT ChunkId, -bm25(KnowledgeChunksFts, 2.0, 1.0, 1.5) AS Score
                FROM KnowledgeChunksFts
                WHERE KnowledgeChunksFts MATCH $query
                ORDER BY Score DESC
                LIMIT $limit;
                """;
            cmd.Parameters.AddWithValue("$query", ftsQuery);
            cmd.Parameters.AddWithValue("$limit", Math.Max(limit * 3, 50));

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var id = reader.GetInt64(0);
                if (!allowedChunkIds.Contains(id))
                    continue;

                var score = Math.Max(0.01, reader.GetDouble(1));
                scores[id] = score;
                if (scores.Count >= limit)
                    break;
            }
        }
        catch (SqliteException)
        {
            // Malformed FTS query fallback handled in retriever
        }

        return scores;
    }

    public long SaveChatMessage(
        string sessionId,
        long tenantUserId,
        long? landlordId,
        long? branchId,
        string question,
        string? rewrittenQuery,
        string intent,
        string answer,
        SourceCitation[] sources,
        double topScore,
        bool isAnswered,
        long latencyMs)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ChatMessages
            (SessionId, TenantUserId, LandlordId, BranchId, Question, RewrittenQuery, Intent,
             Answer, CitedSourcesJson, TopScore, IsAnswered, Feedback, LatencyMs, CreatedAt)
            VALUES
            ($sessionId, $tenantUserId, $landlordId, $branchId, $question, $rewritten, $intent,
             $answer, $sources, $topScore, $isAnswered, 0, $latencyMs, $createdAt);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$sessionId", sessionId);
        cmd.Parameters.AddWithValue("$tenantUserId", tenantUserId);
        cmd.Parameters.AddWithValue("$landlordId", (object?)landlordId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$branchId", (object?)branchId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$question", question);
        cmd.Parameters.AddWithValue("$rewritten", (object?)rewrittenQuery ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$intent", intent);
        cmd.Parameters.AddWithValue("$answer", answer);
        cmd.Parameters.AddWithValue("$sources", JsonSerializer.Serialize(sources));
        cmd.Parameters.AddWithValue("$topScore", topScore);
        cmd.Parameters.AddWithValue("$isAnswered", isAnswered ? 1 : 0);
        cmd.Parameters.AddWithValue("$latencyMs", latencyMs);
        cmd.Parameters.AddWithValue("$createdAt", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    public List<(string Question, string Answer)> GetRecentSessionHistory(string sessionId, long tenantUserId, int maxTurns = 3)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Question, Answer
            FROM ChatMessages
            WHERE SessionId = $sessionId AND TenantUserId = $tenantUserId
            ORDER BY Id DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$sessionId", sessionId);
        cmd.Parameters.AddWithValue("$tenantUserId", tenantUserId);
        cmd.Parameters.AddWithValue("$limit", maxTurns);

        var list = new List<(string, string)>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            list.Add((reader.GetString(0), reader.GetString(1)));

        list.Reverse();
        return list;
    }

    public List<ChatHistoryItem> GetSessionMessages(string? sessionId, long tenantUserId, int limit = 20)
    {
        using var conn = OpenConnection();
        var effectiveSession = sessionId;
        if (string.IsNullOrWhiteSpace(effectiveSession))
        {
            using var latestCmd = conn.CreateCommand();
            latestCmd.CommandText = """
                SELECT SessionId FROM ChatMessages
                WHERE TenantUserId = $tenantUserId
                ORDER BY Id DESC
                LIMIT 1;
                """;
            latestCmd.Parameters.AddWithValue("$tenantUserId", tenantUserId);
            effectiveSession = latestCmd.ExecuteScalar() as string;
            if (string.IsNullOrWhiteSpace(effectiveSession))
                return [];
        }

        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, SessionId, Question, Answer, CitedSourcesJson, Feedback, CreatedAt
            FROM ChatMessages
            WHERE SessionId = $sessionId AND TenantUserId = $tenantUserId
            ORDER BY Id DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$sessionId", effectiveSession);
        cmd.Parameters.AddWithValue("$tenantUserId", tenantUserId);
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 50));

        var list = new List<ChatHistoryItem>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var citationsJson = reader.IsDBNull(4) ? "[]" : reader.GetString(4);
            SourceCitation[] sources;
            try
            {
                sources = JsonSerializer.Deserialize<SourceCitation[]>(citationsJson) ?? [];
            }
            catch
            {
                sources = [];
            }

            list.Add(new ChatHistoryItem(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                sources,
                reader.GetInt32(5),
                DateTime.Parse(reader.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)));
        }

        list.Reverse();
        return list;
    }

    public bool UpdateFeedback(long messageId, long tenantUserId, int rating)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE ChatMessages SET Feedback = $rating
            WHERE Id = $id AND TenantUserId = $tenantUserId;
            """;
        cmd.Parameters.AddWithValue("$rating", Math.Clamp(rating, -1, 1));
        cmd.Parameters.AddWithValue("$id", messageId);
        cmd.Parameters.AddWithValue("$tenantUserId", tenantUserId);
        return cmd.ExecuteNonQuery() > 0;
    }

    public List<UnansweredQuestionItem> GetUnansweredQuestions(long? landlordIdFilter, int limit = 30)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        var scopeSql = landlordIdFilter.HasValue
            ? "AND LandlordId = $landlordId"
            : "";
        if (landlordIdFilter.HasValue)
            cmd.Parameters.AddWithValue("$landlordId", landlordIdFilter.Value);

        cmd.CommandText = $"""
            SELECT Id, Question, RewrittenQuery, Intent, TopScore, Feedback, CreatedAt
            FROM ChatMessages
            WHERE (IsAnswered = 0 OR Feedback = -1)
              AND Intent NOT IN ('CHITCHAT', 'BLOCKED_INJECTION')
              {scopeSql}
            ORDER BY Id DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);

        var list = new List<UnansweredQuestionItem>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new UnansweredQuestionItem(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetString(3),
                reader.GetDouble(4),
                reader.GetInt32(5),
                DateTime.Parse(reader.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)));
        }
        return list;
    }

    // Health probes must not create files, change journal mode or wait on long write locks.
    public (int ActiveDocuments, int ActiveChunks, int EmbeddedChunks) GetReadinessStats(string model)
    {
        // A pooled read-only connection in SQLite shared cache can make subsequent
        // chat-history writes fail with SQLITE_READONLY. Keep health probes isolated.
        var settings = new SqliteConnectionStringBuilder(_connectionString)
        {
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            DefaultTimeout = 1
        };
        using var connection = new SqliteConnection(settings.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandTimeout = 1;
        command.CommandText = """
            SELECT (SELECT COUNT(*) FROM KnowledgeDocuments WHERE Status = 'ACTIVE'),
                COUNT(*), COALESCE(SUM(CASE WHEN c.EmbeddingModel = $model AND c.EmbeddingDimension > 0
                    AND length(c.EmbeddingBlob) = c.EmbeddingDimension * 4 THEN 1 ELSE 0 END), 0)
            FROM KnowledgeChunks c JOIN KnowledgeDocuments d ON d.Id = c.DocumentId
            WHERE c.IsActive = 1 AND d.Status = 'ACTIVE';
            """;
        command.Parameters.AddWithValue("$model", model);
        using var reader = command.ExecuteReader();
        reader.Read();
        return (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2));
    }

    public List<(long Id, string Content)> GetChunksNeedingEmbedding(string model, int limit)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT c.Id, c.Content FROM KnowledgeChunks c
            JOIN KnowledgeDocuments d ON d.Id = c.DocumentId
            WHERE c.IsActive = 1 AND d.Status = 'ACTIVE'
              AND NOT (c.EmbeddingModel = $model AND c.EmbeddingDimension > 0
                       AND length(c.EmbeddingBlob) = c.EmbeddingDimension * 4)
            ORDER BY c.Id LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$model", model);
        cmd.Parameters.AddWithValue("$limit", limit);
        using var reader = cmd.ExecuteReader();
        var chunks = new List<(long, string)>();
        while (reader.Read()) chunks.Add((reader.GetInt64(0), reader.GetString(1)));
        return chunks;
    }

    public void UpdateChunkEmbedding(long chunkId, string model, float[] vector)
    {
        if (vector.Length == 0) throw new ArgumentException("Embedding cannot be empty.", nameof(vector));
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE KnowledgeChunks SET EmbeddingModel = $model, EmbeddingDimension = $dimension,
                EmbeddingBlob = $blob, EmbeddedAt = $at
            WHERE Id = $id AND IsActive = 1
              AND EXISTS (SELECT 1 FROM KnowledgeDocuments d
                          WHERE d.Id = KnowledgeChunks.DocumentId AND d.Status = 'ACTIVE');
            """;
        cmd.Parameters.AddWithValue("$model", model);
        cmd.Parameters.AddWithValue("$dimension", vector.Length);
        cmd.Parameters.AddWithValue("$blob", ToBytes(vector));
        cmd.Parameters.AddWithValue("$at", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$id", chunkId);
        cmd.ExecuteNonQuery();
    }

    public RagStatsSummary GetStats(long? landlordIdFilter, string configuredEmbeddingModel)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.Parameters.AddWithValue("$embeddingModel", configuredEmbeddingModel);
        var docScope = landlordIdFilter.HasValue ? "AND (LandlordId = $landlordId OR AccessScope = 'SYSTEM_PUBLIC')" : "";
        var msgScope = landlordIdFilter.HasValue ? "AND LandlordId = $landlordId" : "";
        if (landlordIdFilter.HasValue)
            cmd.Parameters.AddWithValue("$landlordId", landlordIdFilter.Value);

        cmd.CommandText = $"""
            SELECT
                (SELECT COUNT(*) FROM KnowledgeDocuments WHERE Status = 'ACTIVE' {docScope}),
                (SELECT COUNT(*) FROM KnowledgeChunks c INNER JOIN KnowledgeDocuments d ON d.Id = c.DocumentId WHERE c.IsActive = 1 AND d.Status = 'ACTIVE' {docScope.Replace("LandlordId", "c.LandlordId").Replace("AccessScope", "d.AccessScope")}),
                (SELECT COUNT(*) FROM KnowledgeChunks c INNER JOIN KnowledgeDocuments d ON d.Id = c.DocumentId WHERE c.IsActive = 1 AND d.Status = 'ACTIVE' AND c.EmbeddingDimension > 0 AND c.EmbeddingModel = $embeddingModel AND length(c.EmbeddingBlob) = c.EmbeddingDimension * 4 {docScope.Replace("LandlordId", "c.LandlordId").Replace("AccessScope", "d.AccessScope")}),
                (SELECT COUNT(*) FROM ChatMessages WHERE 1=1 {msgScope}),
                (SELECT COUNT(*) FROM ChatMessages WHERE (IsAnswered = 0 OR Feedback = -1) AND Intent NOT IN ('CHITCHAT', 'BLOCKED_INJECTION') {msgScope});
            """;

        using var reader = cmd.ExecuteReader();
        reader.Read();
        return new RagStatsSummary(
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.GetInt32(2),
            configuredEmbeddingModel,
            reader.GetInt32(3),
            reader.GetInt32(4));
    }

    private static byte[] ToBytes(float[] vector)
    {
        var bytes = new byte[vector.Length * sizeof(float)];
        Buffer.BlockCopy(vector, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private static float[] FromBytes(byte[] bytes)
    {
        var vector = new float[bytes.Length / sizeof(float)];
        Buffer.BlockCopy(bytes, 0, vector, 0, bytes.Length);
        return vector;
    }
}
