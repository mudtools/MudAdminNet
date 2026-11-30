using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Options;

using Npgsql;
using NpgsqlTypes;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

/// <summary>基于 PostgreSQL pgvector 扩展的外部向量存储适配器。</summary>
public sealed class PgVectorVectorStore(IOptions<AiVectorStoreOptions> options) : IVectorStore
{
    private const int UpsertBatchSize = 256;

    public string Provider => AiVectorStoreOptions.PgVector;

    public async Task EnsureCollectionAsync(AiVectorCollectionSpec collection, CancellationToken ct = default)
    {
        EnsureConfigured();
        var statements = Sql.BuildEnsureCollection(collection);
        await ExecuteStatementsAsync(statements, "初始化 PgVector 集合失败", ct);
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
        await ExecuteAsync("删除 PgVector 向量失败", async connection =>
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
        await ExecuteAsync("按归属删除 PgVector 向量失败", async connection =>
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
        var statement = Sql.BuildSearch(collection, query, topK, filter);
        return await ExecuteAsync<IReadOnlyList<AiVectorMatch>>("检索 PgVector 向量失败", async connection =>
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
        }, ct);
    }

    public async Task<bool> IsHealthyAsync(CancellationToken ct = default)
    {
        EnsureConfigured();
        return await ExecuteAsync("PgVector 健康检查失败", async connection =>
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

    private async Task ExecuteStatementsAsync(IReadOnlyList<PgVectorSqlStatement> statements,
        string errorMessage, CancellationToken ct)
    {
        await ExecuteAsync(errorMessage, async connection =>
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

    private async Task<TResult> ExecuteAsync<TResult>(string errorMessage,
        Func<NpgsqlConnection, Task<TResult>> execute, CancellationToken ct)
    {
        try
        {
            // 连接串仅从部署选项读取；底层异常可能含主机或凭据，统一替换为中文业务异常。
            await using var connection = new NpgsqlConnection(options.Value.PgVectorConnectionString);
            await connection.OpenAsync(ct);
            return await execute(connection);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            throw new InvalidOperationException(errorMessage);
        }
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
            AiVectorCollectionSpec collection)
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
            return
            [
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
            ];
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
                vectors[i] = ToPgVectorText(record.Vector);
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
            var sql = new StringBuilder($"DELETE FROM {table} WHERE ");
            var parameters = new List<PgVectorSqlParameter>();
            AppendFilter(sql, parameters, filter);
            return new(sql.ToString(), parameters);
        }

        public static PgVectorSqlStatement BuildSearch(string collection,
            ReadOnlyMemory<float> query, int topK, AiVectorFilter filter)
        {
            var table = QuoteCollection(collection, query.Length);
            AiVectorCodec.Validate(query, query.Length);
            if (topK is < 1 or > 100)
            {
                throw new InvalidOperationException("PgVector 检索数量必须在 1 到 100 之间");
            }
            var sql = new StringBuilder($$"""
                SELECT vector_id, knowledge_id, document_id, chunk_id,
                       1 - (vector <=> @query_vector::vector) AS score
                FROM {{table}}
                WHERE
                """);
            var parameters = new List<PgVectorSqlParameter>
            {
                new("@query_vector", ToPgVectorText(query), NpgsqlDbType.Text),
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
            sql.Append("knowledge_id = ANY(@knowledge_ids)");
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

        private static string ToPgVectorText(ReadOnlyMemory<float> vector)
        {
            var values = vector.Span.ToArray()
                .Select(value => value.ToString("R", CultureInfo.InvariantCulture));
            return $"[{string.Join(',', values)}]";
        }
    }
}

internal sealed record PgVectorSqlParameter(string Name, object Value, NpgsqlDbType DbType);

internal sealed record PgVectorSqlStatement(
    string Text,
    IReadOnlyList<PgVectorSqlParameter> Parameters);
