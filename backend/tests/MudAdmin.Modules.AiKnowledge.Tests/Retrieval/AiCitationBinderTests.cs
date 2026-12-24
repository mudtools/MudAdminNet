using System.Runtime.InteropServices;

using FreeSql;

using MudAdmin.Persistence.FreeSql.Persistence;

using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// PRD F5.1：引用绑定（marker 抽取 / 可见性回库校验 / 重写与越界删除）。
/// </summary>
public sealed class AiCitationBinderTests : IDisposable
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const long ChunkA = 300;
    private const long ChunkB = 301;
    private const long ChunkC = 302;

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_citation_bind_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private AiCitationBinder _binder = null!;

    public AiCitationBinderTests()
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
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 合法引用应重写为正式标记且只保留被引用片段()
    {
        await SeedAsync();
        var request = new AiCitationBindRequest(
            "报销标准见[ID:2]，流程见[ID:1]。",
            7,
            [Citation(ChunkB, "第二段", 0.9), Citation(ChunkA, "第一段", 0.8)]);

        var result = await _binder.BindAsync(request);

        // 输出引用按首次出现顺序编号：先出现的 [ID:2]（ChunkA）→[1]，后出现的 [ID:1]（ChunkB）→[2]
        Assert.Equal("报销标准见[1]，流程见[2]。", result.Answer);
        Assert.Equal([ChunkA, ChunkB], result.Citations.Select(citation => citation.ChunkId));
    }

    [Fact]
    public async Task 越界或不存在的marker应直接删除()
    {
        await SeedAsync();
        var request = new AiCitationBindRequest(
            "有效[ID:1]，越界[ID:9]，负数[-1]保留原文。",
            7,
            [Citation(ChunkA, "第一段", 0.8)]);

        var result = await _binder.BindAsync(request);

        Assert.Equal("有效[1]，越界，负数[-1]保留原文。", result.Answer);
        var citation = Assert.Single(result.Citations);
        Assert.Equal(ChunkA, citation.ChunkId);
    }

    [Fact]
    public async Task 未被引用的注入片段不应出现在引用列表()
    {
        await SeedAsync();
        var request = new AiCitationBindRequest(
            "只引用[ID:2]",
            7,
            [Citation(ChunkA, "第一段", 0.99), Citation(ChunkB, "第二段", 0.1)]);

        var result = await _binder.BindAsync(request);

        var citation = Assert.Single(result.Citations);
        Assert.Equal(ChunkB, citation.ChunkId);
        Assert.Equal("只引用[1]", result.Answer);
    }

    [Fact]
    public async Task 重复marker应按首次出现去重并保持同一编号()
    {
        await SeedAsync();
        var request = new AiCitationBindRequest(
            "[ID:1]……再次引用[ID:1]",
            7,
            [Citation(ChunkA, "第一段", 0.8)]);

        var result = await _binder.BindAsync(request);

        Assert.Equal("[1]……再次引用[1]", result.Answer);
        Assert.Single(result.Citations);
    }

    [Fact]
    public async Task 停用知识库的引用应被过滤且marker删除()
    {
        await SeedAsync();
        await _fsql.Update<AiKnowledgeBase>()
            .Set(a => new AiKnowledgeBase { Status = AiKnowledgeStatus.Disabled })
            .Where(a => a.Id == KnowledgeId).ExecuteAffrowsAsync();

        var result = await _binder.BindAsync(new AiCitationBindRequest(
            "内容见[ID:1]", 7, [Citation(ChunkA, "第一段", 0.8)]));

        Assert.Equal("内容见", result.Answer);
        Assert.Empty(result.Citations);
    }

    [Fact]
    public async Task 文档未就绪的引用应被过滤()
    {
        await SeedAsync();
        await _fsql.Update<AiKnowledgeDocument>()
            .Set(a => new AiKnowledgeDocument { Status = AiKnowledgeDocumentStatus.Processing })
            .Where(a => a.Id == DocumentId).ExecuteAffrowsAsync();

        var result = await _binder.BindAsync(new AiCitationBindRequest(
            "内容见[ID:1]", 7, [Citation(ChunkA, "第一段", 0.8)]));

        Assert.Equal("内容见", result.Answer);
        Assert.Empty(result.Citations);
    }

    [Fact]
    public async Task 用户不可见的知识库引用应被过滤()
    {
        await SeedAsync();
        // 可见性收敛到空集：模拟无授权用户
        var hiddenGuard = Substitute.For<IAiKnowledgeAccessGuard>();
        hiddenGuard.ApplyVisibilityAsync(AiKnowledgeResourceAccess.ReadBit, Arg.Any<CancellationToken>())
            .Returns(_fsql.Select<AiKnowledgeBase>().Where(a => false));
        var binder = new AiCitationBinder(_fsql, hiddenGuard, NullLogger<AiCitationBinder>.Instance);

        var result = await binder.BindAsync(new AiCitationBindRequest(
            "内容见[ID:1]", 8, [Citation(ChunkA, "第一段", 0.8)]));

        Assert.Equal("内容见", result.Answer);
        Assert.Empty(result.Citations);
    }

    [Fact]
    public async Task 绑定时应回填分段位置字段()
    {
        await SeedAsync(startPosition: 120, endPosition: 180, heading: "第三章", page: 5);

        var result = await _binder.BindAsync(new AiCitationBindRequest(
            "见[ID:1]", 7, [Citation(ChunkA, "第一段", 0.8)]));

        var citation = Assert.Single(result.Citations);
        Assert.Equal(120, citation.StartPosition);
        Assert.Equal(180, citation.EndPosition);
        Assert.Equal("第三章", citation.Heading);
        Assert.Equal(5, citation.Page);
    }

    [Fact]
    public async Task 模型简写裸编号时仍按注入序号绑定并重写()
    {
        await SeedAsync();
        var result = await _binder.BindAsync(new AiCitationBindRequest(
            "评估依据[3][1]，越界裸编号[9]保留。",
            7,
            [Citation(ChunkA, "第一段", 0.8), Citation(ChunkB, "第二段", 0.9)]));

        // [1] 指向注入第 1 条 ChunkA → 重写为 [1]；[3] 与 [9] 越界，与越界 [ID:n] 一样剔除
        Assert.Equal("评估依据[1]，越界裸编号保留。", result.Answer);
        var kept = Assert.Single(result.Citations);
        Assert.Equal(ChunkA, kept.ChunkId);
    }

    [Fact]
    public async Task 裸编号与标准ID标记混用时应统一去重编号()
    {
        await SeedAsync();
        var result = await _binder.BindAsync(new AiCitationBindRequest(
            "流程见[2]，依据见[ID:1][1]。",
            7,
            [Citation(ChunkA, "第一段", 0.8), Citation(ChunkB, "第二段", 0.9)]));

        Assert.Equal("流程见[1]，依据见[2][2]。", result.Answer);
        Assert.Equal([ChunkB, ChunkA], result.Citations.Select(citation => citation.ChunkId));
    }

    [Fact]
    public async Task 无marker时应清空注入片段且不改动答案()
    {
        await SeedAsync();

        var result = await _binder.BindAsync(new AiCitationBindRequest(
            "模型没有引用任何片段", 7, [Citation(ChunkA, "第一段", 0.8)]));

        Assert.Equal("模型没有引用任何片段", result.Answer);
        Assert.Empty(result.Citations);
    }

    [Fact]
    public async Task 空正文语义占位块不应被绑定为引用()
    {
        await SeedAsync();
        ///：纯图形区域的分段正文为空，内容只是机器描述；
        // 让它变成可核查引用等于把模型的话伪装成原文。
        var placeholder = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, 3, string.Empty, 0,
            MemoryMarshal.AsBytes(new float[] { 1, 0 }.AsSpan()).ToArray(),
            keywords: "系统架构示意图", semanticSource: AiKnowledgeChunk.SemanticSourceRegionDescription);
        placeholder.Id = ChunkC;
        await _fsql.Insert(placeholder).ExecuteAffrowsAsync();

        var result = await _binder.BindAsync(new AiCitationBindRequest(
            "见[ID:3]", 7, [Citation(ChunkC, "（空正文）", 0.9)]));

        Assert.Equal("见", result.Answer);
        Assert.Empty(result.Citations);
    }

    [Theory]
    [InlineData("a[ID:2]b[ID:1]c[ID:2]", new[] { 2, 1 })]
    [InlineData("无标记文本", new int[0])]
    [InlineData("[ID:01][ID:1]", new[] { 1 })]
    public void ExtractCitedIds应按首次出现去重(string answer, int[] expected)
        => Assert.Equal(expected, AiCitationBinder.ExtractCitedIds(answer));

    [Fact]
    public void RewriteAnswer对越界与不可见marker都应删除()
    {
        var injected = new[]
        {
            Citation(ChunkA, "第一段", 0.9),
            Citation(ChunkB, "第二段", 0.8)
        };
        var kept = new[] { Citation(ChunkB, "第二段", 0.8) };

        var rewritten = AiCitationBinder.RewriteAnswer("[ID:1]越界[ID:8]合法[ID:2]", injected, kept);

        // [ID:1] 对应的片段未存活（不可见/被过滤）→ 删除；[ID:8] 越界 → 删除；[ID:2] → [1]
        Assert.Equal("越界合法[1]", rewritten);
    }

    private async Task SeedAsync(int startPosition = 0, int endPosition = 0, string? heading = null, int? page = null)
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", 7, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        await _fsql.Insert(knowledge).ExecuteAffrowsAsync();
        var document = AiKnowledgeDocument.Create(KnowledgeId, DocumentId + 1, "文件.txt", "text/plain", 10, 7,
            $"T{Guid.NewGuid():N}");
        document.Id = DocumentId;
        document.Status = AiKnowledgeDocumentStatus.Ready;
        await _fsql.Insert(document).ExecuteAffrowsAsync();
        var first = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, 1, "第一段", 3,
            MemoryMarshal.AsBytes(new float[] { 1, 0 }.AsSpan()).ToArray(),
            startPosition: startPosition, endPosition: endPosition, heading: heading, page: page);
        first.Id = ChunkA;
        var second = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, 2, "第二段", 3,
            MemoryMarshal.AsBytes(new float[] { 0, 1 }.AsSpan()).ToArray());
        second.Id = ChunkB;
        await _fsql.Insert(new[] { first, second }).ExecuteAffrowsAsync();

        var guard = Substitute.For<IAiKnowledgeAccessGuard>();
        guard.ApplyVisibilityAsync(AiKnowledgeResourceAccess.ReadBit, Arg.Any<CancellationToken>())
            .Returns(_fsql.Select<AiKnowledgeBase>());
        _binder = new AiCitationBinder(_fsql, guard, NullLogger<AiCitationBinder>.Instance);
    }

    private static AiChatCitation Citation(long chunkId, string snippet, double score)
        => new(KnowledgeId, "测试知识库", DocumentId, "文件.txt", chunkId,
            chunkId == ChunkA ? 1 : chunkId == ChunkB ? 2 : 3, snippet, score, "DOC-1");
}
