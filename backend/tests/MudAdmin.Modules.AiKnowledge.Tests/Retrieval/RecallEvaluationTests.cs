using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

using FreeSql;
using MudAdmin.Persistence.FreeSql.Persistence;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.SharedKernel.Options;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

using MudAdmin.Modules.AiKnowledge.Tests.Testing;
namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// 离线召回评测基线。
/// <para>
/// <b>不是门禁</b>：默认跳过（避免脆弱），只有显式设置 <c>MUDADMIN_RECALL_EVAL=1</c> 才运行：
/// <code>MUDADMIN_RECALL_EVAL=1 dotnet test tests/MudAdmin.Modules.AiKnowledge.Tests --filter RecallEvaluationTests</code>
/// 首次运行会生成 <c>Fixtures/recall-baseline.json</c> 并失败提示审查；之后每次运行断言四项指标不低于基线。
/// </para>
/// <para>
/// <b>为什么不引 Ragas / LLM judge</b>：成本高且不确定性大，无法作为可重复的回归基线。
/// 这里用<b>确定性</b>的字符二元组哈希向量代替真实 embedding：同一份语料 + 同一个问题永远得到同一个分数，
/// 因此指标变化只可能来自检索链路本身的改动（查询改写、查询扩展、RRF 权重、后处理开关……）。
/// 它衡量的是<b>相对</b>收益，不是线上绝对召回率。
/// </para>
/// </summary>
public sealed class RecallEvaluationTests : IDisposable
{
    private const long KnowledgeId = 100;
    private const long OwnerId = 7;
    private const string ModelKey = "eval-embedding";
    private const string Collection = "eval-collection";
    private const int TopK = 5;

    /// <summary>固定语料：五个短文档 + 一个 20 章的长文档（长文档类别专门压 TopK 与相似块干扰）。</summary>
    private static readonly (string FileName, string[] Chunks)[] Corpus =
    [
        ("部署指南.md",
        [
            "部署前请先安装 .NET 10 SDK，并确认数据库连接串配置正确。",
            "Windows 服务部署需要以管理员身份运行安装脚本，服务端口默认 8080。",
            "Docker 部署使用官方镜像，通过环境变量注入连接串与向量库地址。"
        ]),
        ("权限模型.md",
        [
            "知识库采用资源级授权，支持用户、部门与角色三种授权主体。",
            "读取位用于检索与原文下载，编辑位用于维护文档，管理位用于授权配置。",
            "所有者天然拥有全部权限，部门数据范围作为查询位的兜底。"
        ]),
        ("分块策略.md",
        [
            "递归分块按段落与句子边界切分，是默认策略。",
            "语义分块依据句向量相似度在断点处切分，需要额外的句向量开销。",
            "层次分块按标题层级组织，面包屑写入前缀文本。",
            "父子分块以小块召回、以大块喂养上下文，引用仍指向子块。"
        ]),
        ("向量存储.md",
        [
            "PgVector 使用 HNSW 索引，维度超过上限时退化为精确扫描。",
            "Qdrant 集合的维度与距离必须与目标一致，否则建集合直接失败。",
            "内置向量存储仅用于小规模兜底，分段数超过上限时索引失败。"
        ]),
        ("检索链路.md",
        [
            "混合检索把向量召回与关键词召回的结果用 RRF 融合。",
            "重排模型不可用时整体降级为融合原顺序，不影响主链路。",
            "检索后处理依次执行去重、上下文预算与中间丢失重排。"
        ]),
        ("运维手册.md",
        [
            .. Enumerable.Range(1, 20)
                .Select(n => $"第{n}章 巡检项{n}：核对服务 svc-{n} 的健康检查接口与错误日志。")
        ])
    ];

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_recall_eval_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly AiKnowledgeRetriever _retriever;

    public RecallEvaluationTests()
    {
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false).Build();
        new AiKnowledgeEntityMappings().Apply(_fsql);
        _fsql.CodeFirst.SyncStructure<AiKnowledgeRow>();
        _fsql.CodeFirst.SyncStructure<AiKnowledgeDocument>();
        _fsql.CodeFirst.SyncStructure<AiKnowledgeChunk>();
        _fsql.CodeFirst.SyncStructure<AiKnowledgeVectorTarget>();
        _fsql.CodeFirst.SyncStructure<MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization.ResourceGrant>();
        new AiKnowledgeSearchIndexInitializer(_fsql, Options.Create(new AiRagOptions()),
            NullLogger<AiKnowledgeSearchIndexInitializer>.Instance).EnsureAsync().GetAwaiter().GetResult();

