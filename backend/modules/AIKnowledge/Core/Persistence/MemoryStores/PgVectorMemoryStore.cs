using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;
using MudAdmin.SharedKernel.Options;
using Npgsql;
using NpgsqlTypes;
using System.Security.Cryptography;
using System.Text;

namespace MudAdmin.Modules.AiKnowledge.Persistence.MemoryStores;

/// <summary>PgVector 记忆向量后端：独立表 + <c>vector</c> 列，按 user_id/agent_id 行级过滤。</summary>
internal sealed class PgVectorMemoryStore(IOptions<AiVectorStoreOptions> options) : IAiMemoryVectorStore
{
    public string Provider => AiVectorStoreOptions.PgVector;

    public async Task EnsureCollectionAsync(int dimension, CancellationToken ct = default)
    {
        if (dimension <= 0)
        {
            throw new InvalidOperationException("记忆向量维度无效");
        }

        var table = TableName(dimension);
        var createTable = $$"""
            CREATE TABLE IF NOT EXISTS {{table}} (
                point_id text primary key,
                memory_id bigint not null,
                user_id bigint not null,
                agent_id bigint null,
                embedding bytea not null,
                vector vector({{dimension}}) not null
            )
            """;
        await PgVectorConnectionExecutor.ExecuteAsync("初始化记忆向量集合失败",
            options.Value.PgVectorConnectionString, async connection =>
            {
                await using var command = new NpgsqlCommand(createTable, connection);
                await command.ExecuteNonQueryAsync(ct);
                await using var index = new NpgsqlCommand(
                    $$"""
                    CREATE INDEX IF NOT EXISTS "{{IndexName()}}_owner_idx"
                    ON {{table}} (user_id, agent_id)
                    """, connection);
                await index.ExecuteNonQueryAsync(ct);
                return true;
            }, ct);
    }

    public async Task UpsertAsync(IReadOnlyList<AiMemoryVectorRecord> records, CancellationToken ct = default)
    {
        if (records.Count == 0)
        {
            return;
        }

        var dimension = records[0].Vector.Length;
        var table = TableName(dimension);
        await PgVectorConnectionExecutor.ExecuteAsync("写入记忆向量失败",
            options.Value.PgVectorConnectionString, async connection =>
            {
                await using var command = new NpgsqlCommand(
                    $$"""
                    INSERT INTO {{table}} (point_id, memory_id, user_id, agent_id, embedding, vector)
                    SELECT * FROM UNNEST(@point_ids, @memory_ids, @user_ids, @agent_ids, @embeddings, @vectors::vector[])
                    ON CONFLICT (point_id) DO UPDATE SET
                        memory_id = EXCLUDED.memory_id,
                        user_id = EXCLUDED.user_id,
                        agent_id = EXCLUDED.agent_id,
                        embedding = EXCLUDED.embedding,
                        vector = EXCLUDED.vector
                    """, connection);
                var pointIds = new string[records.Count];
                var memoryIds = new long[records.Count];
                var userIds = new long[records.Count];
                var agentIds = new long?[records.Count];
                var embeddings = new byte[records.Count][];
                var vectors = new string[records.Count];
                for (var i = 0; i < records.Count; i++)
                {
                    var record = records[i];
                    pointIds[i] = record.PointId;
                    memoryIds[i] = record.MemoryId;
                    userIds[i] = record.UserId;
                    agentIds[i] = record.AgentId;
                    embeddings[i] = AiVectorCodec.Encode(record.Vector, dimension);
                    vectors[i] = PgVectorConnectionExecutor.ToPgVectorText(record.Vector);
                }

                command.Parameters.Add(new NpgsqlParameter("@point_ids", NpgsqlDbType.Array | NpgsqlDbType.Text)
                {
                    Value = pointIds
                });
                command.Parameters.Add(new NpgsqlParameter("@memory_ids", NpgsqlDbType.Array | NpgsqlDbType.Bigint)
                {
                    Value = memoryIds
                });
                command.Parameters.Add(new NpgsqlParameter("@user_ids", NpgsqlDbType.Array | NpgsqlDbType.Bigint)
                {
                    Value = userIds
                });
                command.Parameters.Add(new NpgsqlParameter("@agent_ids", NpgsqlDbType.Array | NpgsqlDbType.Bigint)
                {
                    Value = agentIds
                });
                command.Parameters.Add(new NpgsqlParameter("@embeddings", NpgsqlDbType.Array | NpgsqlDbType.Bytea)
                {
                    Value = embeddings
                });
                command.Parameters.Add(new NpgsqlParameter("@vectors", NpgsqlDbType.Array | NpgsqlDbType.Text)
                {
                    Value = vectors
                });
                await command.ExecuteNonQueryAsync(ct);
                return true;
            }, ct);
    }

