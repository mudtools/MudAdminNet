using FreeSql;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Options;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text;
namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// 内置向量库全量扫描性能基线：10 万分段下，同时守护两个口径的余弦扫描 P95——
/// 用户侧 <c>TopK=5</c> 与混合检索粗排池 <c>CoarseTopK=512</c>（对齐 <see cref="AiRagOptions.CoarseTopK"/>）。
/// <para>
/// 默认跳过：仅当 <c>MUDADMIN_PERF_EVAL=1</c> 时运行（播种 10 万行有秒级开销），Nightly/发布前手工触发。
/// PgVector 3072 维 exact 扫描需要真实 Postgres，按「不接入 CI 外部服务」原则只留接口位，不在本用例执行。
/// </para>
/// </summary>
[Trait("Category", "Performance")]
public sealed class BuiltInVectorStoreScanPerformanceTests : IDisposable
{
    private const long KnowledgeId = 100;
    private const string ModelKey = "perf-embedding";
    private const string Collection = "perf-collection";
    private const int DocumentCount = 10;
    private const int ChunksPerDocument = 10_000;
    private const int VectorDimension = 96;
    private const int ScanTopK = 5;
    private const int Iterations = 20;
    private const string BaselineFile = "perf-baseline.json";
    private const string CurrentPerfReportFile = "current-perf.json";

