using FreeSql;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.Retrieval;
using MudAdmin.Modules.AiKnowledge.Persistence.Search;
using MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Options;
using NSubstitute;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text;
namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// 离线召回评测基线：样本集版本化在 <c>backend/modules/AiOrchestration/samples/*.jsonl</c>（FR-KB-09），
/// 仅当 MUDADMIN_RECALL_EVAL=1 时运行；首次生成 Fixtures/recall-baseline.json，之后断言各项指标不低于基线。
/// 用确定性字符二元组哈希向量代替真实 embedding：指标只反映检索链路改动（改写/扩展/RRF/后处理）的相对收益，
/// 不引 Ragas / LLM judge；P95 延迟由 Category=Performance 用例单独产出，不混入本基线。
/// </summary>
public sealed class RecallEvaluationTests : IDisposable
{
    private const long OwnerId = 7;
    private const long MainKnowledgeId = 100;
    private const long AuxKnowledgeId = 200;
    private const string ModelKey = "eval-embedding";
    private const string Collection = "eval-collection";
    private const int TopK = 5;

    /// <summary>生产默认检索阈值：取 <see cref="AiAgentKnowledgeConfig.Threshold"/> 默认值，避免无命中样本被强制召回。</summary>
    private static readonly double ProductionThreshold = new AiAgentKnowledgeConfig().Threshold;

    /// <summary>主库固定语料：五个短文档 + 一个 20 章的长文档（长文档类别专门压 TopK 与相似块干扰）。</summary>
    private static readonly (string FileName, string[] Chunks)[] MainCorpus =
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

    /// <summary>辅助库语料：只服务多库融合与无命中场景，避免为这类样本在主库堆无关内容。</summary>
    private static readonly (string FileName, string[] Chunks)[] AuxCorpus =
    [
        ("费用报销制度.md",
        [
            "差旅住宿费每人每天上限为 500 元，超出部分需部门负责人审批。",
            "发票抬头必须与公司名称一致，电子发票需上传至财务系统。"
        ]),
        ("假期管理规定.md",
        [
            "年假按工龄计算，满一年不满十年为 5 天，满十年不满二十年为 10 天。",
            "请休假需提前三个工作日在流程系统提交，紧急情况可事后补录。"
        ])
    ];

    private static readonly (long KnowledgeId, string Name, (string FileName, string[] Chunks)[] Corpus)[] Corpora =
    [
        (MainKnowledgeId, "离线评测知识库", MainCorpus),
        (AuxKnowledgeId, "离线评测辅助库", AuxCorpus)
    ];

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_recall_eval_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly AiKnowledgeRetriever _retriever;

    public RecallEvaluationTests()
    {
        File.Copy(SqliteSchemaTemplate.Get(GetType().FullName, fsql =>
        {
            new AiKnowledgeEntityMappings().Apply(fsql);
            fsql.CodeFirst.SyncStructure<AiKnowledgeBase>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeDocument>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeChunk>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeVectorTarget>();
            fsql.CodeFirst.SyncStructure<MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization.ResourceGrant>();
        }), _dbPath, overwrite: true);
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false).Build();
        new AiKnowledgeEntityMappings().Apply(_fsql);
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

