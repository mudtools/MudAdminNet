using System.Runtime.InteropServices;

using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// 回答期引用审计（只读核验 / warn 保留 / strict 降级 / 汇总计数）：
/// 绑定后的 [k] 支撑句能否在源 Chunk 正文定位，审计绝不重写编号或篡改绑定集合。
/// </summary>
public sealed class AiCitationAuditTests : IDisposable
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const long ChunkA = 300;
    private const long ChunkB = 301;

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"mudadmin_citation_audit_{Guid.NewGuid():N}.db");

    private readonly IFreeSql _fsql;

    public AiCitationAuditTests()
    {
        File.Copy(SqliteSchemaTemplate.Get(GetType().FullName, fsql =>
        {
            new AiKnowledgeEntityMappings().Apply(fsql);
            fsql.CodeFirst.SyncStructure<AiKnowledgeBase>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeDocument>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeChunk>();
        }), _dbPath, overwrite: true);
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false).Build();
        new AiKnowledgeEntityMappings().Apply(_fsql);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); }
        catch (IOException)
        {
            // 临时 SQLite 文件删除失败不影响断言
        }
    }

    [Fact]
    public async Task 支撑句在源文定位时应核验通过()
    {
        await SeedAsync("报销标准为每张发票 100 元，超过需审批。", "第二段正文。");
        var audit = Create();

        var result = await audit.AuditAsync(
            "报销标准为每张发票 100 元[1]。", [Citation(ChunkA, "报销标准为每张发票 100 元")],
            AiCitationAuditModes.Warn);

        Assert.True(Assert.Single(result.Items).Verified);
        Assert.Equal(1, result.Summary.Total);
        Assert.Equal(1, result.Summary.Verified);
        Assert.Equal(0, result.Summary.Unverified);
        Assert.Equal(AiCitationAuditModes.Warn, result.Summary.Mode);
    }

    [Fact]
    public async Task 全半角与大小写差异应按归一化口径核验通过()
    {
        await SeedAsync("ＣＰＵ利用率低于１０％。", "第二段正文。");
        var audit = Create();

        // FormKC 把全角字母/数字转半角，逐字符小写后原文包含支撑句
        var result = await audit.AuditAsync(
            "CPU利用率低于10%[1]。", [Citation(ChunkA, "CPU利用率低于10%")],
            AiCitationAuditModes.Warn);

        Assert.True(Assert.Single(result.Items).Verified);
    }

    [Fact]
    public async Task 原文不包含但词项覆盖率达标应核验通过()
    {
        await SeedAsync("项目预算、进度与风险清单。", "第二段正文。");
        var audit = Create();

        // 整句改写后原文包含失败；支撑词项「预算/进度/风险」命中率 3/5 = 0.6，达到默认阈值
        var result = await audit.AuditAsync(
            "项目预算与进度风险[1]。", [Citation(ChunkA, "项目预算与进度风险")],
            AiCitationAuditModes.Warn);

        Assert.True(Assert.Single(result.Items).Verified);
    }

    [Fact]
    public async Task 支撑句与源文无关时应记未核实()
    {
        await SeedAsync("会议安排在周五下午。", "第二段正文。");
        var audit = Create();

        var result = await audit.AuditAsync(
            "本产品支持七天无理由退货[1]。", [Citation(ChunkA, "本产品支持七天无理由退货")],
            AiCitationAuditModes.Warn);

        Assert.False(Assert.Single(result.Items).Verified);
        Assert.Equal(1, result.Summary.Unverified);
    }

    [Fact]
    public async Task 空引用集应直接返回零审计且不查库()
    {
        var audit = Create();

        var result = await audit.AuditAsync("任意回答", [],
            AiCitationAuditModes.Strict);

        Assert.Empty(result.Items);
        Assert.Equal(0, result.Summary.Total);
        Assert.Equal(AiCitationAuditModes.Strict, result.Summary.Mode);
    }

    [Fact]
    public void strict档只剔除未核实标记与引用且不改写已核实编号()
    {
        var citations = new[]
        {
            Citation(ChunkA, "第一段"),
            Citation(ChunkB, "第二段")
        };
        var audit = new AiCitationAuditResult(
            new[] { new AiCitationAuditItem(1, true), new AiCitationAuditItem(2, false) },
            new AiCitationAuditSummary(2, 1, 1, AiCitationAuditModes.Strict));

        var (answer, kept) = AiCitationAuditDowngrade.Apply(
            "先见[1]，再见[2]，最后[3]。", citations, audit, AiCitationAuditModes.Strict);

        // [3] 无对应审计条目：越界一律去除；仍核实的 [1] 原样保留，不被重编号为 [1] 之外的任何值
        Assert.Equal("先见[1]，再见，最后。", answer);
        Assert.Single(kept);
        Assert.Equal(ChunkA, kept[0].ChunkId);
    }

    [Fact]
    public void warn档原样返回全部引用()
    {
        var citations = new[] { Citation(ChunkA, "第一段"), Citation(ChunkB, "第二段") };
        var audit = new AiCitationAuditResult(
            new[] { new AiCitationAuditItem(1, true), new AiCitationAuditItem(2, false) },
            new AiCitationAuditSummary(2, 1, 1, AiCitationAuditModes.Warn));

        var (answer, kept) = AiCitationAuditDowngrade.Apply("见[1]与[2]。", citations, audit,
            AiCitationAuditModes.Normalize(null));

        Assert.Equal("见[1]与[2]。", answer);
        Assert.Equal(2, kept.Count);
    }

    private AiCitationAudit Create(double threshold = 0.6)
    {
        var options = Substitute.For<IOptionsMonitor<AiOptions>>();
        options.CurrentValue.Returns(new AiOptions
        {
            Rag = new AiRagOptions
            {
                CitationAudit = new AiRagCitationAuditOptions { MinSnippetOverlap = threshold }
            }
        });
        return new AiCitationAudit(_fsql, options, NullLogger<AiCitationAudit>.Instance);
    }

    private async Task SeedAsync(string chunkAContent, string chunkBContent)
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", 7, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        await _fsql.Insert(knowledge).ExecuteAffrowsAsync();
        var document = AiKnowledgeDocument.Create(KnowledgeId, DocumentId + 1, "文件.txt", "text/plain", 10, 7,
            $"T{Guid.NewGuid():N}");
        document.Id = DocumentId;
        document.Status = AiKnowledgeDocumentStatus.Ready;
        await _fsql.Insert(document).ExecuteAffrowsAsync();
        var first = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, 1,
            content: chunkAContent, tokenCount: 3,
            vector: MemoryMarshal.AsBytes(new float[] { 1, 0 }.AsSpan()).ToArray());
        first.Id = ChunkA;
        var second = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, 2,
            content: chunkBContent, tokenCount: 3,
            vector: MemoryMarshal.AsBytes(new float[] { 0, 1 }.AsSpan()).ToArray());
        second.Id = ChunkB;
        await _fsql.Insert(new[] { first, second }).ExecuteAffrowsAsync();
    }

    private static AiChatCitation Citation(long chunkId, string snippet)
        => new(KnowledgeId, "测试知识库", DocumentId, "文件.txt", chunkId, chunkId == ChunkA ? 1 : 2,
            snippet, 0.9, "DOC-1");
}
