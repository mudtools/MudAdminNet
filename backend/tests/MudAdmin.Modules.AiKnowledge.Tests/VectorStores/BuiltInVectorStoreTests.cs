using FreeSql;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Options;
using System.Runtime.InteropServices;

namespace MudAdmin.Modules.AiKnowledge.Tests.VectorStores;

/// <summary>
/// BuiltIn 后端候选收窄：SQL 侧按 <c>chunk.Id</c> 游标分页 + 只投影打分必需列，
/// 进程侧用容量 topK 的最小堆流式丢弃，内存占用从 O(全量) 降到 O(topK + BatchSize)。
/// </summary>
public sealed class BuiltInVectorStoreTests : IDisposable
{
    private const int RowCount = 20_000;
    private const int InsertBatchSize = 2_000;
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const long TargetId = 400;

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"mudadmin_builtin_vector_{Guid.NewGuid():N}.db");

    private readonly IFreeSql _fsql;
    private readonly BuiltInVectorStore _store;

    public BuiltInVectorStoreTests()
    {
        File.Copy(SqliteSchemaTemplate.Get(GetType().FullName, fsql =>
        {
            new AiKnowledgeEntityMappings().Apply(fsql);
            fsql.CodeFirst.SyncStructure<AiKnowledgeChunk>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeDocument>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeVectorTarget>();
        }), _dbPath, overwrite: true);
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false).Build();
        new AiKnowledgeEntityMappings().Apply(_fsql);
        _store = new BuiltInVectorStore(_fsql,
            Options.Create(new AiVectorStoreOptions { Provider = AiVectorStoreOptions.BuiltIn }),
            Options.Create(new AiRagOptions()),
            NullLogger<BuiltInVectorStore>.Instance);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 两万分段应分页扫描并只保留TopK且内存增量受限()
    {
        await SeedAsync(RowCount);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var before = GC.GetTotalMemory(true);

        var matches = await _store.SearchAsync("collection", new float[] { 1, 0 }, 10,
            new AiVectorFilter([KnowledgeId]));

        var delta = GC.GetTotalMemory(true) - before;

        // 20 000 行 / 2000 行每批 = 10 批满页 + 1 次收尾空批，证明确实按游标分页而不是一次拉全量。
        Assert.Equal(RowCount / BuiltInVectorStore.BatchSize + 1, _store.LastScanBatchCount);
        Assert.Equal(10, matches.Count);
        // 分数降序、ChunkId 升序：角度随 ChunkId 递增，故前 10 名就是 ChunkId 1..10。
        Assert.Equal(Enumerable.Range(1, 10).Select(id => (long)id), matches.Select(a => a.ChunkId));
        for (var i = 1; i < matches.Count; i++)
        {
            Assert.True(matches[i - 1].Score >= matches[i].Score);
        }

        Assert.Equal(ExpectedScore(0), matches[0].Score, 6);
        // 内存上界：单批 2000 行 + topK，与全量 20 000 行无关。
        Assert.True(delta < 64L * 1024 * 1024, $"托管内存增量 {delta} 字节超过 64MB 上界");
    }

    [Fact]
    public async Task 分数相同时应按ChunkId升序保留()
    {
        await SeedAsync(3, uniformVector: true);

        var matches = await _store.SearchAsync("collection", new float[] { 1, 0 }, 2,
            new AiVectorFilter([KnowledgeId]));

        Assert.Equal([1L, 2L], matches.Select(a => a.ChunkId));
        Assert.All(matches, match => Assert.Equal(1d, match.Score, 6));
    }

    [Fact]
    public async Task 非就绪文档与代次不符的分段应被过滤()
    {
        await SeedAsync(4);
        await _fsql.Update<AiKnowledgeDocument>()
            .Set(a => new AiKnowledgeDocument { Status = AiKnowledgeDocumentStatus.Processing })
            .Where(a => a.Id == DocumentId).ExecuteAffrowsAsync();

        Assert.Empty(await _store.SearchAsync("collection", new float[] { 1, 0 }, 10,
            new AiVectorFilter([KnowledgeId])));

        await _fsql.Update<AiKnowledgeDocument>()
            .Set(a => new AiKnowledgeDocument { Status = AiKnowledgeDocumentStatus.Ready })
            .Where(a => a.Id == DocumentId).ExecuteAffrowsAsync();

        // 代次过滤：请求声明代次 2，而分段与冻结目标都是代次 1。
        Assert.Empty(await _store.SearchAsync("collection", new float[] { 1, 0 }, 10,
            new AiVectorFilter([KnowledgeId], [DocumentId],
                new Dictionary<long, int> { [DocumentId] = 2 })));
    }

    [Fact]
    public async Task 查询维度与目标不符时应跳过且仅告警一次()
    {
        await SeedAsync(2);
        var logger = new CapturingLogger();
        var store = new BuiltInVectorStore(_fsql,
            Options.Create(new AiVectorStoreOptions { Provider = AiVectorStoreOptions.BuiltIn }),
            Options.Create(new AiRagOptions()), logger);

        Assert.Empty(await store.SearchAsync("collection", new float[] { 1, 0, 0 }, 10,
            new AiVectorFilter([KnowledgeId])));
        Assert.Contains(logger.Warnings, warning => warning.Contains("维度不一致", StringComparison.Ordinal));

        // 同一实例只提醒一次，避免每次检索都刷日志。
        await store.SearchAsync("collection", new float[] { 1, 0, 0 }, 10, new AiVectorFilter([KnowledgeId]));
        Assert.Single(logger.Warnings);
    }

    [Fact]
    public async Task 缺向量块应被过滤跳过而不引爆检索()
    {
        await SeedAsync(3);
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => new AiKnowledgeChunk
            {
                Vector = Array.Empty<byte>(),
                VectorStatus = AiKnowledgeChunkVectorStatus.SkippedBlocksBudget,
                VectorReasonCode = AiKnowledgeVectorReasonCodes.BlocksBudget,
                VectorDimension = 0
            })
            .Where(a => a.Id == 3).ExecuteAffrowsAsync();

        var matches = await _store.SearchAsync("collection", new float[] { 1, 0 }, 10,
            new AiVectorFilter([KnowledgeId]));

        Assert.Equal(2, matches.Count);
        Assert.DoesNotContain(matches, match => match.ChunkId == 3);
    }

    /// <summary>第 index 个分段（0 基）的期望余弦分数：角度 = index·π/(2·RowCount)，与查询向量 (1,0) 求余弦。</summary>
    private static double ExpectedScore(int index) => Math.Cos(index * Math.PI / (2d * RowCount));

    [Fact]
    public async Task 扫描量超过规模告警阈值时应记录一次告警并暴露扫描行数()
    {
        await SeedAsync(6);
        var logger = new CapturingLogger();
        var store = new BuiltInVectorStore(_fsql,
            Options.Create(new AiVectorStoreOptions { Provider = AiVectorStoreOptions.BuiltIn }),
            Options.Create(new AiRagOptions { BuiltInVectorScaleWarningChunks = 5 }),
            logger);

        await store.SearchAsync("collection", new float[] { 1, 0 }, 2, new AiVectorFilter([KnowledgeId]));

        Assert.Equal(6, store.LastScanChunkCount);
        var warning = Assert.Single(logger.Warnings);
        Assert.Contains("建议迁移到 PgVector 或 Qdrant", warning, StringComparison.Ordinal);

        // 同一实例只提醒一次，避免大库每次检索都刷日志。
        await store.SearchAsync("collection", new float[] { 1, 0 }, 2, new AiVectorFilter([KnowledgeId]));
        Assert.Single(logger.Warnings);
    }

    private sealed class CapturingLogger : ILogger<BuiltInVectorStore>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
            {
                Warnings.Add(formatter(state, exception));
            }
        }
    }

    private async Task SeedAsync(int count, bool uniformVector = false)
    {
        var document = AiKnowledgeDocument.Create(KnowledgeId, KnowledgeId + 1, "文件.txt", "text/plain", 10, 7,
            $"T{Guid.NewGuid():N}");
        document.Id = DocumentId;
        document.Status = AiKnowledgeDocumentStatus.Ready;
        document.VectorSyncStatus = AiKnowledgeVectorSyncStatus.Synced;
        document.PublishedTargetId = TargetId;
        document.ChunkCount = count;
        await _fsql.Insert(document).ExecuteAffrowsAsync();
        await _fsql.Insert(new AiKnowledgeVectorTarget
        {
            Id = TargetId,
            KnowledgeId = KnowledgeId,
            DocumentId = DocumentId,
            IndexGeneration = 1,
            Attempts = 1,
            Provider = AiVectorStoreOptions.BuiltIn,
            CollectionName = "collection",
            Dimension = 2,
            EmbeddingModelKey = "embedding"
        }).ExecuteAffrowsAsync();

        for (var offset = 0; offset < count; offset += InsertBatchSize)
        {
            var batch = new List<AiKnowledgeChunk>(InsertBatchSize);
            for (var index = offset; index < Math.Min(count, offset + InsertBatchSize); index++)
            {
                var chunk = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, index + 1, $"分段{index}", 3,
                    Bytes(index, uniformVector), 1, TargetId);
                chunk.Id = index + 1;
                batch.Add(chunk);
            }

            await _fsql.Insert(batch).ExecuteAffrowsAsync();
        }
    }

    private static byte[] Bytes(int index, bool uniform)
    {
        if (uniform)
        {
            return MemoryMarshal.AsBytes(new float[] { 1, 0 }.AsSpan()).ToArray();
        }

        var angle = index * Math.PI / (2d * RowCount);
        return MemoryMarshal.AsBytes(new[] { (float)Math.Cos(angle), (float)Math.Sin(angle) }.AsSpan()).ToArray();
    }
}