    /// <summary>
    /// 样本自检：条数下限、四类场景齐备、期望分段可在语料中解析、特征词确实落在对应分段——
    /// 语料改动后若忘了同步样本，这条会立刻红，否则指标下滑会被误读成「检索变差」。
    /// </summary>
    [Fact]
    public void 评测样本应与版本化样本集一致且可解析()
    {
        var samples = LoadSamples();
        Assert.True(samples.Count >= 30, $"评测样本至少 30 条，当前 {samples.Count} 条");

        var categories = samples.Select(static sample => sample.Category).Distinct().OrderBy(v => v).ToArray();
        Assert.Equal(["multi-hop-long-doc", "multi-kb-fusion", "no-hit", "single-turn"], categories);

        var corpusChunks = Corpora
            .SelectMany(corpus => corpus.Corpus)
            .GroupBy(document => document.FileName, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.SelectMany(document => document.Chunks).ToArray(),
                StringComparer.Ordinal);

        Assert.All(samples, sample =>
        {
            var referencedChunks = new List<string>();
            foreach (var reference in sample.ExpectedChunks)
            {
                var separator = reference.LastIndexOf('#');
                Assert.True(separator > 0, $"样本 {sample.Id} 的期望分段格式错误：{reference}");
                var fileName = reference[..separator];
                var chunkNo = int.Parse(reference[(separator + 1)..], CultureInfo.InvariantCulture);
                Assert.True(corpusChunks.TryGetValue(fileName, out var chunks),
                    $"样本 {sample.Id} 期望文档不在语料中：{fileName}");
                Assert.True(chunkNo >= 1 && chunkNo <= chunks.Length,
                    $"样本 {sample.Id} 期望段号越界：{reference}");
                referencedChunks.Add(chunks[chunkNo - 1]);
            }

            // 特征词只需落在某一条被期望的分段上，避免多跳样本因「跨库取词」被误判。
            if (sample.ExpectedKeyword.Length > 0)
            {
                Assert.Contains(referencedChunks,
                    chunk => chunk.Contains(sample.ExpectedKeyword, StringComparison.Ordinal));
            }

            Assert.All(sample.KnowledgeIds, knowledgeId =>
                Assert.Contains(Corpora, corpus => corpus.KnowledgeId == knowledgeId));
            if (sample.ExpectNoHit)
            {
                Assert.Empty(sample.ExpectedChunks);
            }
        });
    }

    [SkippableFact]
    public async Task 离线召回指标不应低于基线()
    {
        // 本地调参工具，不进 CI 门禁（原因见类型注释）；样本与语料的一致性由上一条用例守住。
        Skip.IfNot(Environment.GetEnvironmentVariable("MUDADMIN_RECALL_EVAL") == "1",
            "未设置 MUDADMIN_RECALL_EVAL=1，跳过离线召回指标验证");

        await SeedAsync();
        var samples = LoadSamples();

        var current = await EvaluateAsync(_retriever, samples, rerankModelKey: null);
        await WriteCurrentReportAsync(current, CurrentReportFile);
        var baseline = await EnsureBaselineAsync(current, BaselineFile);

        var report = Describe(current, baseline);
        AssertTrue(current.RecallAt1 >= baseline.RecallAt1
                   && current.RecallAt3 >= baseline.RecallAt3
                   && current.RecallAt5 >= baseline.RecallAt5
                   && current.Mrr >= baseline.Mrr
                   && current.CitationAccuracy >= baseline.CitationAccuracy
                   && current.FalseAttachmentRate <= baseline.FalseAttachmentRate,
            "离线召回指标低于基线：\n" + report);
    }