    public async Task DeleteAsync(IReadOnlyList<string> pointIds, CancellationToken ct = default)
    {
        if (pointIds.Count == 0)
        {
            return;
        }

        var table = TableName(1);
        await PgVectorConnectionExecutor.ExecuteAsync("删除记忆向量失败",
            options.Value.PgVectorConnectionString, async connection =>
            {
                await using var command = new NpgsqlCommand(
                    $"DELETE FROM {table} WHERE point_id = ANY(@point_ids)", connection);
                command.Parameters.Add(new NpgsqlParameter("@point_ids", NpgsqlDbType.Array | NpgsqlDbType.Text)
                {
                    Value = pointIds.ToArray()
                });
                await command.ExecuteNonQueryAsync(ct);
                return true;
            }, ct);
    }

    public async Task<IReadOnlyList<AiMemoryVectorMatch>> SearchAsync(ReadOnlyMemory<float> query, int topK,
        AiMemoryVectorFilter filter, CancellationToken ct = default)
    {
        var table = TableName(query.Length);
        var matches = await PgVectorConnectionExecutor.ExecuteAsync("检索记忆向量失败",
            options.Value.PgVectorConnectionString, async connection =>
            {
                await using var command = new NpgsqlCommand(
                    $$"""
                    SELECT memory_id, 1 - (vector <=> @query_vector::vector) AS score
                    FROM {{table}}
                    WHERE user_id = @user_id
                      AND (@agent_id::bigint IS NULL OR agent_id IS NULL OR agent_id = @agent_id)
                    ORDER BY vector <=> @query_vector::vector
                    LIMIT @limit
                    """, connection);
                command.Parameters.Add(new NpgsqlParameter("@query_vector", NpgsqlDbType.Text)
                {
                    Value = PgVectorConnectionExecutor.ToPgVectorText(query)
                });
                command.Parameters.Add(new NpgsqlParameter("@user_id", NpgsqlDbType.Bigint) { Value = filter.UserId });
                command.Parameters.Add(new NpgsqlParameter("@agent_id", NpgsqlDbType.Bigint) { Value = filter.AgentId });
                command.Parameters.Add(new NpgsqlParameter("@limit", NpgsqlDbType.Integer)
                {
                    Value = Math.Clamp(topK, 1, 100)
                });

                var results = new List<AiMemoryVectorMatch>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    results.Add(new AiMemoryVectorMatch(reader.GetInt64(0), reader.GetDouble(1)));
                }

                return results;
            }, ct);
        return matches;
    }

    private string TableName(int dimension)
    {
        var prefix = options.Value.CollectionPrefix;
        if (string.IsNullOrWhiteSpace(prefix))
        {
            throw new InvalidOperationException("记忆向量集合前缀未配置");
        }

        var collection = AiMemoryVectorKeys.CollectionName(prefix);
        AiVectorCodec.ValidateCollection(collection, dimension);
        return $"\"{collection}\"";
    }

    private string IndexName()
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(TableSeed())))[..12]
            .ToLowerInvariant();
        return $"mud_ai_memory_{hash}";
    }

    private string TableSeed()
        => string.IsNullOrWhiteSpace(options.Value.CollectionPrefix)
            ? "mudadmin_ai_memory"
            : AiMemoryVectorKeys.CollectionName(options.Value.CollectionPrefix);
}
