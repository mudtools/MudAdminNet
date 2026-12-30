using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Navigation;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// 结构树导航读取的可见性回归：越权、错配归属与停用库都必须先于产物读取被拦截，
/// 且不因状态差异泄露库/文档存在性（FR-B.8、FR-D.5）。
/// </summary>
public sealed class KnowledgeStructureReaderTests
{
    private readonly IAiKnowledgeCompileStore compileStore = Substitute.For<IAiKnowledgeCompileStore>();
    private readonly IAiKnowledgeCompileArtifactReader artifactReader = Substitute.For<IAiKnowledgeCompileArtifactReader>();
    private readonly IAiKnowledgeDocumentStore documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
    private readonly IAiKnowledgeStore knowledgeStore = Substitute.For<IAiKnowledgeStore>();
    private readonly IAiKnowledgeAccessGuard accessGuard = Substitute.For<IAiKnowledgeAccessGuard>();
    private readonly IAiKnowledgeRetrievalReadStore retrievalReadStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();

    [Fact]
    public async Task 文档归属与显式库不一致_不读结构树()
    {
        var reader = Builder();
        documentStore.GetDocumentAsync(11, Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeDocument { Id = 11, KnowledgeId = 1, Status = AiKnowledgeDocumentStatus.Ready });

        var slice = await reader.ReadAsync(new KnowledgeStructureQuery(7, 2, 11, null, 1));

        Assert.False(slice.Compiled);
        Assert.Equal("not_compiled", slice.Status);
        await artifactReader.DidNotReceive().LoadTreeAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 越权_返回forbidden且不读结构树()
    {
        var reader = Builder();
        documentStore.GetDocumentAsync(11, Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeDocument { Id = 11, KnowledgeId = 1, Status = AiKnowledgeDocumentStatus.Ready });
        knowledgeStore.GetAsync(1, Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeBase { Id = 1, Status = AiKnowledgeStatus.Enabled });
        accessGuard.CanAccessAsync(1, AiKnowledgeResourceAccess.ReadBit, Arg.Any<CancellationToken>()).Returns(false);

        var slice = await reader.ReadAsync(new KnowledgeStructureQuery(7, 1, 11, null, 1));

        Assert.False(slice.Compiled);
        Assert.Equal(KnowledgeStructureReader.StatusForbidden, slice.Status);
        Assert.Empty(slice.Nodes);
        await artifactReader.DidNotReceive().LoadTreeAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 库未启用_返回not_compiled且不触发权限裁决()
    {
        var reader = Builder();
        documentStore.GetDocumentAsync(11, Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeDocument { Id = 11, KnowledgeId = 1, Status = AiKnowledgeDocumentStatus.Ready });
        knowledgeStore.GetAsync(1, Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeBase { Id = 1, Status = AiKnowledgeStatus.Disabled });

        var slice = await reader.ReadAsync(new KnowledgeStructureQuery(7, 1, 11, null, 1));

        Assert.False(slice.Compiled);
        Assert.Equal("not_compiled", slice.Status);
        await accessGuard.DidNotReceive().CanAccessAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 文档归属库不在当轮绑定集合_返回forbidden且不读结构树()
    {
        var reader = Builder();
        documentStore.GetDocumentAsync(11, Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeDocument { Id = 11, KnowledgeId = 1, Status = AiKnowledgeDocumentStatus.Ready });

        // 仅给 documentId 时读取端会按文档归属解析出库，仍须确认该库在智能体绑定范围内。
        var slice = await reader.ReadAsync(
            new KnowledgeStructureQuery(7, null, 11, null, 1, AllowedKnowledgeIds: [9]));

        Assert.False(slice.Compiled);
        Assert.Equal(KnowledgeStructureReader.StatusForbidden, slice.Status);
        Assert.Empty(slice.Nodes);
        await knowledgeStore.DidNotReceive().GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
        await artifactReader.DidNotReceive().LoadTreeAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 文档归属库在绑定集合内_正常读取结构树()
    {
        var reader = Builder();
        documentStore.GetDocumentAsync(11, Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeDocument { Id = 11, KnowledgeId = 1, Status = AiKnowledgeDocumentStatus.Ready });
        knowledgeStore.GetAsync(1, Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeBase { Id = 1, Status = AiKnowledgeStatus.Enabled });
        accessGuard.CanAccessAsync(1, AiKnowledgeResourceAccess.ReadBit, Arg.Any<CancellationToken>()).Returns(true);
        compileStore.LoadStateAsync(1, 11, Arg.Any<CancellationToken>()).Returns(CompiledState());
        artifactReader.LoadTreeAsync(1, 11, Arg.Any<CancellationToken>()).Returns(
        [
            Node(1, null, "root", "根", 0, 1, "1")
        ]);

        var slice = await reader.ReadAsync(
            new KnowledgeStructureQuery(7, null, 11, null, 1, AllowedKnowledgeIds: [1]));

        Assert.True(slice.Compiled);
        Assert.Equal([1L], slice.Nodes.Select(node => node.NodeId));
    }

    [Fact]
    public async Task 有权访问_返回本层与限定深度子树()
    {
        var reader = Builder();
        documentStore.GetDocumentAsync(11, Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeDocument { Id = 11, KnowledgeId = 1, Status = AiKnowledgeDocumentStatus.Ready });
        knowledgeStore.GetAsync(1, Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeBase { Id = 1, Status = AiKnowledgeStatus.Enabled });
        accessGuard.CanAccessAsync(1, AiKnowledgeResourceAccess.ReadBit, Arg.Any<CancellationToken>()).Returns(true);
        compileStore.LoadStateAsync(1, 11, Arg.Any<CancellationToken>()).Returns(CompiledState());
        artifactReader.LoadTreeAsync(1, 11, Arg.Any<CancellationToken>()).Returns(
        [
            Node(1, null, "root", "根", 0, 1, "1"),
            Node(2, 1, "section", "第一章", 1, 1, "1.1"),
            Node(3, 2, "subsection", "小节", 2, 1, "1.1.1")
        ]);

        var slice = await reader.ReadAsync(new KnowledgeStructureQuery(7, 1, 11, null, 1));

        Assert.True(slice.Compiled);
        Assert.Equal(AiKnowledgeCompileStatus.Ready, slice.Status);
        Assert.Equal([1L, 2L], slice.Nodes.Select(node => node.NodeId));
        Assert.Equal("1.1.1", slice.NextPath);
    }

    [Fact]
    public async Task 已就绪分段_回表补齐分段号与文件名()
    {
        var reader = Builder();
        documentStore.GetDocumentAsync(11, Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeDocument { Id = 11, KnowledgeId = 1, Status = AiKnowledgeDocumentStatus.Ready });
        knowledgeStore.GetAsync(1, Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeBase { Id = 1, Status = AiKnowledgeStatus.Enabled });
        accessGuard.CanAccessAsync(1, AiKnowledgeResourceAccess.ReadBit, Arg.Any<CancellationToken>()).Returns(true);
        compileStore.LoadStateAsync(1, 11, Arg.Any<CancellationToken>()).Returns(CompiledState());
        artifactReader.LoadTreeAsync(1, 11, Arg.Any<CancellationToken>()).Returns(
        [
            Node(1, null, "root", "根", 0, 1, "1"),
            Node(2, 1, "section", "第一章", 1, 1, "1.1")
        ]);
        retrievalReadStore.ListReadyCitationRowsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(
            [
                new AiKnowledgeCitationRow(1, 1, 11, 7, "正文", "甲.md", "CODE-A", "库A",
                    10, 0, 4, "一、根", 2, null, string.Empty)
            ]);

        var slice = await reader.ReadAsync(new KnowledgeStructureQuery(7, 1, 11, null, 1));

        var node = slice.Nodes.Single(item => item.NodeId == 1);
        var meta = Assert.Single(node.Chunks!);
        Assert.Equal(1L, meta.ChunkId);
        Assert.Equal(7, meta.ChunkNo);
        Assert.Equal("甲.md", meta.FileName);
        Assert.Equal("一、根", meta.Heading);
    }

    private KnowledgeStructureReader Builder()
        => new KnowledgeStructureReader(compileStore, artifactReader, documentStore, knowledgeStore,
            accessGuard, retrievalReadStore, Options.Create(new AiRagOptions()));

    private static AiKnowledgeStructureNode Node(long id, long? parentId, string type, string title,
        int level, int orderNo, string path)
    {
        var node = AiKnowledgeStructureNode.Create(1, 11, parentId, type, title, level, orderNo, path,
            pageNo: null, chunkRefs: [1]);
        node.Id = id;
        return node;
    }

    private static AiKnowledgeCompileState CompiledState()
    {
        var state = AiKnowledgeCompileState.Create(1, 11);
        state.Status = AiKnowledgeCompileStatus.Ready;
        state.ArtifactIndexGeneration = 1;
        return state;
    }
}
