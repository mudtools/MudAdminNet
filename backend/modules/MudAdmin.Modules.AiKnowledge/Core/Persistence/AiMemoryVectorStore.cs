using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

using Npgsql;
using NpgsqlTypes;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

/// <summary>
/// 记忆向量后端（PRD-23 §3.4）：单集合 <c>{CollectionPrefix}_memory</c>，payload 带
/// <c>user_id</c>/<c>agent_id</c>，召回按归属过滤。与知识库向量端口
/// （<see cref="IVectorStore"/>）分离：知识库 payload 固定 knowledge/document/chunk 三段，
/// 无法表达记忆的归属维度，混用会让两条链路的索引与清理互相污染。
/// </summary>
public sealed class AiMemoryVectorStore(
    IOptions<AiVectorStoreOptions> options,
    IHttpClientFactory httpClientFactory) : IAiMemoryVectorStore
{
    private readonly IAiMemoryVectorStore _inner = options.Value.Provider switch
    {
        AiVectorStoreOptions.PgVector => new PgVectorMemoryStore(options),
        AiVectorStoreOptions.Qdrant => new QdrantMemoryStore(options, httpClientFactory),
        _ => new BuiltInMemoryStore()
    };

    public string Provider => _inner.Provider;

    public Task EnsureCollectionAsync(int dimension, CancellationToken ct = default)
        => _inner.EnsureCollectionAsync(dimension, ct);

    public Task UpsertAsync(IReadOnlyList<AiMemoryVectorRecord> records, CancellationToken ct = default)
        => _inner.UpsertAsync(records, ct);

    public Task DeleteAsync(IReadOnlyList<string> pointIds, CancellationToken ct = default)
        => _inner.DeleteAsync(pointIds, ct);

    public Task<IReadOnlyList<AiMemoryVectorMatch>> SearchAsync(ReadOnlyMemory<float> query, int topK,
        AiMemoryVectorFilter filter, CancellationToken ct = default)
        => _inner.SearchAsync(query, topK, filter, ct);
}

/// <summary>内置进程内记忆向量：零依赖兜底，语义与其余后端一致（余弦）。</summary>
internal sealed class BuiltInMemoryStore : IAiMemoryVectorStore
{
    private readonly ConcurrentDictionary<string, AiMemoryVectorRecord> _points = new(StringComparer.Ordinal);

    public string Provider => AiVectorStoreOptions.BuiltIn;

    public Task EnsureCollectionAsync(int dimension, CancellationToken ct = default)
    {
        if (dimension <= 0)
        {
            throw new InvalidOperationException("记忆向量维度无效");
        }

        return Task.CompletedTask;
    }

    public Task UpsertAsync(IReadOnlyList<AiMemoryVectorRecord> records, CancellationToken ct = default)
    {
        foreach (var record in records)
        {
            _points[record.PointId] = record;
        }

        return Task.CompletedTask;
    }

