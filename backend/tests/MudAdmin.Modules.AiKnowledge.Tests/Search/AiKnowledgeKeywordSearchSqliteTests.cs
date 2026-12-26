using System.Runtime.InteropServices;

using FreeSql;
using MudAdmin.Persistence.FreeSql.Persistence;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.Persistence.Search;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Search;

public sealed class AiKnowledgeKeywordSearchSqliteTests : IDisposable
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const long TargetId = 400;

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(),
        $"mudadmin_ai_keyword_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public AiKnowledgeKeywordSearchSqliteTests()
    {
        File.Copy(SqliteSchemaTemplate.Get(GetType().FullName, fsql =>
        {
            new AiKnowledgeEntityMappings().Apply(fsql);
            fsql.CodeFirst.SyncStructure<AiKnowledgeBase>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeDocument>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeChunk>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeVectorTarget>();
        }), _dbPath, overwrite: true);
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false).Build();
        new AiKnowledgeEntityMappings().Apply(_fsql);
        new AiKnowledgeSearchIndexInitializer(_fsql, Options.Create(new AiRagOptions()),
            NullLogger<AiKnowledgeSearchIndexInitializer>.Instance).EnsureAsync().GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task Sqlite全文索引应直接命中且不触发LIKE回退()
    {
        await SeedReadyDocumentAsync();
        var logger = new CapturingLogger();
        var terms = AiKnowledgeKeywordSearch.FullTextTerms("知识库权限");

        var readerRows = await Search(logger: logger).ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize("知识库权限"), 10, "知识库权限");
        var ftsRows = await new SqliteFtsKeywordSearchDialect()
            .SearchAsync(_fsql, [KnowledgeId], terms, 10, null, CancellationToken.None);

        Assert.Equal([300L], readerRows.Select(a => a.ChunkId));
        Assert.Equal([300L], ftsRows.Select(a => a.ChunkId));
        Assert.Empty(logger.Warnings);
    }

    [Fact]
    public async Task Sqlite全文索引应命中中文短语并排除无关分段()
    {
        await SeedReadyDocumentAsync();
        var search = Search();

        var rows = await search.ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize("知识库权限"), 10, "知识库权限");

        Assert.Equal([300L], rows.Select(a => a.ChunkId));
    }

    [Fact]
    public async Task Sqlite全文索引应支持英文与数字查询()
    {
        await SeedReadyDocumentAsync();
        var search = Search();

        var rows = await search.ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize("MudAdmin 2026"), 10, "MudAdmin 2026");

        Assert.Equal([301L], rows.Select(a => a.ChunkId));
    }

    [Fact]
    public async Task 隐藏父行不应进入关键词召回()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.IsVisible, false)
            .Where(a => a.Id == 300).ExecuteAffrowsAsync();

        var fullText = await Search().ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize("知识库权限"), 10, "知识库权限");
        var like = await Search(new AiRagOptions { HybridSearchMode = AiRagOptions.HybridSearchModeLike })
            .ListKeywordChunksAsync([KnowledgeId],
                AiKnowledgeKeywordSearch.Tokenize("知识库权限"), 10, "知识库权限");

        Assert.Empty(fullText);
        Assert.Empty(like);
    }

    [Fact]
    public async Task 分段内容更新应通过触发器同步全文索引()
    {
        await SeedReadyDocumentAsync();
        var search = Search();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.Content, "完全无关的内容")
            .Where(a => a.Id == 300).ExecuteAffrowsAsync();

        var rows = await search.ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize("知识库权限"), 10, "知识库权限");

        Assert.Empty(rows);
    }

    [Fact]
    public async Task 关键词字段应被全文索引命中()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.Content, "无关内容")
            .Where(a => a.Id == 300).ExecuteAffrowsAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.Keywords, "知识库权限")
            .Where(a => a.Id == 301).ExecuteAffrowsAsync();

        var rows = await Search().ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize("知识库权限"), 10, "知识库权限");

        Assert.Equal([301L], rows.Select(a => a.ChunkId));
    }

    [Fact]
    public async Task 问题字段应被LIKE回退命中()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.Content, "无关内容")
            .Where(a => a.Id == 300).ExecuteAffrowsAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.Questions, "如何使用知识库权限")
            .Where(a => a.Id == 301).ExecuteAffrowsAsync();
        await DropFullTextIndexAsync();

        var rows = await Search().ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize("知识库权限"), 10, "知识库权限");

        Assert.Equal([301L], rows.Select(a => a.ChunkId));
    }

    [Fact]
    public async Task 增强字段更新应通过触发器同步全文索引()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.Content, "无关内容")
            .Where(a => a.Id == 300).ExecuteAffrowsAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.Keywords, "知识库权限")
            .Where(a => a.Id == 301).ExecuteAffrowsAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.Keywords, "其他关键词")
            .Where(a => a.Id == 301).ExecuteAffrowsAsync();

        var rows = await Search().ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize("知识库权限"), 10, "知识库权限");

        Assert.Empty(rows);
    }

    [Fact]
    public async Task 关闭全文模式或索引缺失时应回退LIKE()
    {
        await SeedReadyDocumentAsync();
        await DropFullTextIndexAsync();
        var tokens = AiKnowledgeKeywordSearch.Tokenize("知识库权限");

        var likeSearch = Search(new AiRagOptions
        {
            HybridSearchMode = AiRagOptions.HybridSearchModeLike
        });
        var autoSearch = Search();

        Assert.Equal([300L],
            (await likeSearch.ListKeywordChunksAsync([KnowledgeId], tokens, 10, "知识库权限"))
            .Select(a => a.ChunkId));
        Assert.Equal([300L],
            (await autoSearch.ListKeywordChunksAsync([KnowledgeId], tokens, 10, "知识库权限"))
            .Select(a => a.ChunkId));
    }

    [Fact]
    public async Task 短查询应回退LIKE且不依赖全文索引()
    {
        await SeedReadyDocumentAsync();
        await DropFullTextIndexAsync();
        var search = Search();

        var rows = await search.ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize("权限"), 10, "权限");

        Assert.Equal([300L], rows.Select(a => a.ChunkId));
    }

    [Fact]
    public async Task 全文索引零命中且长查询尾部检索词应回退LIKE()
    {
        await SeedReadyDocumentAsync();
        var query = "两个通道的排序结果怎么合并";
        var chunk = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, 3, "混合检索把两路结果用 RRF 融合。", 8,
            Bytes(0, 1), 1, TargetId);
        chunk.Id = 302L;
        await _fsql.Insert(chunk).ExecuteAffrowsAsync();

        // 该同义问题的三元组与语料没有交集，全文索引必然零命中。
        var ftsRows = await new SqliteFtsKeywordSearchDialect().SearchAsync(_fsql, [KnowledgeId],
            AiKnowledgeKeywordSearch.FullTextTerms(query), 10, null, CancellationToken.None);
        Assert.Empty(ftsRows);
        var tokens = AiKnowledgeKeywordSearch.Tokenize(query);
        Assert.Contains("结果", tokens);

        var rows = await Search().ListKeywordChunksAsync([KnowledgeId], tokens, 10, query);

        Assert.Contains(rows, a => a.ChunkId == 302L);
    }

    [Fact]
    public async Task 全文索引零命中回退LIKE时应写入fallback标记与计数()
    {
        await SeedReadyDocumentAsync();
        var query = "两个通道的排序结果怎么合并";
        using var recorder = new AiKnowledgeMetricsRecorder();
        var trace = new RetrievalTraceCollector();

        var rows = await Search().ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize(query), 10, query, trace: trace);

        // 语料不含该同义问题的任何检索词：全文零命中 → LIKE 兜底仍无候选，但降级必须可见。
        Assert.Empty(rows);
        var stage = Assert.Single(trace.Build().Stages,
            item => item.Stage == "keyword_channel_fallback");
        Assert.Equal("like", stage.Note);
        Assert.Contains(recorder.Counters,
            sample => sample.Instrument == "retrieval.keyword.search.count"
                      && sample.Tags == "channel=fulltext" && sample.Value == 1);
        Assert.Contains(recorder.Counters,
            sample => sample.Instrument == "retrieval.keyword.like_fallback.count"
                      && sample.Tags == "reason=zero_hit" && sample.Value == 1);
    }

    [Fact]
    public async Task 检索词应按可配置上限截断后交给方言()
    {
        await SeedReadyDocumentAsync();
        var rag = new AiRagOptions { HybridSearchTermLimit = 3 };
        var dialect = new RecordingFtsDialect();
        var search = new AiKnowledgeKeywordSearchReader(_fsql,
            [dialect, new LikeKeywordSearchDialect()], Options.Create(rag),
            new AiKeywordQueryNormalizer(Options.Create(rag)),
            NullLogger<AiKnowledgeKeywordSearchReader>.Instance);

        await search.ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize("知识库权限说明"), 10, "知识库权限说明");

        var expected = AiKnowledgeKeywordSearch.FullTextTerms("知识库权限说明").Take(3).ToArray();
        Assert.Equal(expected, dialect.LastTerms);
    }

    [Fact]
    public async Task LIKE回退超时应返回空并记录timeout原因()
    {
        await SeedReadyDocumentAsync();
        var rag = new AiRagOptions { HybridSearchLikeFallbackTimeoutSeconds = 1 };
        var logger = new CapturingLogger();
        var search = new AiKnowledgeKeywordSearchReader(_fsql,
            [new SqliteFtsKeywordSearchDialect(), new StallingLikeDialect()], Options.Create(rag),
            new AiKeywordQueryNormalizer(Options.Create(rag)), logger);
        var before = AiKnowledgeMetrics.KeywordLikeFallbackCountValue;

        // 「权限」只有二元组、抽不出 trigram，必然走 LIKE 回退；回退方言挂起直到超时取消。
        var rows = await search.ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize("权限"), 10, "权限");

        Assert.Empty(rows);
        Assert.True(AiKnowledgeMetrics.KeywordLikeFallbackCountValue > before);
        var warning = Assert.Single(logger.Warnings);
        Assert.Contains("超时", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 词项统计应只覆盖可见已发布块并按块去重()
    {
        await SeedReadyDocumentAsync();

        var stats = await Search().GetTermStatisticsAsync([KnowledgeId],
            ["知识库", "mudadmin", "不存在"]);

        Assert.Equal(2, stats.TotalChunks);
        Assert.Equal(1, stats.DocumentFrequency["知识库"]);
        Assert.Equal(1, stats.DocumentFrequency["mudadmin"]);
        Assert.Equal(0, stats.DocumentFrequency["不存在"]);
    }

    [Fact]
    public async Task 隐藏块与未就绪文档不应进入词项统计()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.IsVisible, false)
            .Where(a => a.Id == 300).ExecuteAffrowsAsync();

        var stats = await Search().GetTermStatisticsAsync([KnowledgeId], ["知识库"]);

        Assert.Equal(1, stats.TotalChunks);
        Assert.Equal(0, stats.DocumentFrequency["知识库"]);
    }

    [Fact]
    public async Task 统计规模超阈值时应跳过逐词项扫描但保留总数()
    {
        await SeedReadyDocumentAsync();
        var options = new AiRagOptions();
        options.KeywordScoring.MaxStatisticsChunks = 1;

        var stats = await Search(options).GetTermStatisticsAsync([KnowledgeId], ["知识库"]);

        Assert.Equal(2, stats.TotalChunks);
        Assert.Empty(stats.DocumentFrequency);
    }

    private AiKnowledgeKeywordSearchReader Search(AiRagOptions? options = null,
        ILogger<AiKnowledgeKeywordSearchReader>? logger = null)
    {
        var rag = options ?? new AiRagOptions();
        return new(_fsql, [new SqliteFtsKeywordSearchDialect(), new LikeKeywordSearchDialect()],
            Options.Create(rag), new AiKeywordQueryNormalizer(Options.Create(rag)),
            logger ?? NullLogger<AiKnowledgeKeywordSearchReader>.Instance);
    }

    private async Task DropFullTextIndexAsync()
    {
        await _fsql.Ado.ExecuteNonQueryAsync("DROP TRIGGER IF EXISTS ai_knowledge_chunk_fts_ai");
        await _fsql.Ado.ExecuteNonQueryAsync("DROP TRIGGER IF EXISTS ai_knowledge_chunk_fts_ad");
        await _fsql.Ado.ExecuteNonQueryAsync("DROP TRIGGER IF EXISTS ai_knowledge_chunk_fts_au");
        await _fsql.Ado.ExecuteNonQueryAsync("DROP TABLE IF EXISTS ai_knowledge_chunk_fts");
    }

    private async Task SeedReadyDocumentAsync()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", 7, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        await _fsql.Insert(knowledge).ExecuteAffrowsAsync();
        var document = AiKnowledgeDocument.Create(KnowledgeId, KnowledgeId + 1, "文件.txt", "text/plain", 10, 7,
            $"T{Guid.NewGuid():N}");
        document.Id = DocumentId;
        document.Status = AiKnowledgeDocumentStatus.Ready;
        document.VectorSyncStatus = AiKnowledgeVectorSyncStatus.Synced;
        document.PublishedTargetId = TargetId;
        document.ChunkCount = 2;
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
        var first = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, 1, "知识库权限说明", 3,
            Bytes(1, 0), 1, TargetId);
        var second = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, 2, "MudAdmin 2026 版本说明", 3,
            Bytes(0, 1), 1, TargetId);
        first.Id = 300;
        second.Id = 301;
        await _fsql.Insert(new[] { first, second }).ExecuteAffrowsAsync();
    }

    private static byte[] Bytes(float x, float y)
        => MemoryMarshal.AsBytes(new float[] { x, y }.AsSpan()).ToArray();

    private sealed class CapturingLogger : ILogger<AiKnowledgeKeywordSearchReader>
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

    /// <summary>记录方言实际收到的检索词，用于断言上限截断发生在 Reader 而非某个方言。</summary>
    private sealed class RecordingFtsDialect : IAiKnowledgeKeywordSearchDialect
    {
        public IReadOnlyList<string> LastTerms { get; private set; } = [];

        public string Mode => AiRagOptions.HybridSearchModeSqliteFts;

        public bool Supports(DataType dataType) => dataType == DataType.Sqlite;

        public Task<IReadOnlyList<AiKnowledgeKeywordChunk>> SearchAsync(IFreeSql fsql,
            IReadOnlyList<long> knowledgeIds, IReadOnlyList<string> terms, int limit,
            IReadOnlyList<long>? documentIds, CancellationToken ct)
        {
            LastTerms = terms;
            return Task.FromResult<IReadOnlyList<AiKnowledgeKeywordChunk>>([]);
        }
    }

    /// <summary>直到取消才返回的 LIKE 方言：确定性触发回退超时分支。</summary>
    private sealed class StallingLikeDialect : IAiKnowledgeKeywordSearchDialect
    {
        public string Mode => AiRagOptions.HybridSearchModeLike;

        public bool Supports(DataType dataType) => true;

        public async Task<IReadOnlyList<AiKnowledgeKeywordChunk>> SearchAsync(IFreeSql fsql,
            IReadOnlyList<long> knowledgeIds, IReadOnlyList<string> terms, int limit,
            IReadOnlyList<long>? documentIds, CancellationToken ct)
        {
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);
            return [];
        }
    }
}
