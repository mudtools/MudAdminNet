using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.SharedKernel.Options;

using Npgsql;
using NpgsqlTypes;

namespace MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;

/// <summary>基于 PostgreSQL pgvector 扩展的外部向量存储适配器。</summary>
public sealed partial class PgVectorVectorStore(
    IOptions<AiVectorStoreOptions> options,
    IOptions<AiRagOptions> ragOptions,
    ILogger<PgVectorVectorStore> logger) : IVectorStore, IVectorIndexInspector
{
    private const int UpsertBatchSize = 256;

    // pgvector 不支持在 > 2000 维的列上建 HNSW 索引（3072 维大模型跳过，回落精确扫描）。
    private const int IterativeScanUnknown = -1;
    private const int IterativeScanUnsupported = 0;
    private const int IterativeScanSupported = 1;

    private int _iterativeScanSupport = IterativeScanUnknown;

    public string Provider => AiVectorStoreOptions.PgVector;

    public async Task EnsureCollectionAsync(AiVectorCollectionSpec collection, CancellationToken ct = default)
    {
        EnsureConfigured();
        var statements = Sql.BuildEnsureCollection(collection,
            ragOptions.Value.PgVectorEnableHnsw, ragOptions.Value.PgVectorHnswDimensionLimit);
        await ExecuteStatementsAsync(statements, "初始化 PgVector 集合失败", ct);
        // 维度超限是静默性能退化：建集合时即告警，治理端据 ops/status 定位（不阻断写入）。
        if (ragOptions.Value.PgVectorEnableHnsw
            && collection.Dimension > ragOptions.Value.PgVectorHnswDimensionLimit)
        {
            Log.HnswSkippedByDimension(logger, collection.Name, collection.Dimension,
                ragOptions.Value.PgVectorHnswDimensionLimit);
        }
    }

    /// <inheritdoc />
    public async Task<AiVectorIndexInfo> DescribeAsync(string collection, int dimension,
        CancellationToken ct = default)
    {
        EnsureConfigured();
        var table = Sql.QuoteCollection(collection, dimension).Trim('"');
        var hasHnsw = await PgVectorConnectionExecutor.ExecuteAsync("读取 PgVector 索引信息失败",
            options.Value.PgVectorConnectionString, async connection =>
        {
            await using var command = new NpgsqlCommand(
                "SELECT indexdef FROM pg_indexes WHERE tablename = @table", connection);
            command.Parameters.Add(new NpgsqlParameter("@table", NpgsqlDbType.Text) { Value = table });
            var found = false;
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                if ((reader.GetString(0)?.Contains("USING hnsw", StringComparison.OrdinalIgnoreCase) ?? false))
                {
                    found = true;
                    break;
                }
            }
            return found;
        }, ct);

        if (hasHnsw)
        {
            return new AiVectorIndexInfo(collection, dimension, "hnsw", null);
        }

        var reason = !ragOptions.Value.PgVectorEnableHnsw
            ? $"配置未启用 HNSW（Ai:Rag:PgVectorEnableHnsw=false），当前为精确扫描"
            : dimension > ragOptions.Value.PgVectorHnswDimensionLimit
                ? $"向量维度 {dimension} 超过 HNSW 上限 {ragOptions.Value.PgVectorHnswDimensionLimit}，" +
                  "pgvector 拒绝在更宽的列上建索引，已回落精确扫描"
                : "未找到 HNSW 索引（集合为空或索引尚未创建）";
        return new AiVectorIndexInfo(collection, dimension, "exact", reason);
    }

    public async Task UpsertAsync(string collection, IReadOnlyList<AiVectorRecord> records,
        CancellationToken ct = default)
    {
        EnsureConfigured();
        if (records is null)
        {
            throw new InvalidOperationException("PgVector 向量记录不能为空");
        }
        if (records.Count == 0)
        {
            Sql.QuoteCollection(collection, 1);
            return;
        }

        // 先完成全部编码与校验，再打开连接；写入批次放在同一事务中避免部分成功。
        var statements = records.Chunk(UpsertBatchSize)
            .Select(batch => Sql.BuildUpsert(collection, batch))
            .ToArray();
        await ExecuteStatementsAsync(statements, "写入 PgVector 向量失败", ct);
    }

    public async Task DeleteAsync(string collection, IReadOnlyList<string> ids,
        CancellationToken ct = default)
    {
        EnsureConfigured();
        if (ids is null)
        {
            throw new InvalidOperationException("PgVector 待删除向量标识不能为空");
        }
        Sql.QuoteCollection(collection, 1);
        if (ids.Count == 0)
        {
            return;
        }

        var statement = Sql.BuildDeleteByIds(collection, ids);
        await PgVectorConnectionExecutor.ExecuteAsync("删除 PgVector 向量失败",
            options.Value.PgVectorConnectionString, async connection =>
        {
            await using var command = CreateCommand(connection, statement);
            await command.ExecuteNonQueryAsync(ct);
            return true;
        }, ct);
    }

    public async Task DeleteByFilterAsync(string collection, AiVectorFilter filter,
        CancellationToken ct = default)
    {
        EnsureConfigured();
        var statement = Sql.BuildDeleteByFilter(collection, filter);
        await PgVectorConnectionExecutor.ExecuteAsync("按归属删除 PgVector 向量失败",
            options.Value.PgVectorConnectionString, async connection =>
        {
            await using var command = CreateCommand(connection, statement);
            await command.ExecuteNonQueryAsync(ct);
            return true;
        }, ct);
    }

    public async Task<IReadOnlyList<AiVectorMatch>> SearchAsync(string collection,
        ReadOnlyMemory<float> query, int topK, AiVectorFilter filter, CancellationToken ct = default)
    {
        EnsureConfigured();
        var statement = Sql.BuildSearch(collection, query, topK, filter, options.Value.MaxSearchResults);
        return await PgVectorConnectionExecutor.ExecuteAsync("检索 PgVector 向量失败",
            options.Value.PgVectorConnectionString, async connection =>
        {
            // 有 HNSW 索引且 pgvector ≥ 0.8 时开启 iterative_scan，避免过滤后候选被截断返回空；
            // SET 为会话级 GUC，连接池复用物理连接，故必须在同一连接内 RESET，防止污染其他请求。
            var applied = await TryApplyIterativeScanAsync(connection, query.Length, ct);
            try
            {
                await using var command = CreateCommand(connection, statement);
                await using var reader = await command.ExecuteReaderAsync(ct);
                var matches = new List<AiVectorMatch>();
                while (await reader.ReadAsync(ct))
                {
                    var id = reader.GetString(0);
                    if (string.IsNullOrWhiteSpace(id))
                    {
                        throw new InvalidOperationException("PgVector 向量缺少来源标识");
                    }
                    matches.Add(new AiVectorMatch(
                        id,
                        reader.GetInt64(1),
                        reader.GetInt64(2),
                        reader.GetInt64(3),
                        reader.GetDouble(4)));
                }
                return matches;
            }
            finally
            {
                if (applied)
                {
                    await ResetIterativeScanAsync(connection, ct);
                }
            }
        }, ct);
    }

    public async Task<bool> IsHealthyAsync(CancellationToken ct = default)
    {
        EnsureConfigured();
        return await PgVectorConnectionExecutor.ExecuteAsync("PgVector 健康检查失败",
            options.Value.PgVectorConnectionString, async connection =>
        {
            await using var command = new NpgsqlCommand("SELECT 1", connection);
            var result = await command.ExecuteScalarAsync(ct);
            if (result is not 1)
            {
                throw new InvalidOperationException("PgVector 健康检查返回异常");
            }
            return true;
        }, ct);
    }

    private void EnsureConfigured()
    {
        if (!string.Equals(options.Value.Provider, Provider, StringComparison.OrdinalIgnoreCase)
            || options.Value.GetValidationError() is not null)
        {
            throw new InvalidOperationException("PgVector 尚未正确装配或与部署配置不一致");
        }
    }

    /// <summary>
    /// 对当前连接开启 <c>hnsw.iterative_scan = relaxed_order</c>；返回是否成功设置（供 finally 复位）。
    /// 无 HNSW 索引（维度超限或未启用）或 pgvector &lt; 0.8 时返回 false。
    /// </summary>
    private async Task<bool> TryApplyIterativeScanAsync(NpgsqlConnection connection, int dimension,
        CancellationToken ct)
    {
        if (!ragOptions.Value.PgVectorEnableHnsw
            || dimension > ragOptions.Value.PgVectorHnswDimensionLimit)
        {
            return false;
        }
        if (!await SupportsIterativeScanAsync(connection, ct))
        {
            return false;
        }
        await using var command = new NpgsqlCommand("SET hnsw.iterative_scan = relaxed_order", connection);
        await command.ExecuteNonQueryAsync(ct);
        return true;
    }

    private static async Task ResetIterativeScanAsync(NpgsqlConnection connection, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("RESET hnsw.iterative_scan", connection);
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task<bool> SupportsIterativeScanAsync(NpgsqlConnection connection, CancellationToken ct)
    {
        var cached = Volatile.Read(ref _iterativeScanSupport);
        if (cached != IterativeScanUnknown)
        {
            return cached == IterativeScanSupported;
        }

        string? version = null;
        try
        {
            await using var command = new NpgsqlCommand(
                "SELECT extversion FROM pg_extension WHERE extname = 'vector'", connection);
            version = await command.ExecuteScalarAsync(ct) as string;
        }
        catch
        {
            // 扩展不存在或不可读：视为不支持，走精确扫描（不会执行 SET，避免报错）。
            version = null;
        }

        var supported = IsAtLeastVersion(version, 0, 8);
        Volatile.Write(ref _iterativeScanSupport, supported ? IterativeScanSupported : IterativeScanUnsupported);
        return supported;
    }

    /// <summary>解析 pgvector 版本号并比较；无法解析时按不支持处理。</summary>
    internal static bool IsAtLeastVersion(string? version, int major, int minor)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return false;
        }
        var parts = version.Split('.', 2);
        if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var resolvedMajor))
        {
            return false;
        }
        var resolvedMinor = 0;
        if (parts.Length > 1)
        {
            var minorText = new string(parts[1].TakeWhile(char.IsDigit).ToArray());
            _ = int.TryParse(minorText, NumberStyles.Integer, CultureInfo.InvariantCulture, out resolvedMinor);
        }
        return resolvedMajor > major || (resolvedMajor == major && resolvedMinor >= minor);
    }

    private async Task ExecuteStatementsAsync(IReadOnlyList<PgVectorSqlStatement> statements,
        string errorMessage, CancellationToken ct)
    {
        await PgVectorConnectionExecutor.ExecuteAsync(errorMessage, options.Value.PgVectorConnectionString,
            async connection =>
        {
            await using var transaction = await connection.BeginTransactionAsync(ct);
            foreach (var statement in statements)
            {
                await using var command = CreateCommand(connection, statement);
                command.Transaction = transaction;
                await command.ExecuteNonQueryAsync(ct);
            }
            await transaction.CommitAsync(ct);
            return true;
        }, ct);
    }

    private static NpgsqlCommand CreateCommand(NpgsqlConnection connection,
        PgVectorSqlStatement statement)
    {
        var command = new NpgsqlCommand(statement.Text, connection);
        foreach (var parameter in statement.Parameters)
        {
            command.Parameters.Add(new NpgsqlParameter(parameter.Name, parameter.DbType)
            {
                Value = parameter.Value
            });
        }
        return command;
    }

    /// <summary>纯 SQL 构建入口，供适配器与离线形状测试共用。</summary>
    internal static class Sql
    {
        public static IReadOnlyList<PgVectorSqlStatement> BuildEnsureCollection(
            AiVectorCollectionSpec collection, bool enableHnsw = true, int hnswDimensionLimit = 2000)
        {
            if (collection is null)
            {
                throw new InvalidOperationException("PgVector 集合配置不能为空");
            }
            var table = QuoteCollection(collection.Name, collection.Dimension);
            if (!string.Equals(collection.Distance, "Cosine", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("PgVector 集合距离算法必须为 Cosine");
            }
            var dimension = collection.Dimension.ToString(CultureInfo.InvariantCulture);
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(collection.Name)))[..12]
                .ToLowerInvariant();
            var statements = new List<PgVectorSqlStatement>
            {
                new($$"""
                    CREATE TABLE IF NOT EXISTS {{table}} (
                        vector_id text primary key,
                        knowledge_id bigint not null,
                        document_id bigint not null,
                        chunk_id bigint not null,
                        index_generation integer not null,
                        vector_id_uuid uuid not null,
                        embedding bytea not null,
                        vector vector({{dimension}}) not null
                    )
                    """, []),
                new($"""
                    CREATE INDEX IF NOT EXISTS "mud_ai_ownership_{hash}_idx"
                    ON {table} (knowledge_id, document_id, index_generation)
                    """, []),
                new($"""
                    CREATE INDEX IF NOT EXISTS "mud_ai_vector_uuid_{hash}_idx"
                    ON {table} (vector_id_uuid)
                    """, [])
            };

            // 维度 ≤ 上限时才建 HNSW：pgvector 拒绝在更宽的列上建索引，跳过保持精确扫描而非报错。
            if (enableHnsw && collection.Dimension <= hnswDimensionLimit)
            {
                statements.Add(new($"""
                    CREATE INDEX IF NOT EXISTS "mud_ai_vector_hnsw_{hash}_idx"
                    ON {table} USING hnsw (vector vector_cosine_ops)
                    """, []));
            }

            return statements;
        }

        public static PgVectorSqlStatement BuildUpsert(string collection,
            IReadOnlyList<AiVectorRecord> records)
        {
            if (records is null || records.Count == 0)
            {
                throw new InvalidOperationException("PgVector 批量写入记录不能为空");
            }
            var dimension = records[0].Vector.Length;
            var table = QuoteCollection(collection, dimension);
            var vectorIds = new string[records.Count];
            var knowledgeIds = new long[records.Count];
            var documentIds = new long[records.Count];
            var chunkIds = new long[records.Count];
            var generations = new int[records.Count];
            var uuids = new Guid[records.Count];
            var embeddings = new byte[records.Count][];
            var vectors = new string[records.Count];
            for (var i = 0; i < records.Count; i++)
            {
                var record = records[i];
                if (record is null)
                {
                    throw new InvalidOperationException("PgVector 向量记录不能为空");
                }
                AiVectorCodec.Validate(record.Vector, dimension);
                vectorIds[i] = record.Id;
                knowledgeIds[i] = record.KnowledgeId;
                documentIds[i] = record.DocumentId;
                chunkIds[i] = record.ChunkId;
                generations[i] = record.IndexGeneration;
                uuids[i] = AiVectorCodec.ToStableUuid(record.Id);
                embeddings[i] = AiVectorCodec.Encode(record.Vector, dimension);
                vectors[i] = PgVectorConnectionExecutor.ToPgVectorText(record.Vector);
            }

            return new($$"""
                INSERT INTO {{table}} (
                    vector_id, knowledge_id, document_id, chunk_id, index_generation,
                    vector_id_uuid, embedding, vector
                )
                SELECT *
                FROM UNNEST(
                    @vector_ids, @knowledge_ids, @document_ids, @chunk_ids,
                    @index_generations, @vector_id_uuids, @embeddings, @vectors::vector[]
                )
                ON CONFLICT (vector_id) DO UPDATE SET
                    knowledge_id = EXCLUDED.knowledge_id,
                    document_id = EXCLUDED.document_id,
                    chunk_id = EXCLUDED.chunk_id,
                    index_generation = EXCLUDED.index_generation,
                    vector_id_uuid = EXCLUDED.vector_id_uuid,
                    embedding = EXCLUDED.embedding,
                    vector = EXCLUDED.vector
                """,
            [
                new("@vector_ids", vectorIds, NpgsqlDbType.Array | NpgsqlDbType.Text),
                new("@knowledge_ids", knowledgeIds, NpgsqlDbType.Array | NpgsqlDbType.Bigint),
                new("@document_ids", documentIds, NpgsqlDbType.Array | NpgsqlDbType.Bigint),
                new("@chunk_ids", chunkIds, NpgsqlDbType.Array | NpgsqlDbType.Bigint),
                new("@index_generations", generations, NpgsqlDbType.Array | NpgsqlDbType.Integer),
                new("@vector_id_uuids", uuids, NpgsqlDbType.Array | NpgsqlDbType.Uuid),
                new("@embeddings", embeddings, NpgsqlDbType.Array | NpgsqlDbType.Bytea),
                new("@vectors", vectors, NpgsqlDbType.Array | NpgsqlDbType.Text)
            ]);
        }

        public static PgVectorSqlStatement BuildDeleteByIds(string collection,
            IReadOnlyList<string> ids)
        {
            var table = QuoteCollection(collection, 1);
            if (ids is null || ids.Count == 0)
            {
                throw new InvalidOperationException("PgVector 待删除向量标识不能为空");
            }
            var values = ids.Select(id =>
            {
                if (string.IsNullOrWhiteSpace(id))
                {
                    throw new InvalidOperationException("PgVector 待删除向量标识不能为空");
                }
                return id;
            }).ToArray();
            return new($"DELETE FROM {table} WHERE vector_id = ANY(@vector_ids)",
                [new("@vector_ids", values, NpgsqlDbType.Array | NpgsqlDbType.Text)]);
        }

        public static PgVectorSqlStatement BuildDeleteByFilter(string collection,
            AiVectorFilter filter)
        {
            var table = QuoteCollection(collection, 1);
            if (filter.DocumentIds is not { Count: > 0 }
                || filter.DocumentGenerations is not { Count: > 0 })
            {
                throw new InvalidOperationException("PgVector 兜底删除必须指定文档与精确代次");
            }
            var sql = new StringBuilder($"DELETE FROM {table} WHERE");
            var parameters = new List<PgVectorSqlParameter>();
            AppendFilter(sql, parameters, filter);
            return new(sql.ToString(), parameters);
        }

        public static PgVectorSqlStatement BuildSearch(string collection,
            ReadOnlyMemory<float> query, int topK, AiVectorFilter filter, int? maxResults = null)
        {
            var table = QuoteCollection(collection, query.Length);
            AiVectorCodec.Validate(query, query.Length);
            var allowed = maxResults ?? AiVectorStoreOptions.MaxSearchResultsDefault;
            if (topK < 1 || topK > allowed)
            {
                throw new InvalidOperationException($"PgVector 检索数量必须在 1 到 {allowed} 之间");
            }
            var sql = new StringBuilder($$"""
                SELECT vector_id, knowledge_id, document_id, chunk_id,
                       1 - (vector <=> @query_vector::vector) AS score
                FROM {{table}}
                WHERE
                """);
            var parameters = new List<PgVectorSqlParameter>
            {
                new("@query_vector", PgVectorConnectionExecutor.ToPgVectorText(query), NpgsqlDbType.Text),
                new("@limit", topK, NpgsqlDbType.Integer)
            };
            AppendFilter(sql, parameters, filter);
            sql.Append(" ORDER BY score DESC, chunk_id ASC, vector_id ASC LIMIT @limit");
            return new(sql.ToString(), parameters);
        }

        public static string QuoteCollection(string collection, int dimension)
        {
            if (string.IsNullOrEmpty(collection))
            {
                throw new InvalidOperationException("向量集合标识或维度无效");
            }
            AiVectorCodec.ValidateCollection(collection, dimension);
            return $"\"{collection}\"";
        }

        private static void AppendFilter(StringBuilder sql,
            List<PgVectorSqlParameter> parameters, AiVectorFilter filter)
        {
            if (filter is null || filter.KnowledgeIds is null || filter.KnowledgeIds.Count == 0)
            {
                throw new InvalidOperationException("PgVector 过滤条件必须至少指定一个知识库");
            }
            parameters.Add(new("@knowledge_ids", filter.KnowledgeIds.ToArray(),
                NpgsqlDbType.Array | NpgsqlDbType.Bigint));
            // 前面的 SQL 片段可能以 WHERE 结尾且不带换行（原始字符串不保留行尾换行），必须自带前导空格。
            sql.Append(" knowledge_id = ANY(@knowledge_ids)");
            if (filter.DocumentIds is { Count: > 0 })
            {
                parameters.Add(new("@document_ids", filter.DocumentIds.ToArray(),
                    NpgsqlDbType.Array | NpgsqlDbType.Bigint));
                sql.Append(" AND document_id = ANY(@document_ids)");
            }
            if (filter.DocumentGenerations is { Count: > 0 })
            {
                // 文档与代次必须成对匹配，不能把不同文档的代次拆成彼此独立的 OR 条件。
                var generations = filter.DocumentGenerations.OrderBy(pair => pair.Key).ToArray();
                sql.Append(" AND (document_id, index_generation) IN (");
                for (var i = 0; i < generations.Length; i++)
                {
                    var documentParameter = $"@generation_document_id_{i}";
                    var generationParameter = $"@generation_index_generation_{i}";
                    if (i > 0)
                    {
                        sql.Append(", ");
                    }
                    sql.Append('(').Append(documentParameter).Append(", ")
                        .Append(generationParameter).Append(')');
                    parameters.Add(new(documentParameter, generations[i].Key, NpgsqlDbType.Bigint));
                    parameters.Add(new(generationParameter, generations[i].Value, NpgsqlDbType.Integer));
                }
                sql.Append(')');
            }
        }

    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "PgVector 集合 {Collection} 维度 {Dimension} 超过 HNSW 上限 {Limit}，已跳过近似索引，检索将走精确扫描")]
        public static partial void HnswSkippedByDimension(ILogger logger, string collection, int dimension, int limit);
    }
}

internal sealed record PgVectorSqlParameter(string Name, object Value, NpgsqlDbType DbType);

internal sealed record PgVectorSqlStatement(
    string Text,
    IReadOnlyList<PgVectorSqlParameter> Parameters);
