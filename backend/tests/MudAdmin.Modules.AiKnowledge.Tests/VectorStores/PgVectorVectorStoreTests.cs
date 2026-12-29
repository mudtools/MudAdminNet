using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.SharedKernel.Options;
using NpgsqlTypes;

namespace MudAdmin.Modules.AiKnowledge.Tests.VectorStores;

public sealed class PgVectorVectorStoreTests
{
    private const string Collection = "mudadmin_ai_vectors";
    private const string OfflineConnectionString =
        "Host=127.0.0.1;Database=ai_offline;Username=postgres;Password=offline-test-only";

    private static readonly float[] QueryVector = [1f, 0f];
    private static readonly float[] UnitVector = [1f];

    [Fact]
    public void 提供程序应返回PgVector()
    {
        var store = CreateStore();

        Assert.Equal(AiVectorStoreOptions.PgVector, store.Provider);
    }

    [Fact]
    public async Task 空批量写入与空标识删除应直接返回()
    {
        var store = CreateStore();

        await store.UpsertAsync(Collection, []);
        await store.DeleteAsync(Collection, []);
    }

    [Fact]
    public void 建集合SQL应包含表结构两个索引与HNSW索引且不隐式创建扩展()
    {
        var statements = PgVectorVectorStore.Sql.BuildEnsureCollection(
            new AiVectorCollectionSpec(Collection, 1536));

        Assert.Equal(4, statements.Count);
        Assert.All(statements, statement => Assert.Empty(statement.Parameters));
        Assert.DoesNotContain("CREATE EXTENSION", string.Join('\n', statements.Select(a => a.Text)));
        var table = statements[0].Text;
        Assert.Contains($"CREATE TABLE IF NOT EXISTS \"{Collection}\"", table);
        Assert.Contains("vector_id text primary key", table);
        Assert.Contains("knowledge_id bigint not null", table);
        Assert.Contains("document_id bigint not null", table);
        Assert.Contains("chunk_id bigint not null", table);
        Assert.Contains("index_generation integer not null", table);
        Assert.Contains("vector_id_uuid uuid not null", table);
        Assert.Contains("embedding bytea not null", table);
        Assert.Contains("vector vector(1536) not null", table);
        Assert.Contains($"ON \"{Collection}\" (knowledge_id, document_id, index_generation)",
            statements[1].Text);
        Assert.Contains($"ON \"{Collection}\" (vector_id_uuid)", statements[2].Text);
        Assert.Contains("mud_ai_vector_hnsw_", statements[3].Text);
        Assert.Contains("USING hnsw (vector vector_cosine_ops)", statements[3].Text);
    }