        _retriever = BuildRetriever();
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public void 评测集每条期望关键词都应命中固定语料()
    {
        var cases = LoadDataset();
        var corpus = Corpus.SelectMany(document => document.Chunks).ToArray();

        Assert.True(cases.Count >= 30, $"评测集至少 30 条，当前 {cases.Count} 条");
        Assert.All(cases, testCase =>
        {
            // 语料改动后若忘了同步期望关键词，这条会立刻红——否则指标下滑会被误读成"检索变差"。
            Assert.Contains(corpus, chunk => chunk.Contains(testCase.ExpectedKeyword, StringComparison.Ordinal));
            Assert.False(string.IsNullOrWhiteSpace(testCase.Category));
        });
    }

    [SkippableFact]
    public async Task 离线召回指标不应低于基线()
    {
        // 本地调参工具，不进 CI 门禁（原因见类型注释）；语料与期望关键词的一致性由上一条用例守住。
        Skip.IfNot(Environment.GetEnvironmentVariable("MUDADMIN_RECALL_EVAL") == "1",
            "未设置 MUDADMIN_RECALL_EVAL=1，跳过离线召回指标验证");

        await SeedAsync();
        var cases = LoadDataset();

        var (current, misses) = await EvaluateAsync(_retriever, cases, rerankModelKey: null);

        var path = Path.Combine(FixturesDirectory(), BaselineFile);
        if (!File.Exists(path))
        {
            File.WriteAllText(path, JsonSerializer.Serialize(current, JsonOptions), Encoding.UTF8);
            Assert.Fail($"召回基线缺失，已生成 {path}；请审查后提交，再重跑本用例。");
        }

        var baseline = JsonSerializer.Deserialize<RecallBaseline>(await File.ReadAllTextAsync(path, Encoding.UTF8))
                       ?? throw new InvalidOperationException("召回基线解析失败");
        var report = $"当前 Recall@1={current.RecallAt1} Recall@3={current.RecallAt3} "
                     + $"Recall@5={current.RecallAt5} MRR={current.Mrr}；基线 "
                     + $"Recall@1={baseline.RecallAt1} Recall@3={baseline.RecallAt3} "
                     + $"Recall@5={baseline.RecallAt5} MRR={baseline.Mrr}"
                     + (misses.Count == 0 ? string.Empty : "\n未命中：" + string.Join("\n  ", misses));

        Assert.True(current.RecallAt1 >= baseline.RecallAt1
                    && current.RecallAt3 >= baseline.RecallAt3
                    && current.RecallAt5 >= baseline.RecallAt5
                    && current.Mrr >= baseline.Mrr,
            "离线召回指标低于基线：\n" + report);
    }

