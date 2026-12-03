using FreeSql;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

/// <summary>
/// 关键词全文索引初始化：SQLite 建 FTS5 external-content 表与增量触发器，PostgreSQL 建 pg_trgm 扩展与 GIN 索引。
/// 与模块种子自动补种同时机执行，幂等且失败只告警（查询侧会回退 LIKE）。
/// </summary>
public sealed partial class AiKnowledgeSearchIndexInitializer(
    IFreeSql fsql,
    IOptions<AiRagOptions> ragOptions,
    ILogger<AiKnowledgeSearchIndexInitializer> logger) : IAiKnowledgeSearchIndexInitializer
{
    private static readonly string[] SqliteStatements =
    [
        """
        CREATE VIRTUAL TABLE IF NOT EXISTS ai_knowledge_chunk_fts USING fts5(
            content,
            content='ai_knowledge_chunk',
            content_rowid='id',
            tokenize='trigram'
        )
        """,
        """
        CREATE TRIGGER IF NOT EXISTS ai_knowledge_chunk_fts_ai AFTER INSERT ON ai_knowledge_chunk BEGIN
            INSERT INTO ai_knowledge_chunk_fts(rowid, content) VALUES (new.id, new.content);
        END
        """,
        """
        CREATE TRIGGER IF NOT EXISTS ai_knowledge_chunk_fts_ad AFTER DELETE ON ai_knowledge_chunk BEGIN
            INSERT INTO ai_knowledge_chunk_fts(ai_knowledge_chunk_fts, rowid, content)
            VALUES ('delete', old.id, old.content);
        END
        """,
        """
        CREATE TRIGGER IF NOT EXISTS ai_knowledge_chunk_fts_au AFTER UPDATE OF content ON ai_knowledge_chunk BEGIN
            INSERT INTO ai_knowledge_chunk_fts(ai_knowledge_chunk_fts, rowid, content)
            VALUES ('delete', old.id, old.content);
            INSERT INTO ai_knowledge_chunk_fts(rowid, content) VALUES (new.id, new.content);
        END
        """,
        "INSERT INTO ai_knowledge_chunk_fts(ai_knowledge_chunk_fts) VALUES ('rebuild')"
    ];

    private static readonly string[] PostgresStatements =
    [
        "CREATE EXTENSION IF NOT EXISTS pg_trgm",
        """
        CREATE INDEX IF NOT EXISTS idx_ai_knowledge_chunk_content_trgm
            ON ai_knowledge_chunk USING gin (content gin_trgm_ops)
        """
    ];

    public async Task<bool> EnsureAsync(CancellationToken ct = default)
    {
        var mode = AiRagOptions.NormalizeHybridSearchMode(ragOptions.Value.HybridSearchMode);
        if (mode == AiRagOptions.HybridSearchModeLike)
        {
            return true;
        }
        var dataType = fsql.Ado.DataType;
        var statements = (mode, dataType) switch
        {
            (AiRagOptions.HybridSearchModeAuto or AiRagOptions.HybridSearchModeSqliteFts, DataType.Sqlite)
                => SqliteStatements,
            (AiRagOptions.HybridSearchModeAuto or AiRagOptions.HybridSearchModePostgresTrigram, DataType.PostgreSQL)
                => PostgresStatements,
            _ => null
        };
        if (statements is null)
        {
            return true;
        }

        try
        {
            foreach (var statement in statements)
            {
                await fsql.Ado.ExecuteNonQueryAsync(statement, cancellationToken: ct);
            }
            Log.LogSearchIndexReady(logger, dataType, mode);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogSearchIndexUnavailable(logger, ex, dataType, mode);
            return false;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "关键词全文索引已就绪（数据库 {DataType}，模式 {Mode}）")]
        public static partial void LogSearchIndexReady(ILogger logger, DataType dataType, string mode);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "关键词全文索引初始化失败（数据库 {DataType}，模式 {Mode}），检索将回退 LIKE")]
        public static partial void LogSearchIndexUnavailable(ILogger logger, Exception exception,
            DataType dataType, string mode);
    }
}