    [Fact]
    public void 维度超过HNSW上限应跳过索引而保留精确扫描()
    {
        var statements = PgVectorVectorStore.Sql.BuildEnsureCollection(
            new AiVectorCollectionSpec(Collection, 3072), enableHnsw: true, hnswDimensionLimit: 2000);

        Assert.Equal(3, statements.Count);
        Assert.DoesNotContain("hnsw", string.Join('\n', statements.Select(a => a.Text)),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void 关闭HNSW开关不应建向量索引()
    {
        var statements = PgVectorVectorStore.Sql.BuildEnsureCollection(
            new AiVectorCollectionSpec(Collection, 1536), enableHnsw: false);

        Assert.Equal(3, statements.Count);
        Assert.DoesNotContain("hnsw", string.Join('\n', statements.Select(a => a.Text)),
            StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("0.8.0", true)]
    [InlineData("0.7.4", false)]
    [InlineData("0.8", true)]
    [InlineData("0.9.1", true)]
    [InlineData(null, false)]
    [InlineData("garbage", false)]
    public void 扩展版本应正确判定是否支持迭代扫描(string? version, bool expected)
    {
        Assert.Equal(expected, PgVectorVectorStore.IsAtLeastVersion(version, 0, 8));
    }

    [Theory]
    [InlineData("ai vectors")]
    [InlineData("ai;DROP TABLE vectors")]
    [InlineData("ai\";DROP TABLE vectors;--")]
    [InlineData("1ai")]
    [InlineData("ai-vectors")]
    [InlineData("向量表")]
    public void 集合标识应拒绝白名单以外字符(string collection)
    {
        Assert.Throws<InvalidOperationException>(() =>
            PgVectorVectorStore.Sql.BuildEnsureCollection(new AiVectorCollectionSpec(collection, 3)));
    }

    [Fact]
    public void 集合标识应拒绝空值与超长名称()
    {
        Assert.Throws<InvalidOperationException>(() =>
            PgVectorVectorStore.Sql.QuoteCollection(null!, 3));
        Assert.Throws<InvalidOperationException>(() =>
            PgVectorVectorStore.Sql.QuoteCollection(new string('a', 129), 3));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void 建集合SQL应拒绝非正维度(int dimension)
    {
        Assert.Throws<InvalidOperationException>(() =>
            PgVectorVectorStore.Sql.BuildEnsureCollection(new AiVectorCollectionSpec(Collection, dimension)));
    }

    [Fact]
    public void 建集合SQL应拒绝非余弦距离()
    {
        Assert.Throws<InvalidOperationException>(() =>
            PgVectorVectorStore.Sql.BuildEnsureCollection(
                new AiVectorCollectionSpec(Collection, 3, "Dot")));
    }

    [Fact]
    public void 批量写入SQL应参数化归属向量并完整更新冲突字段()
    {
        const string firstId = "500:1';DROP TABLE vectors;--";
        var records = new[]
        {
            Record(firstId, 100, 200, 1, 3, [1.25f, -2f]),
            Record("500:2", 101, 201, 2, 7, [0f, 3f])
        };

        var statement = PgVectorVectorStore.Sql.BuildUpsert(Collection, records);

        Assert.Contains($"INSERT INTO \"{Collection}\"", statement.Text);
        Assert.Contains("@vectors::vector[]", statement.Text);
        Assert.Contains("ON CONFLICT (vector_id) DO UPDATE SET", statement.Text);
        foreach (var field in new[]
                 {
                     "knowledge_id", "document_id", "chunk_id", "index_generation",
                     "vector_id_uuid", "embedding", "vector"
                 })
        {
            Assert.Contains($"{field} = EXCLUDED.{field}", statement.Text);
        }
        Assert.DoesNotContain(firstId, statement.Text);
        Assert.DoesNotContain("1.25", statement.Text);
        Assert.Equal(8, statement.Parameters.Count);
        Assert.Equal([firstId, "500:2"],
            Assert.IsType<string[]>(Parameter(statement, "@vector_ids").Value));
        Assert.Equal([100L, 101L],
            Assert.IsType<long[]>(Parameter(statement, "@knowledge_ids").Value));
        Assert.Equal([200L, 201L],
            Assert.IsType<long[]>(Parameter(statement, "@document_ids").Value));
        Assert.Equal([1L, 2L],
            Assert.IsType<long[]>(Parameter(statement, "@chunk_ids").Value));
        Assert.Equal([3, 7],
            Assert.IsType<int[]>(Parameter(statement, "@index_generations").Value));
        Assert.Equal([AiVectorCodec.ToStableUuid(firstId), AiVectorCodec.ToStableUuid("500:2")],
            Assert.IsType<Guid[]>(Parameter(statement, "@vector_id_uuids").Value));
        var embeddings = Assert.IsType<byte[][]>(Parameter(statement, "@embeddings").Value);
        Assert.Equal(new byte[] { 0, 0, 160, 63, 0, 0, 0, 192 }, embeddings[0]);
        Assert.Equal(["[1.25,-2]", "[0,3]"],
            Assert.IsType<string[]>(Parameter(statement, "@vectors").Value));
        Assert.Equal(NpgsqlDbType.Array | NpgsqlDbType.Bytea,
            Parameter(statement, "@embeddings").DbType);
        Assert.Equal(NpgsqlDbType.Array | NpgsqlDbType.Text,
            Parameter(statement, "@vectors").DbType);
    }

    [Fact]
    public void 批量写入应拒绝维度混用与非有限向量()
    {
        Assert.Throws<InvalidOperationException>(() => PgVectorVectorStore.Sql.BuildUpsert(
            Collection,
            [Record("500:1", 100, 200, 1, 1, [1f, 0f]), Record("500:2", 100, 200, 2, 1, [1f])]));
        Assert.Throws<InvalidOperationException>(() => PgVectorVectorStore.Sql.BuildUpsert(
            Collection,
            [Record("500:1", 100, 200, 1, 1, [float.NaN, 0f])]));
        Assert.Throws<InvalidOperationException>(() => PgVectorVectorStore.Sql.BuildUpsert(
            Collection,
            [Record(" ", 100, 200, 1, 1, [1f, 0f])]));
    }

    [Fact]
    public void 检索SQL应精确配对文档代次并参数化余弦查询()
    {
        var filter = new AiVectorFilter([10, 11], [20, 21],
            new Dictionary<long, int> { [21] = 7, [20] = 3 });

        var statement = PgVectorVectorStore.Sql.BuildSearch(
            Collection, QueryVector.AsMemory(), 5, filter);

        Assert.Contains("1 - (vector <=> @query_vector::vector) AS score", statement.Text);
        // WHERE 与首个条件之间必须有空白：原始字符串不保留行尾换行，漏空格会拼出 WHEREknowledge_id。
        Assert.Contains("WHERE knowledge_id = ANY(@knowledge_ids)", statement.Text);
        Assert.Contains("document_id = ANY(@document_ids)", statement.Text);
        Assert.Contains(
            "(document_id, index_generation) IN ((@generation_document_id_0, @generation_index_generation_0), " +
            "(@generation_document_id_1, @generation_index_generation_1))",
            statement.Text);
        Assert.Contains("ORDER BY score DESC, chunk_id ASC, vector_id ASC LIMIT @limit", statement.Text);
        Assert.Equal([10L, 11L],
            Assert.IsType<long[]>(Parameter(statement, "@knowledge_ids").Value));
        Assert.Equal([20L, 21L],
            Assert.IsType<long[]>(Parameter(statement, "@document_ids").Value));
        Assert.Equal(20L, Parameter(statement, "@generation_document_id_0").Value);
        Assert.Equal(3, Parameter(statement, "@generation_index_generation_0").Value);
        Assert.Equal(21L, Parameter(statement, "@generation_document_id_1").Value);
        Assert.Equal(7, Parameter(statement, "@generation_index_generation_1").Value);
        Assert.Equal("[1,0]", Parameter(statement, "@query_vector").Value);
        Assert.Equal(5, Parameter(statement, "@limit").Value);
    }

    [Fact]
    public void 检索与按归属删除应共用完全相同的精确过滤()
    {
        var filter = new AiVectorFilter([10], [20],
            new Dictionary<long, int> { [20] = 3 });
        var search = PgVectorVectorStore.Sql.BuildSearch(
            Collection, QueryVector.AsMemory(), 5, filter);
        var delete = PgVectorVectorStore.Sql.BuildDeleteByFilter(Collection, filter);
        var searchWhere = search.Text[(search.Text.IndexOf("WHERE", StringComparison.Ordinal) + 5)..];
        var orderIndex = searchWhere.IndexOf(" ORDER BY", StringComparison.Ordinal);
        var deleteWhere = delete.Text[(delete.Text.IndexOf("WHERE", StringComparison.Ordinal) + 5)..];

        Assert.Equal(searchWhere[..orderIndex].Trim(), deleteWhere.Trim());
    }

    [Fact]
    public void 兜底删除缺少文档或代次时应拒绝()
    {
        Assert.Throws<InvalidOperationException>(() => PgVectorVectorStore.Sql.BuildDeleteByFilter(
            Collection, new AiVectorFilter([10, 11])));
        Assert.Throws<InvalidOperationException>(() => PgVectorVectorStore.Sql.BuildDeleteByFilter(
            Collection, new AiVectorFilter([10], [20])));
    }

    [Fact]
    public void 检索与按归属删除应拒绝空知识库过滤()
    {
        var filter = new AiVectorFilter([]);

        Assert.Throws<InvalidOperationException>(() => PgVectorVectorStore.Sql.BuildSearch(
            Collection, QueryVector.AsMemory(), 5, filter));
        Assert.Throws<InvalidOperationException>(() =>
            PgVectorVectorStore.Sql.BuildDeleteByFilter(Collection, filter));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2001)]
    public void 检索数量必须受适配器默认上限约束(int topK)
    {
        Assert.Throws<InvalidOperationException>(() => PgVectorVectorStore.Sql.BuildSearch(
            Collection, QueryVector.AsMemory(), topK, new AiVectorFilter([10]), 2000));
    }

    [Fact]
    public void 检索数量上限应可由部署配置收窄并允许粗排池放大()
    {
        const int maxResults = 512;
        var statement = PgVectorVectorStore.Sql.BuildSearch(
            Collection, QueryVector.AsMemory(), maxResults, new AiVectorFilter([10]), maxResults);
        Assert.Equal(maxResults, Parameter(statement, "@limit").Value);

        Assert.Throws<InvalidOperationException>(() => PgVectorVectorStore.Sql.BuildSearch(
            Collection, QueryVector.AsMemory(), maxResults + 1, new AiVectorFilter([10]), maxResults));
    }

    [Fact]
    public void 按标识删除应使用参数数组且不拼接标识()
    {
        const string vectorId = "500:1');DELETE FROM vectors;--";

        var statement = PgVectorVectorStore.Sql.BuildDeleteByIds(Collection, [vectorId]);

        Assert.Equal($"DELETE FROM \"{Collection}\" WHERE vector_id = ANY(@vector_ids)",
            statement.Text);
        Assert.DoesNotContain(vectorId, statement.Text);
        Assert.Equal([vectorId], Assert.IsType<string[]>(Parameter(statement, "@vector_ids").Value));
        Assert.Equal(NpgsqlDbType.Array | NpgsqlDbType.Text,
            Parameter(statement, "@vector_ids").DbType);
    }

    [Fact]
    public async Task 连接异常应替换为中文提示且不回显连接串()
    {
        const string secret = "pgvector-offline-secret";
        var store = CreateStore("Host=127.0.0.1;Database=offline;UnsupportedKey=" + secret);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => store.IsHealthyAsync());

        Assert.Equal("PgVector 健康检查失败", exception.Message);
        Assert.DoesNotContain(secret, exception.ToString());
        // 内部异常必须保留（瞬时判定依赖异常链），但同样不得回显连接串。
        Assert.NotNull(exception.InnerException);
        Assert.DoesNotContain(secret, exception.InnerException!.ToString());
    }

    [Fact]
    public void 向量字节编码应显式小端并可无损解码()
    {
        float[] vector = [1f, -2f, 0.5f];

        var bytes = AiVectorCodec.Encode(vector, 3);

        Assert.Equal(new byte[] { 0, 0, 128, 63, 0, 0, 0, 192, 0, 0, 0, 63 }, bytes);
        Assert.Equal(vector, AiVectorCodec.Decode(bytes, 3));
        Assert.Throws<InvalidOperationException>(() =>
            AiVectorCodec.Decode(bytes.AsMemory(0, bytes.Length - 1), 3));
    }

    [Fact]
    public void 向量校验应拒绝非有限值与错误维度()
    {
        Assert.Throws<InvalidOperationException>(() =>
            AiVectorCodec.Validate(new float[] { 1f, float.PositiveInfinity }.AsMemory(), 2));
        Assert.Throws<InvalidOperationException>(() =>
            AiVectorCodec.Validate(UnitVector.AsMemory(), 2));
    }

    [Fact]
    public void 稳定UUID应可重复生成且区分不同来源标识()
    {
        var first = AiVectorCodec.ToStableUuid("500:1");

        Assert.Equal(first, AiVectorCodec.ToStableUuid("500:1"));
        Assert.NotEqual(first, AiVectorCodec.ToStableUuid("500:2"));
        Assert.Throws<InvalidOperationException>(() => AiVectorCodec.ToStableUuid(" "));
    }

    private static PgVectorVectorStore CreateStore(string? connectionString = null)
        => new(Options.Create(new AiVectorStoreOptions
        {
            Provider = AiVectorStoreOptions.PgVector,
            PgVectorConnectionString = connectionString ?? OfflineConnectionString
        }), Options.Create(new AiRagOptions()), NullLogger<PgVectorVectorStore>.Instance);

    private static AiVectorRecord Record(string id, long knowledgeId, long documentId,
        long chunkId, int generation, float[] vector)
        => new(id, knowledgeId, documentId, chunkId, generation, vector.AsMemory());

    private static PgVectorSqlParameter Parameter(PgVectorSqlStatement statement, string name)
        => Assert.Single(statement.Parameters, parameter =>
            string.Equals(parameter.Name, name, StringComparison.Ordinal));
}