    public Task DeleteAsync(IReadOnlyList<string> pointIds, CancellationToken ct = default)
    {
        foreach (var pointId in pointIds)
        {
            _points.TryRemove(pointId, out _);
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<AiMemoryVectorMatch>> SearchAsync(ReadOnlyMemory<float> query, int topK,
        AiMemoryVectorFilter filter, CancellationToken ct = default)
    {
        var results = _points.Values
            .Where(record => record.UserId == filter.UserId
                             && (record.AgentId == null || filter.AgentId != null && record.AgentId == filter.AgentId))
            .Select(record => new AiMemoryVectorMatch(record.MemoryId, Cosine(record.Vector.Span, query.Span)))
            .OrderByDescending(match => match.Score)
            .Take(Math.Clamp(topK, 1, 100))
            .ToList();
        return Task.FromResult<IReadOnlyList<AiMemoryVectorMatch>>(results);
    }

    private static double Cosine(ReadOnlySpan<float> left, ReadOnlySpan<float> right)
    {
        if (left.Length != right.Length || left.Length == 0)
        {
            return 0;
        }

        double dot = 0;
        double leftNorm = 0;
        double rightNorm = 0;
        for (var i = 0; i < left.Length; i++)
        {
            dot += left[i] * right[i];
            leftNorm += left[i] * left[i];
            rightNorm += right[i] * right[i];
        }

        return leftNorm <= 0 || rightNorm <= 0 ? 0 : dot / (Math.Sqrt(leftNorm) * Math.Sqrt(rightNorm));
    }
}

/// <summary>Qdrant 记忆向量后端：UUID 点 ID + payload 归属过滤。</summary>
internal sealed class QdrantMemoryStore(
    IOptions<AiVectorStoreOptions> options,
    IHttpClientFactory httpClientFactory) : IAiMemoryVectorStore
{
    public const string HttpClientName = "AiQdrant";

    public string Provider => AiVectorStoreOptions.Qdrant;

    public async Task EnsureCollectionAsync(int dimension, CancellationToken ct = default)
    {
        var client = CreateClient();
        var collection = CollectionName();
        using var response = await client.GetAsync(CollectionUri(collection), ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            using var created = await client.PutAsJsonAsync(CollectionUri(collection), new
            {
                vectors = new { size = dimension, distance = "Cosine" }
            }, ct);
            EnsureSuccess(created, "创建记忆向量集合失败");
            return;
        }

        EnsureSuccess(response, "读取记忆向量集合失败");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var vectors = document.RootElement.GetProperty("result").GetProperty("config")
            .GetProperty("params").GetProperty("vectors");
        var existingDimension = vectors.GetProperty("size").GetInt32();
        if (existingDimension != dimension)
        {
            throw new InvalidOperationException("记忆向量集合维度与当前 Embedding 模型不一致");
        }
    }

    public async Task UpsertAsync(IReadOnlyList<AiMemoryVectorRecord> records, CancellationToken ct = default)
    {
        if (records.Count == 0)
        {
            return;
        }

        var collection = CollectionName();
        var points = records.Select(record => new
        {
            id = AiVectorCodec.ToStableUuid(record.PointId),
            vector = record.Vector.ToArray(),
            payload = new
            {
                point_id = record.PointId,
                memory_id = record.MemoryId,
                user_id = record.UserId,
                agent_id = record.AgentId
            }
        }).ToArray();
        using var response = await CreateClient().PutAsJsonAsync(
            new Uri($"{CollectionUri(collection)}/points?wait=true", UriKind.Relative), new { points }, ct);
        EnsureSuccess(response, "写入记忆向量失败");
    }

    public async Task DeleteAsync(IReadOnlyList<string> pointIds, CancellationToken ct = default)
    {
        if (pointIds.Count == 0)
        {
            return;
        }

        var points = pointIds.Select(AiVectorCodec.ToStableUuid).ToArray();
        using var response = await CreateClient().PostAsJsonAsync(
            new Uri($"{CollectionUri(CollectionName())}/points/delete?wait=true", UriKind.Relative),
            new { points }, ct);
        EnsureSuccess(response, "删除记忆向量失败");
    }

    public async Task<IReadOnlyList<AiMemoryVectorMatch>> SearchAsync(ReadOnlyMemory<float> query, int topK,
        AiMemoryVectorFilter filter, CancellationToken ct = default)
    {
        object payload;
        if (filter.AgentId is { } agentId)
        {
            // 全局记忆（agent_id 为空）与本智能体记忆都可见；min_should=1 保证 should 生效。
            payload = new
            {
                must = new object[] { new { key = "user_id", match = new { value = filter.UserId } } },
                should = new object[]
                {
                    new { key = "agent_id", is_null = true },
                    new { key = "agent_id", match = new { value = agentId } }
                },
                min_should = 1
            };
        }
        else
        {
            payload = new
            {
                must = new object[] { new { key = "user_id", match = new { value = filter.UserId } } }
            };
        }

        using var response = await CreateClient().PostAsJsonAsync(
            new Uri($"{CollectionUri(CollectionName())}/points/search", UriKind.Relative),
            new { vector = query.ToArray(), filter = payload, limit = Math.Clamp(topK, 1, 100), with_payload = true }, ct);
        EnsureSuccess(response, "检索记忆向量失败");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var matches = new List<AiMemoryVectorMatch>();
        foreach (var point in document.RootElement.GetProperty("result").EnumerateArray())
        {
            var pointPayload = point.GetProperty("payload");
            matches.Add(new AiMemoryVectorMatch(
                pointPayload.GetProperty("memory_id").GetInt64(),
                point.GetProperty("score").GetDouble()));
        }

        return matches;
    }

    private string CollectionName()
    {
        var prefix = options.Value.CollectionPrefix;
        if (string.IsNullOrWhiteSpace(prefix))
        {
            throw new InvalidOperationException("记忆向量集合前缀未配置");
        }

        return AiMemoryVectorKeys.CollectionName(prefix);
    }

    private HttpClient CreateClient()
    {
        var client = httpClientFactory.CreateClient(HttpClientName);
        if (!string.IsNullOrWhiteSpace(options.Value.QdrantApiKey))
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation("api-key", options.Value.QdrantApiKey);
        }

        return client;
    }

    private static Uri CollectionUri(string collection)
        => new($"collections/{Uri.EscapeDataString(collection)}", UriKind.Relative);

    private static void EnsureSuccess(HttpResponseMessage response, string message)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"{message}（HTTP {(int)response.StatusCode}）", inner: null, response.StatusCode);
        }
    }
}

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
        await ExecuteAsync("初始化记忆向量集合失败", async connection =>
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
        await ExecuteAsync("写入记忆向量失败", async connection =>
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
                vectors[i] = ToPgVectorText(record.Vector);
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
        await ExecuteAsync("删除记忆向量失败", async connection =>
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
        var matches = await ExecuteAsync("检索记忆向量失败", async connection =>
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
                Value = ToPgVectorText(query)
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

    private static string ToPgVectorText(ReadOnlyMemory<float> vector)
    {
        var values = vector.Span.ToArray()
            .Select(value => value.ToString("R", CultureInfo.InvariantCulture));
        return $"[{string.Join(',', values)}]";
    }

    private async Task<TResult> ExecuteAsync<TResult>(string errorMessage,
        Func<NpgsqlConnection, Task<TResult>> execute, CancellationToken ct)
    {
        try
        {
            await using var connection = new NpgsqlConnection(options.Value.PgVectorConnectionString);
            await connection.OpenAsync(ct);
            return await execute(connection);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(errorMessage, ex);
        }
    }
}