    /// <summary>P95 基线的环境噪声容差：超过该幅度才算真实劣化。</summary>
    private const double NoiseTolerance = 0.25;

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_perf_eval_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public BuiltInVectorStoreScanPerformanceTests()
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
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [SkippableFact]
    public async Task 内置向量库全量扫描P95不应高于基线()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("MUDADMIN_PERF_EVAL") == "1",
            "未设置 MUDADMIN_PERF_EVAL=1，跳过性能基线用例");

        await SeedAsync();

        var rag = new AiRagOptions();
        var options = Options.Create(new AiVectorStoreOptions
        {
            Provider = AiVectorStoreOptions.BuiltIn,
            MaxSearchResults = 2000
        });
        var store = new BuiltInVectorStore(_fsql, options, Options.Create(rag),
            NullLogger<BuiltInVectorStore>.Instance);
        var query = PseudoRandom(VectorDimension, seed: 42);

        // 两个口径共用一次播种与同一查询：用户可见 TopK 与混合检索粗排池（CoarseTopK）。
        var scanP95 = await MeasureAsync(store, query, ScanTopK);
        var coarseP95 = await MeasureAsync(store, query, rag.CoarseTopK);
        // 本轮实测落盘到 artifacts（不入库），供 tools/recall-eval.ps1 生成性能 diff 报告。
        await WriteCurrentReportAsync(new PerfBaseline(BuiltinScanCase, DocumentCount * ChunksPerDocument,
            Iterations, Math.Round(scanP95, 3), Math.Round(coarseP95, 3)), CurrentPerfReportFile);

        var path = Path.Combine(FixturesDirectory(), BaselineFile);
        if (!File.Exists(path))
        {
            var fresh = new PerfBaseline(BuiltinScanCase, DocumentCount * ChunksPerDocument, Iterations,
                Math.Round(scanP95, 3), Math.Round(coarseP95, 3));
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(fresh, JsonOptions), Encoding.UTF8);
            Assert.Fail($"性能基线缺失，已生成 {path}（扫描 P95={fresh.ScanP95Ms}ms、粗排池 P95={fresh.CoarseP95Ms}ms）；"
                + "请审查后提交，再重跑本用例。");
        }

        var baseline = JsonSerializer.Deserialize<PerfBaseline>(await File.ReadAllTextAsync(path, Encoding.UTF8))
                       ?? throw new InvalidOperationException("性能基线解析失败");
        Assert.True(baseline.Case == BuiltinScanCase && baseline.Chunks == DocumentCount * ChunksPerDocument,
            $"性能基线口径已变化：{baseline.Case}/{baseline.Chunks}，请同步样本与用例常量后重新生成基线。");
        // 单机耗时含系统噪声，允许 25% 环境容差；超过即视为真实劣化，需要人工复核或上调基线。
        Assert.True(scanP95 <= baseline.ScanP95Ms * (1 + NoiseTolerance),
            $"内置向量库扫描 P95 劣化：当前 {scanP95:0.###}ms > 基线 {baseline.ScanP95Ms}ms × {1 + NoiseTolerance:0.##}"
            + $"（{DocumentCount * ChunksPerDocument} 分段、TopK={ScanTopK}、{Iterations} 次）");
        Assert.True(coarseP95 <= baseline.CoarseP95Ms * (1 + NoiseTolerance),
            $"内置向量库粗排池 P95 劣化：当前 {coarseP95:0.###}ms > 基线 {baseline.CoarseP95Ms}ms × {1 + NoiseTolerance:0.##}"
            + $"（{DocumentCount * ChunksPerDocument} 分段、CoarseTopK={rag.CoarseTopK}、{Iterations} 次）");
    }

    private const string BuiltinScanCase = "builtin-scan-visible-chunks";

    /// <summary>预热后测 N 次取 P95；每次断言返回条数符合该口径的 topK。</summary>
    private static async Task<double> MeasureAsync(BuiltInVectorStore store, float[] query, int topK)
    {
        // 预热：排除首次 SQL 编译与连接建立造成的离群值。
        await store.SearchAsync(Collection, query, topK,
            new AiVectorFilter([KnowledgeId]), CancellationToken.None);

        var latencies = new double[Iterations];
        for (var i = 0; i < Iterations; i++)
        {
            var watch = Stopwatch.StartNew();
            var matches = await store.SearchAsync(Collection, query, topK,
                new AiVectorFilter([KnowledgeId]), CancellationToken.None);
            watch.Stop();
            Assert.Equal(topK, matches.Count);
            latencies[i] = watch.Elapsed.TotalMilliseconds;
        }
        return Percentile(latencies, 0.95);
    }

    private static double Percentile(double[] values, double percentile)
    {
        var ordered = values.Order().ToArray();
        var index = Math.Ceiling(percentile * ordered.Length) - 1;
        return ordered[Math.Clamp((int)index, 0, ordered.Length - 1)];
    }

    private static string FixturesDirectory([CallerFilePath] string sourceFile = "")
        => Path.Combine(Path.GetDirectoryName(sourceFile)!, "Fixtures");

    /// <summary>本轮实测写入 <c>backend/artifacts/recall/</c>（不入库），供 diff 脚本生成性能对照。</summary>
    private static async Task WriteCurrentReportAsync(PerfBaseline current, string fileName)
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

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>确定性伪随机单位向量：同一种子必得同一查询，保证耗时可比。</summary>
    private static float[] PseudoRandom(int dimension, int seed)
    {
        var random = new Random(seed);
        var vector = new float[dimension];
        for (var i = 0; i < dimension; i++)
        {
            vector[i] = (float)(random.NextDouble() * 2 - 1);
        }
        var norm = MathF.Sqrt(vector.Sum(value => value * value));
        for (var i = 0; i < dimension; i++)
        {
            vector[i] /= norm;
        }
        return vector;
    }

    private async Task SeedAsync()
    {
        var knowledge = AiKnowledgeBase.Create("性能评测知识库", null, ModelKey, OwnerId, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        await _fsql.Insert(knowledge).ExecuteAffrowsAsync();

        var documentId = 200L;
        var chunkId = 1000L;
        for (var document = 0; document < DocumentCount; document++)
        {
            var fileName = $"批量文档{document + 1}.md";
            var target = (long)documentId;
            var entity = AiKnowledgeDocument.Create(KnowledgeId, documentId + 1, fileName, "text/markdown", 10,
                OwnerId, $"T{Guid.NewGuid():N}");
            entity.Id = documentId;
            entity.Status = AiKnowledgeDocumentStatus.Ready;
            entity.VectorSyncStatus = AiKnowledgeVectorSyncStatus.Synced;
            entity.PublishedTargetId = target;
            entity.ChunkCount = ChunksPerDocument;
            await _fsql.Insert(entity).ExecuteAffrowsAsync();
            await _fsql.Insert(new AiKnowledgeVectorTarget
            {
                Id = target,
                KnowledgeId = KnowledgeId,
                DocumentId = documentId,
                IndexGeneration = 1,
                Attempts = 1,
                Provider = AiVectorStoreOptions.BuiltIn,
                CollectionName = Collection,
                Dimension = VectorDimension,
                EmbeddingModelKey = ModelKey
            }).ExecuteAffrowsAsync();

            var entities = new List<AiKnowledgeChunk>(ChunksPerDocument);
            for (var chunkNo = 1; chunkNo <= ChunksPerDocument; chunkNo++)
            {
                var vector = PseudoRandom(VectorDimension, seed: document * ChunksPerDocument + chunkNo);
                var item = AiKnowledgeChunk.Create(documentId, KnowledgeId, chunkNo,
                    $"第 {document + 1} 篇第 {chunkNo} 段：批量性能语料。", 8,
                    ToBytes(vector), 1, target);
                item.Id = chunkId++;
                entities.Add(item);
            }
            await _fsql.Insert(entities).ExecuteAffrowsAsync();

            documentId++;
        }
    }

    private static byte[] ToBytes(float[] vector)
    {
        var bytes = new byte[vector.Length * sizeof(float)];
        Buffer.BlockCopy(vector, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private const long OwnerId = 7;

    private sealed record PerfBaseline(string Case, int Chunks, int Iterations,
        double ScanP95Ms, double CoarseP95Ms);
}