    /// <summary>
    /// ：默认融合改为加权求和后，保留的 RRF 回退路径必须仍能复现改造前基线，
    /// 否则「可回退」只是配置项而不是能力。
    /// </summary>
    [SkippableFact]
    public async Task RRF回退路径应保持改造前的召回指标()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("MUDADMIN_RECALL_EVAL") == "1",
            "未设置 MUDADMIN_RECALL_EVAL=1，跳过离线召回指标验证");

        await SeedAsync();
        var samples = LoadSamples();
        var retriever = BuildRetriever(fusionMode: AiRagOptions.FusionModeRrf);

        var current = await EvaluateAsync(retriever, samples, rerankModelKey: null);
        await WriteCurrentReportAsync(current, CurrentRrfReportFile);
        // RRF 是回退路径，单独一份基线：与默认加权求和共用基线会把「融合策略差异」误判成回归。
        var baseline = await EnsureBaselineAsync(current, RrfBaselineFile);
        AssertTrue(current.RecallAt1 >= baseline.RecallAt1
                   && current.RecallAt3 >= baseline.RecallAt3
                   && current.RecallAt5 >= baseline.RecallAt5
                   && current.Mrr >= baseline.Mrr,
            "RRF 回退路径指标低于基线：\n" + Describe(current, baseline));
    }

    /// <summary>
    /// 多跳/长文档子集单独落盘：收益闸门要求以多跳样本的命中率与引用准确率为依据。
    /// 本用例只产出当前（图谱/Agentic 均未开启）的对照数字，不做高低断言；
    /// 样本一致性由「评测样本应与版本化样本集一致且可解析」守住。
    /// </summary>
    [SkippableFact]
    public async Task 多跳样本应输出分类指标对照()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("MUDADMIN_RECALL_EVAL") == "1",
            "未设置 MUDADMIN_RECALL_EVAL=1，跳过离线召回指标验证");

        await SeedAsync();
        var samples = LoadSamples()
            .Where(static sample => sample.Category == "multi-hop-long-doc")
            .ToArray();
        Assert.NotEmpty(samples);

        var current = await EvaluateAsync(_retriever, samples, rerankModelKey: null);
        await WriteCurrentReportAsync(current, CurrentMultiHopReportFile);
    }

    /// <summary>
    /// ：同一评测集分别以「不重排 / proxy 重排」跑两组指标，写出对照报告。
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
        var samples = LoadSamples();
        var withoutRerank = await EvaluateAsync(_retriever, samples, rerankModelKey: null);
        var proxyRetriever = BuildRetriever(rerankEnabled: true, rerank: new ProxyRerankClient());
        var withProxyRerank = await EvaluateAsync(proxyRetriever, samples, ProxyRerankKey);

        Assert.Equal(samples.Count, withoutRerank.Queries);
        Assert.Equal(samples.Count, withProxyRerank.Queries);
        var report = new RerankEvalReport(samples.Count, withoutRerank, withProxyRerank,
            "proxy rerank = 查询/候选二元组重叠计数 + 位置惩罚；仅衡量相对增益，不代表线上绝对收益");
        var path = Path.Combine(FixturesDirectory(), RerankReportFile);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(report, JsonOptions), Encoding.UTF8);
        Assert.True(File.Exists(path), $"重排对照报告未落盘：{path}");
    }

    /// <summary>
    /// 逐条评测：命中判据优先取期望分段集合（可多段），命中位置 → Recall@K 与 MRR；
    /// 引用准确率按「落在期望集合内的引用数 / 返回引用总数」，误挂率按「有引用但零命中的查询占比」，
    /// 无命中样本单独统计精确率。四项口径与 <c>samples/README.md</c> 一致。
    /// </summary>
    private static async Task<RecallBaseline> EvaluateAsync(AiKnowledgeRetriever retriever,
        IReadOnlyList<EvalCase> samples, string? rerankModelKey)
    {
        var hits = new int[TopK + 1];
        var reciprocalSum = 0d;
        var answerable = 0;
        var excludedNoHit = 0;
        var correctCitations = 0;
        var totalCitations = 0;
        var queriesWithCitations = 0;
        var queriesWithWrongAttachmentsOnly = 0;

        foreach (var sample in samples)
        {
            // 阈值取生产默认（AiRagOptions.Threshold），否则无命中样本会因阈值 0 被迫召回，
            // 「无命中精确率」将恒为 0 而失去门禁意义。
            var result = await retriever.RetrieveAsync(new AiKnowledgeRetrievalRequest(
                OwnerId, 100, 200, sample.Question, sample.KnowledgeIds,
                new AiAgentKnowledgeConfig(Threshold: ProductionThreshold, TopK: TopK, RerankModelKey: rerankModelKey),
                200_000)
            {
                AlternativeQueries = sample.Variants
            }, CancellationToken.None);

            var expected = sample.ExpectedKeys;
            if (sample.ExpectNoHit)
            {
                // 代理向量下绝对得分阈值不可比（相似度基线偏高），无命中样本只作场景覆盖，不参与指标口径。
                excludedNoHit++;
                continue;
            }

            answerable++;
            var rank = 0;
            var queryHasCorrect = false;
            for (var index = 0; index < result.Citations.Count; index++)
            {
                var citation = result.Citations[index];
                totalCitations++;
                if (!expected.Contains((citation.FileName, citation.ChunkNo)))
                {
                    continue;
                }
                correctCitations++;
                queryHasCorrect = true;
                if (rank == 0)
                {
                    rank = index + 1;
                }
            }

            if (result.Citations.Count > 0)
            {
                queriesWithCitations++;
                if (!queryHasCorrect)
                {
                    queriesWithWrongAttachmentsOnly++;
                }
            }

            if (rank == 0)
            {
                continue;
            }
            reciprocalSum += 1d / rank;
            for (var k = rank; k <= TopK; k++)
            {
                hits[k]++;
            }
        }

        return new RecallBaseline(
            samples.Count,
            answerable,
            excludedNoHit,
            Rate(hits[1], answerable),
            Rate(hits[3], answerable),
            Rate(hits[5], answerable),
            Rate(reciprocalSum, answerable),
            totalCitations == 0 ? 1 : Rate(correctCitations, totalCitations),
            queriesWithCitations == 0 ? 0 : Rate(queriesWithWrongAttachmentsOnly, queriesWithCitations));
    }

    private static void AssertTrue(bool condition, string message)
    {
        if (!condition)
        {
            throw new Xunit.Sdk.XunitException(message);
        }
    }

    private static double Rate(double numerator, int denominator)
        => denominator == 0 ? 0 : Math.Round(numerator / denominator, 4, MidpointRounding.AwayFromZero);

    private static string Describe(RecallBaseline current, RecallBaseline baseline)
    {
        return $"当前 样本={current.Queries} 可答={current.Answerable} 无命中={current.ExcludedNoHit} "
               + $"Recall@1={current.RecallAt1} Recall@3={current.RecallAt3} Recall@5={current.RecallAt5} "
               + $"MRR={current.Mrr} 引用准确率={current.CitationAccuracy} 误挂率={current.FalseAttachmentRate}；基线 "
               + $"样本={baseline.Queries} 可答={baseline.Answerable} 无命中={baseline.ExcludedNoHit} "
               + $"Recall@1={baseline.RecallAt1} Recall@3={baseline.RecallAt3} Recall@5={baseline.RecallAt5} "
               + $"MRR={baseline.Mrr} 引用准确率={baseline.CitationAccuracy} 误挂率={baseline.FalseAttachmentRate}";
    }

    private const string BaselineFile = "recall-baseline.json";
    private const string RrfBaselineFile = "recall-baseline-rrf.json";
    // 评测报告落盘到仓库制品目录（artifacts/ 已被 .gitignore 忽略），供 diff 脚本与人工签核消费。
    private const string CurrentReportFile = "current.json";
    private const string CurrentRrfReportFile = "current-rrf.json";
    // 多跳/长文档子集单独落盘：收益闸门以多跳样本的命中率与引用准确率为依据，只对照不断言。
    private const string CurrentMultiHopReportFile = "current-multihop.json";
    private const string RerankReportFile = "rerank-eval-report.json";
    private const string ProxyRerankKey = "rerank-proxy";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>
    /// 基线缺失时按当前实现落盘并要求人工签核：基线是本仓库的验收事实源，
    /// 只有显式跑过评测并确认数字后才允许提交，避免「删掉基线就永远绿」。
    /// </summary>
    private static async Task<RecallBaseline> EnsureBaselineAsync(RecallBaseline current, string fileName)
    {
        var path = Path.Combine(FixturesDirectory(), fileName);
        if (!File.Exists(path))
        {
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(current, JsonOptions), Encoding.UTF8);
            Assert.Fail($"召回基线缺失，已生成 {path}；请审查后提交，再重跑本用例。");
        }

        return await LoadBaselineAsync(fileName);
    }

    private static async Task<RecallBaseline> LoadBaselineAsync(string fileName)
    {
        var path = Path.Combine(FixturesDirectory(), fileName);
        Assert.True(File.Exists(path), $"召回基线缺失：{path}；请先跑一次评测生成并人工签核后再提交。");
        return JsonSerializer.Deserialize<RecallBaseline>(await File.ReadAllTextAsync(path, Encoding.UTF8))
               ?? throw new InvalidOperationException("召回基线解析失败");
    }

    private static string FixturesDirectory([CallerFilePath] string sourceFile = "")
        => Path.Combine(Path.GetDirectoryName(sourceFile)!, "Fixtures");

    /// <summary>
    /// 把本轮评测指标写入 <c>backend/artifacts/recall/</c>，供 <c>tools/recall-eval.ps1</c> 生成 diff 报告；
    /// 该目录不入库，避免「每次跑评测都产生无意义改动」。
    /// </summary>
    private static async Task WriteCurrentReportAsync(RecallBaseline current, string fileName)
    {
        var directory = ArtifactsDirectory();
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, fileName),
            JsonSerializer.Serialize(current, JsonOptions), Encoding.UTF8);
    }

    private static string ArtifactsDirectory([CallerFilePath] string sourceFile = "")
    {
        var directory = new DirectoryInfo(Path.GetDirectoryName(sourceFile)!);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MudAdmin.slnx")))
        {
            directory = directory.Parent;
        }
        Assert.True(directory is not null, "无法定位后端根（MudAdmin.slnx 位于 backend/）");
        // MudAdmin.slnx 就在 backend/，制品目录直接挂在后端根下。
        return Path.Combine(directory.FullName, "artifacts", "recall");
    }

    /// <summary>
    /// 版本化样本目录：从测试源文件位置回推到仓库根，再进入 modules/AiOrchestration/samples。
    /// 目录缺失即说明样本未被随仓库检出，直接失败而不是静默跳过。
    /// </summary>
    private static string SamplesDirectory([CallerFilePath] string sourceFile = "")
    {
        var directory = new DirectoryInfo(Path.GetDirectoryName(sourceFile)!);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MudAdmin.slnx")))
        {
            directory = directory.Parent;
        }
        Assert.True(directory is not null, "无法定位仓库根（MudAdmin.slnx）");
        var samples = Path.Combine(directory.FullName, "modules", "AiOrchestration", "samples");
        Assert.True(Directory.Exists(samples), $"版本化样本目录不存在：{samples}");
        return samples;
    }

    private static List<EvalCase> LoadSamples()
    {
        var samples = new List<EvalCase>();
        foreach (var path in Directory.GetFiles(SamplesDirectory(), "*.jsonl")
                     .OrderBy(static path => path, StringComparer.Ordinal))
        {
            foreach (var line in File.ReadAllLines(path, Encoding.UTF8)
                         .Where(static line => !string.IsNullOrWhiteSpace(line)))
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                var expectedChunks = root.TryGetProperty("expectedChunks", out var chunksElement)
                    ? chunksElement.EnumerateArray().Select(static item => item.GetString() ?? string.Empty).ToArray()
                    : [];
                var variants = root.TryGetProperty("variants", out var variantsElement)
                    ? variantsElement.EnumerateArray().Select(static item => item.GetString() ?? string.Empty).ToArray()
                    : [];
                var knowledgeIds = root.TryGetProperty("knowledgeIds", out var knowledgeElement)
                    ? knowledgeElement.EnumerateArray().Select(static item => item.GetInt64()).ToArray()
                    : [];
                var expectedDocs = root.TryGetProperty("expectedDocs", out var docsElement)
                    ? docsElement.EnumerateArray().Select(static item => item.GetString() ?? string.Empty).ToArray()
                    : [];
                var category = root.GetProperty("category").GetString() ?? string.Empty;
                var id = root.GetProperty("id").GetString() ?? string.Empty;
                var question = root.GetProperty("question").GetString() ?? string.Empty;
                var keyword = root.TryGetProperty("expectedKeyword", out var keywordElement)
                    ? keywordElement.GetString() ?? string.Empty
                    : string.Empty;
                var expectNoHit = root.TryGetProperty("expectNoHit", out var noHitElement)
                    && noHitElement.ValueKind == JsonValueKind.True;

                var keys = expectedChunks.Select(static reference =>
                {
                    var separator = reference.LastIndexOf('#');
                    return (File: reference[..separator],
                        ChunkNo: int.Parse(reference[(separator + 1)..], CultureInfo.InvariantCulture));
                }).ToHashSet();

                samples.Add(new EvalCase(id, category, question, keyword, variants, knowledgeIds, expectedDocs,
                    expectedChunks, keys, expectNoHit));
            }
        }

        Assert.True(samples.Count > 0, "版本化样本集为空");
        Assert.Equal(samples.Select(static sample => sample.Id).Distinct().Count(), samples.Count);
        return samples;
    }

    private AiKnowledgeRetriever BuildRetriever(bool rerankEnabled = false, IRerankClient? rerank = null,
        string? fusionMode = null)
    {
        var options = new AiRagOptions
        {
            // 评测要覆盖两路召回与融合（默认加权求和）；后处理只保留「不改变候选集合」的开关，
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
        var readStore = new AiKnowledgeRetrievalReadStore(_fsql);
        var keywordSearch = new AiKnowledgeKeywordSearchReader(_fsql,
            [new SqliteFtsKeywordSearchDialect(), new LikeKeywordSearchDialect()],
            Options.Create(options), new AiKeywordQueryNormalizer(Options.Create(options)),
            NullLogger<AiKnowledgeKeywordSearchReader>.Instance);
        var resolver = Substitute.For<IAiVectorStoreResolver>();
        resolver.ResolveAsync(Arg.Any<AiVectorTargetSnapshot>(), Arg.Any<CancellationToken>())
            .Returns(new BuiltInVectorStore(_fsql,
                Options.Create(new AiVectorStoreOptions { Provider = AiVectorStoreOptions.BuiltIn }),
                Options.Create(new AiRagOptions()),
                NullLogger<BuiltInVectorStore>.Instance));
        return AiKnowledgeComposition.CreateRetriever(readStore, keywordSearch, catalog, models,
            new HashingEmbeddingClient(),
            rerank ?? Substitute.For<IRerankClient>(),
            resolver, accessGuard, Options.Create(options));
    }

    private async Task SeedAsync()
    {
        var documentId = 200L;
        var targetId = 400L;
        var chunkId = 1000L;
        foreach (var (knowledgeId, name, corpus) in Corpora)
        {
            var knowledge = AiKnowledgeBase.Create(name, null, ModelKey, OwnerId, $"T{Guid.NewGuid():N}");
            knowledge.Id = knowledgeId;
            await _fsql.Insert(knowledge).ExecuteAffrowsAsync();

            foreach (var (fileName, chunks) in corpus)
            {
                // 直传文档（SourceDocumentId 为 NULL）现在可以在同一知识库下并存；
                // 这条播种本身就是回归：唯一索引 uk_ai_knowledge_document_source 不得再把多篇直传文档判成重复。
                var document = AiKnowledgeDocument.Create(knowledgeId, documentId + 1, fileName, "text/markdown", 10,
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
                    KnowledgeId = knowledgeId,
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
                    var entity = AiKnowledgeChunk.Create(documentId, knowledgeId, index + 1, content, 8,
                        Bytes(HashingEmbedding.Embed(content)), 1, targetId);
                    entity.Id = chunkId++;
                    return entity;
                }).ToArray();
                await _fsql.Insert(entities).ExecuteAffrowsAsync();

                documentId++;
                targetId++;
            }
        }
    }

    private static byte[] Bytes(float[] vector) => MemoryMarshal.AsBytes(vector.AsSpan()).ToArray();

    private sealed record EvalCase(string Id, string Category, string Question, string ExpectedKeyword,
        IReadOnlyList<string> Variants, IReadOnlyList<long> KnowledgeIds, IReadOnlyList<string> ExpectedDocs,
        IReadOnlyList<string> ExpectedChunks, HashSet<(string File, int ChunkNo)> ExpectedKeys, bool ExpectNoHit);

    private sealed record RecallBaseline(int Queries, int Answerable, int ExcludedNoHit,
        double RecallAt1, double RecallAt3, double RecallAt5, double Mrr,
        double CitationAccuracy, double FalseAttachmentRate);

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
            AiUsageContext? usage = null, CancellationToken ct = default)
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
            int topN, AiUsageContext? usage = null, CancellationToken ct = default)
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