    /// <summary>
    /// 迭代 C（PRD-20 §4.4.1）：默认融合改为加权求和后，保留的 RRF 回退路径必须仍能复现改造前基线，
    /// 否则"可回退"只是配置项而不是能力。
    /// </summary>
    [SkippableFact]
    public async Task RRF回退路径应保持改造前的召回指标()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("MUDADMIN_RECALL_EVAL") == "1",
            "未设置 MUDADMIN_RECALL_EVAL=1，跳过离线召回指标验证");

        await SeedAsync();
        var cases = LoadDataset();
        var retriever = BuildRetriever(fusionMode: AiRagOptions.FusionModeRrf);

        var (current, misses) = await EvaluateAsync(retriever, cases, rerankModelKey: null);

        // 回退路径与默认口径共用同一份基线：低于基线说明 Rrf 分支已与当前检索链路脱节。
        var baseline = JsonSerializer.Deserialize<RecallBaseline>(
                           await File.ReadAllTextAsync(Path.Combine(FixturesDirectory(), BaselineFile),
                               Encoding.UTF8))
                       ?? throw new InvalidOperationException("召回基线解析失败");
        var report = $"当前 Recall@1={current.RecallAt1} Recall@3={current.RecallAt3} "
                     + $"Recall@5={current.RecallAt5} MRR={current.Mrr}；基线 "
                     + $"Recall@1={baseline.RecallAt1} Recall@3={baseline.RecallAt3} "
                     + $"Recall@5={baseline.RecallAt5} MRR={baseline.Mrr}"
                     + (misses.Count == 0 ? string.Empty : "\n未命中：" + string.Join("\n  ", misses));
        Assert.True(current.RecallAt1 >= baseline.RecallAt1
                    && current.RecallAt3 >= baseline.RecallAt3
                    && current.RecallAt5 >= baseline.RecallAt5
                    && current.Mrr >= baseline.Mrr,
            "RRF 回退路径指标低于基线：\n" + report);
    }

    /// <summary>
    /// FIX-05：同一评测集分别以「不重排 / proxy 重排」跑两组指标，写出对照报告。
    /// <b>非门禁</b>：proxy 与真实交叉编码器不等价，只用于观察重排管线的相对增益，不做高低断言。
    /// </summary>
    [Fact]
    public async Task 重排代理组应输出对照报告()
    {
        if (Environment.GetEnvironmentVariable("MUDADMIN_RECALL_EVAL") != "1")
        {
            return;
        }

        await SeedAsync();
        var cases = LoadDataset();
        var (withoutRerank, _) = await EvaluateAsync(_retriever, cases, rerankModelKey: null);
        var proxyRetriever = BuildRetriever(rerankEnabled: true, rerank: new ProxyRerankClient());
        var (withProxyRerank, _) = await EvaluateAsync(proxyRetriever, cases, ProxyRerankKey);

        Assert.Equal(cases.Count, withoutRerank.Queries);
        Assert.Equal(cases.Count, withProxyRerank.Queries);
        var report = new RerankEvalReport(cases.Count, withoutRerank, withProxyRerank,
            "proxy rerank = 查询/候选二元组重叠计数 + 位置惩罚；仅衡量相对增益，不代表线上绝对收益");
        var path = Path.Combine(FixturesDirectory(), RerankReportFile);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(report, JsonOptions), Encoding.UTF8);
        Assert.True(File.Exists(path), $"重排对照报告未落盘：{path}");
    }

    /// <summary>逐条评测：命中期望关键词（可指定 ChunkNo）的首个引用位置 → Recall@K 与 MRR。</summary>
    private static async Task<(RecallBaseline Metrics, List<string> Misses)> EvaluateAsync(
        AiKnowledgeRetriever retriever, IReadOnlyList<EvalCase> cases, string? rerankModelKey)
    {
        var hits = new int[TopK + 1];
        var reciprocalSum = 0d;
        var misses = new List<string>();
        foreach (var testCase in cases)
        {
            var result = await retriever.RetrieveAsync(new AiKnowledgeRetrievalRequest(
                OwnerId, 100, 200, testCase.Question, [KnowledgeId],
                new AiAgentKnowledgeConfig(Threshold: 0, TopK: TopK, RerankModelKey: rerankModelKey), 200_000)
            {
                AlternativeQueries = testCase.Variants
            }, CancellationToken.None);

            var rank = 0;
            for (var index = 0; index < result.Citations.Count; index++)
            {
                var citation = result.Citations[index];
                if (!citation.Snippet.Contains(testCase.ExpectedKeyword, StringComparison.Ordinal))
                {
                    continue;
                }
                if (testCase.ExpectedChunkNo is { } chunkNo && citation.ChunkNo != chunkNo)
                {
                    continue;
                }
                rank = index + 1;
                break;
            }

            if (rank == 0)
            {
                misses.Add($"{testCase.Category}｜{testCase.Question}（期望 {testCase.ExpectedKeyword}）");
                continue;
            }
            reciprocalSum += 1d / rank;
            for (var k = rank; k <= TopK; k++)
            {
                hits[k]++;
            }
        }

        var current = new RecallBaseline(
            cases.Count,
            Round(hits[1] / (double)cases.Count),
            Round(hits[3] / (double)cases.Count),
            Round(hits[5] / (double)cases.Count),
            Round(reciprocalSum / cases.Count));
        return (current, misses);
    }

    private const string BaselineFile = "recall-baseline.json";
    private const string RerankReportFile = "rerank-eval-report.json";
    private const string ProxyRerankKey = "rerank-proxy";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static double Round(double value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);

    private static string FixturesDirectory([CallerFilePath] string sourceFile = "")
        => Path.Combine(Path.GetDirectoryName(sourceFile)!, "Fixtures");

    private static List<EvalCase> LoadDataset()
    {
        var path = Path.Combine(FixturesDirectory(), "recall-dataset.csv");
        var lines = File.ReadAllLines(path, Encoding.UTF8)
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToArray();
        var cases = new List<EvalCase>(lines.Length);
        // 首行是表头：问题,期望关键词,期望ChunkNo,扩展变体,类别
        foreach (var line in lines.Skip(1))
        {
            var columns = line.Split(',');
            Assert.True(columns.Length >= 5, $"评测集行格式错误：{line}");
            var variants = columns[3].Length == 0
                ? []
                : columns[3].Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            cases.Add(new EvalCase(columns[0], columns[1],
                columns[2].Length == 0 ? null : int.Parse(columns[2], CultureInfo.InvariantCulture),
                variants, columns[4]));
        }

        return cases;
    }

    private AiKnowledgeRetriever BuildRetriever(bool rerankEnabled = false, IRerankClient? rerank = null,
        string? fusionMode = null)
    {
        var options = new AiRagOptions
        {
            // 评测要覆盖两路召回与融合（默认加权求和）；后处理只保留"不改变候选集合"的开关，
            // 避免把召回指标和排序策略混在一起。
            HybridSearchEnabled = true,
            FusionMode = fusionMode ?? AiRagOptions.FusionModeWeightedSum,
            RerankEnabled = rerankEnabled,
            EnableRedundancyFilter = false,
            EnableMmr = false,
            EnableLostInMiddle = false,
            MaxContextTokens = 0,
            RetrievalTimeoutSeconds = 120
        };
        var catalog = Substitute.For<IAiKnowledgeCatalog>();
        catalog.GetHealthAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiKnowledgeHealth>>([]));
        var models = Substitute.For<IAiModelCatalog>();
        models.ListAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new AiModelCatalogItem(1, ModelKey, ModelKey, AiModelTypes.Embedding, false, true, 60,
                HashingEmbedding.Dimension)]);
        var currentUser = new FixedAiUser(OwnerId);
        var accessGuard = AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser);
        var repository = new AiKnowledgeRepository(_fsql, TimeProvider.System, currentUser, accessGuard,
            Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(options),
            NullLogger<AiKnowledgeRepository>.Instance);
        var resolver = Substitute.For<IAiVectorStoreResolver>();
        resolver.ResolveAsync(Arg.Any<AiVectorTargetSnapshot>(), Arg.Any<CancellationToken>())
            .Returns(new BuiltInVectorStore(_fsql,
                Options.Create(new AiVectorStoreOptions { Provider = AiVectorStoreOptions.BuiltIn })));
        return new AiKnowledgeRetriever(repository, catalog, models, new HashingEmbeddingClient(),
            rerank ?? Substitute.For<IRerankClient>(),
            resolver, accessGuard, Options.Create(options),
            NullLogger<AiKnowledgeRetriever>.Instance, currentUser);
    }

    private async Task SeedAsync()
    {
        var knowledge = AiKnowledgeRow.Create("离线评测知识库", null, ModelKey, OwnerId, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        await _fsql.Insert(knowledge).ExecuteAffrowsAsync();

        var documentId = 200L;
        var targetId = 400L;
        var chunkId = 1000L;
        foreach (var (fileName, chunks) in Corpus)
        {
            // 直传文档（SourceDocumentId 为 NULL）现在可以在同一知识库下并存；
            // 这条播种本身就是回归：唯一索引 uk_ai_knowledge_document_source 不得再把多篇直传文档判成重复。
            var document = AiKnowledgeDocument.Create(KnowledgeId, documentId + 1, fileName, "text/markdown", 10,
                OwnerId, $"T{Guid.NewGuid():N}");
            document.Id = documentId;
            document.Status = AiKnowledgeDocumentStatus.Ready;
            document.VectorSyncStatus = AiKnowledgeVectorSyncStatus.Synced;
            document.PublishedTargetId = targetId;
            document.ChunkCount = chunks.Length;
            await _fsql.Insert(document).ExecuteAffrowsAsync();
            await _fsql.Insert(new AiKnowledgeVectorTarget
            {
                Id = targetId,
                KnowledgeId = KnowledgeId,
                DocumentId = documentId,
                IndexGeneration = 1,
                Attempts = 1,
                Provider = AiVectorStoreOptions.BuiltIn,
                CollectionName = Collection,
                Dimension = HashingEmbedding.Dimension,
                EmbeddingModelKey = ModelKey
            }).ExecuteAffrowsAsync();

            var entities = chunks.Select((content, index) =>
            {
                var entity = AiKnowledgeChunk.Create(documentId, KnowledgeId, index + 1, content, 8,
                    Bytes(HashingEmbedding.Embed(content)), 1, targetId);
                entity.Id = chunkId++;
                return entity;
            }).ToArray();
            await _fsql.Insert(entities).ExecuteAffrowsAsync();

            documentId++;
            targetId++;
        }
    }

    private static byte[] Bytes(float[] vector) => MemoryMarshal.AsBytes(vector.AsSpan()).ToArray();

    private sealed record EvalCase(string Question, string ExpectedKeyword, int? ExpectedChunkNo,
        IReadOnlyList<string> Variants, string Category);

    private sealed record RecallBaseline(int Queries, double RecallAt1, double RecallAt3, double RecallAt5,
        double Mrr);

    private sealed record RerankEvalReport(int Queries, RecallBaseline WithoutRerank, RecallBaseline WithProxyRerank,
        string Note);

    /// <summary>
    /// 确定性字符二元组哈希向量：单字与相邻二元组各投一票到 96 维桶，再做 L2 归一化。
    /// 中文无空格分词，二元组是最省事且可重复的近似；它不是语义向量，但足以区分本评测语料。
    /// </summary>
    private static class HashingEmbedding
    {
        public const int Dimension = 96;

        public static float[] Embed(string text)
        {
            var vector = new float[Dimension];
            for (var index = 0; index < text.Length; index++)
            {
                Accumulate(vector, text[index]);
                if (index + 1 < text.Length)
                {
                    Accumulate(vector, text[index], text[index + 1]);
                }
            }

            var norm = MathF.Sqrt(vector.Sum(value => value * value));
            if (norm > 0)
            {
                for (var index = 0; index < vector.Length; index++)
                {
                    vector[index] /= norm;
                }
            }

            return vector;
        }

        private static void Accumulate(float[] vector, char first, char second = '\0')
        {
            var hash = second == '\0' ? first : (first * 397) ^ second;
            vector[(int)((uint)hash % Dimension)] += 1f;
        }
    }

    private sealed class HashingEmbeddingClient : IEmbeddingClient
    {
        public Task<AiEmbeddingResult> EmbedAsync(string modelKey, IReadOnlyList<string> inputs,
            CancellationToken ct = default)
            => Task.FromResult(new AiEmbeddingResult(modelKey, HashingEmbedding.Dimension,
                inputs.Select(text => (ReadOnlyMemory<float>)HashingEmbedding.Embed(text)).ToArray()));
    }

    /// <summary>
    /// 确定性 proxy 重排：查询与候选的字符二元组重叠计数 + 位置惩罚。
    /// 模拟交叉编码器「逐对精细匹配」相对哈希 bi-encoder 的区分度增益；不引真实模型、不联网。
    /// </summary>
    private sealed class ProxyRerankClient : IRerankClient
    {
        public Task<AiRerankResult> RerankAsync(string modelKey, string query, IReadOnlyList<string> documents,
            int topN, CancellationToken ct = default)
        {
            var queryGrams = Grams(query);
            var items = documents
                .Select((document, index) =>
                {
                    var overlap = queryGrams.Count(gram => Grams(document).Contains(gram));
                    // 位置惩罚：完全并列时保留融合顺序的微弱先验，保证评测结果可重复。
                    return new AiRerankItem(index, overlap / (1d + index * 0.01));
                })
                .OrderByDescending(item => item.Score)
                .ThenBy(item => item.Index)
                .Take(Math.Max(0, topN))
                .ToArray();
            return Task.FromResult(new AiRerankResult(items));
        }

        private static HashSet<int> Grams(string text)
        {
            var grams = new HashSet<int>();
            for (var index = 0; index + 1 < text.Length; index++)
            {
                grams.Add((text[index] * 397) ^ text[index + 1]);
            }
            return grams;
        }
    }
}
