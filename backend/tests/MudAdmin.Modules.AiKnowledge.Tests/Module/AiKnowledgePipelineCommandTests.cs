using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Chunking.Pipeline;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.Modules.AiKnowledge.ReadModels;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Pipelines;

/// <summary>
/// 切块管线设置端用例：DSL 严格解析、模板快照规范化与可复算哈希、绑定强 CAS 与幂等、
/// 人工边界提交期结构校验。对应 docs/PRD/AI知识库-Bug修复与功能完善方案.md FR-KB-03/04。
/// </summary>
public sealed class AiKnowledgePipelineCommandTests
{
    private const string ValidDslJson =
        "{\"version\":1,\"operators\":[{\"op\":\"split\",\"mode\":\"length\",\"size\":500},{\"op\":\"merge\",\"mode\":\"by_size\",\"target_chars\":600}]}";

    [Fact]
    public async Task 新建DSL管线应固化版本并稳定哈希()
    {
        var knowledge = Knowledge();
        var (handler, pipelineStore, added) = CreateHandler(knowledge, 1, 2);

        var first = await handler.Handle(CreateDslCommand(), default);
        var second = await handler.Handle(CreateDslCommand(name: "DSL 管线二"), default);

        Assert.Equal(1, first.PipelineVersion);
        Assert.Equal(2, second.PipelineVersion);
        Assert.Equal("dsl", first.Kind);
        Assert.Null(first.TemplateSnapshotJson);
        Assert.Equal(ValidDslJson.Trim(), first.DslJson);
        Assert.Equal(ChunkPipelineDsl.Parse(ValidDslJson).Hash, first.PipelineHash);
        Assert.True(first.Enabled);
        Assert.Equal(2, added.Count);
        Assert.All(added, entity => Assert.Equal(knowledge.Id, entity.KnowledgeId));
    }

    [Fact]
    public async Task 空白DSL应在落库前被拒绝()
    {
        var knowledge = Knowledge();
        var (handler, pipelineStore, _) = CreateHandler(knowledge, 1);

        foreach (var dsl in new[] { "", "   " })
        {
            await Assert.ThrowsAsync<ServiceException>(() =>
                handler.Handle(new CreateAiKnowledgeChunkPipelineCommand(knowledge.Id,
                    new AiKnowledgeChunkPipelineBo { Name = "空 DSL", Kind = "dsl", DslJson = dsl }), default)
                    .AsTask());
        }

        await pipelineStore.DidNotReceive().AddAsync(Arg.Any<AiKnowledgeChunkPipeline>(),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{\"version\":2,\"operators\":[{\"op\":\"split\",\"mode\":\"char\"}]}")]
    [InlineData("{\"version\":null,\"operators\":[{\"op\":\"split\",\"mode\":\"char\"}]}")]
    [InlineData("{\"version\":1,\"operators\":[]}")]
    [InlineData("{\"version\":1,\"extra\":1,\"operators\":[{\"op\":\"split\",\"mode\":\"char\"}]}")]
    [InlineData("{\"version\":1,\"operators\":[{\"op\":\"bogus\"}]}")]
    [InlineData("{\"version\":1,\"operators\":[{\"op\":\"split\",\"mode\":\"char\"},{\"op\":\"split\",\"mode\":\"char\"}]}")]
    [InlineData("{\"version\":1,\"operators\":[{\"op\":\"split\",\"mode\":\"char\",\"size\":100}]}")]
    [InlineData("{\"version\":1,\"operators\":[{\"op\":\"split\",\"mode\":\"length\",\"size\":null}]}")]
    [InlineData("{\"version\":1,\"operators\":[{\"op\":\"title_hierarchy\",\"levels\":2,\"root_as_heading\":1}]}")]
    public async Task 非法DSL应在落库前被拒绝(string dsl)
    {
        var knowledge = Knowledge();
        var (handler, pipelineStore, _) = CreateHandler(knowledge, 1);

        await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new CreateAiKnowledgeChunkPipelineCommand(knowledge.Id,
                new AiKnowledgeChunkPipelineBo { Name = "坏 DSL", Kind = "dsl", DslJson = dsl }), default).AsTask());

        await pipelineStore.DidNotReceive().NextVersionAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
        await pipelineStore.DidNotReceive().AddAsync(Arg.Any<AiKnowledgeChunkPipeline>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DSL算子数达到上限应通过而超过上限应拒绝()
    {
        var knowledge = Knowledge();
        var atLimit = BuildDsl(ChunkPipelineDsl.MaxOperators - 1);
        var overLimit = BuildDsl(ChunkPipelineDsl.MaxOperators);

        var (handler, pipelineStore, added) = CreateHandler(knowledge, 1);
        await handler.Handle(new CreateAiKnowledgeChunkPipelineCommand(knowledge.Id,
            new AiKnowledgeChunkPipelineBo { Name = "上限 DSL", Kind = "dsl", DslJson = atLimit }), default);
        Assert.Single(added);

        await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new CreateAiKnowledgeChunkPipelineCommand(knowledge.Id,
                new AiKnowledgeChunkPipelineBo { Name = "超长 DSL", Kind = "dsl", DslJson = overLimit }), default)
                .AsTask());
        Assert.Single(added);
    }

    [Fact]
    public async Task DSL类管线不得携带模板字段且模板类管线不得携带DSL()
    {
        var knowledge = Knowledge();
        var (handler, pipelineStore, _) = CreateHandler(knowledge, 1);

        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new CreateAiKnowledgeChunkPipelineCommand(knowledge.Id,
                new AiKnowledgeChunkPipelineBo
                {
                    Name = "混入模板的 DSL",
                    Kind = "dsl",
                    DslJson = ValidDslJson,
                    ChunkTargetChars = 800
                }), default).AsTask());
        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new CreateAiKnowledgeChunkPipelineCommand(knowledge.Id,
                new AiKnowledgeChunkPipelineBo { Name = "混入 DSL 的模板", Kind = "template", DslJson = ValidDslJson }),
                default).AsTask());
        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new CreateAiKnowledgeChunkPipelineCommand(knowledge.Id,
                new AiKnowledgeChunkPipelineBo { Name = "未知种类", Kind = "yaml" }), default).AsTask());

        await pipelineStore.DidNotReceive().AddAsync(Arg.Any<AiKnowledgeChunkPipeline>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 新建模板管线应产出固定键序快照与可复算哈希()
    {
        var knowledge = Knowledge();
        var (handler, _, added) = CreateHandler(knowledge, 1);

        var vo = await handler.Handle(new CreateAiKnowledgeChunkPipelineCommand(knowledge.Id,
            new AiKnowledgeChunkPipelineBo
            {
                Name = "论文管线",
                Kind = "template",
                ChunkingPreset = " PAPER ",
                ChunkTargetChars = 800,
                ChunkOverlapChars = 100,
                ChunkOverlapPercent = 10,
                ParentChild = true,
                TableRowsPerChunk = 4
            }), default);

        const string expectedSnapshot =
            "{\"version\":1,\"preset\":\"paper\",\"target_chars\":800,\"overlap_chars\":100,"
            + "\"overlap_percent\":10,\"parent_child\":true,\"table_rows_per_chunk\":4}";
        Assert.Equal(expectedSnapshot, vo.TemplateSnapshotJson);
        Assert.Null(vo.DslJson);
        Assert.Equal(AiKnowledgeChunkPipelineExecution.ComputeTemplateHash(expectedSnapshot), vo.PipelineHash);
        Assert.Equal(expectedSnapshot, added[0].TemplateSnapshotJson);
        Assert.Equal("template", added[0].Kind);
    }

    [Fact]
    public async Task 模板快照应能反解回创建时的策略()
    {
        var knowledge = Knowledge();
        var (handler, _, added) = CreateHandler(knowledge, 1);
        await handler.Handle(new CreateAiKnowledgeChunkPipelineCommand(knowledge.Id,
            new AiKnowledgeChunkPipelineBo
            {
                Name = "反解校验",
                Kind = "template",
                ChunkingPreset = "laws",
                ChunkTargetChars = 900,
                ChunkOverlapChars = 120,
                ChunkOverlapPercent = 12,
                ParentChild = false,
                TableRowsPerChunk = 6
            }), default);

        var entity = added[0];
        var execution = AiKnowledgeChunkPipelineExecution.FromTemplate(entity.Id, entity.PipelineHash,
            entity.TemplateSnapshotJson!);
        var policy = execution.TemplatePolicy!;
        Assert.Null(execution.Dsl);
        Assert.Equal("laws", policy.Preset);
        Assert.Equal(900, policy.Sizing!.TargetChars);
        Assert.Equal(120, policy.Sizing.OverlapChars);
        Assert.Equal(12, policy.OverlapPercent);
        Assert.False(policy.ParentChild);
        Assert.Equal(6, policy.TableRowsPerChunk);
    }

    [Fact]
    public async Task 最小模板快照应只含版本且可重复创建同哈希()
    {
        var knowledge = Knowledge();
        var (handler, _, _) = CreateHandler(knowledge, 1, 2);

        var first = await handler.Handle(new CreateAiKnowledgeChunkPipelineCommand(knowledge.Id,
            new AiKnowledgeChunkPipelineBo { Name = "空模板一", Kind = "template" }), default);
        var second = await handler.Handle(new CreateAiKnowledgeChunkPipelineCommand(knowledge.Id,
            new AiKnowledgeChunkPipelineBo { Name = "空模板二", Kind = "template" }), default);

        Assert.Equal("{\"version\":1}", first.TemplateSnapshotJson);
        Assert.Equal(first.PipelineHash, second.PipelineHash);
        Assert.Equal(2, second.PipelineVersion);
    }

    [Fact]
    public async Task 未知预设或非法分块数值应被拒绝且不落库()
    {
        var knowledge = Knowledge();
        var (handler, pipelineStore, _) = CreateHandler(knowledge, 1);

        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new CreateAiKnowledgeChunkPipelineCommand(knowledge.Id,
                new AiKnowledgeChunkPipelineBo { Name = "未知预设", Kind = "template", ChunkingPreset = "nope" }),
                default).AsTask());
        await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new CreateAiKnowledgeChunkPipelineCommand(knowledge.Id,
                new AiKnowledgeChunkPipelineBo
                {
                    Name = "重叠过大",
                    Kind = "template",
                    ChunkTargetChars = 200,
                    ChunkOverlapChars = 200
                }), default).AsTask());

        await pipelineStore.DidNotReceive().AddAsync(Arg.Any<AiKnowledgeChunkPipeline>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 绑定管线应触发整库重建且重复提交保持幂等()
    {
        var knowledge = Knowledge();
        var store = Substitute.For<IAiKnowledgeStore>();
        store.GetAsync(knowledge.Id, Arg.Any<CancellationToken>()).Returns(knowledge);
        store.UpdateAsync(Arg.Any<AiKnowledgeBase>(), true, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var pipelineStore = Substitute.For<IAiKnowledgeChunkPipelineStore>();
        var pipeline = AiKnowledgeChunkPipeline.Create(knowledge.Id, "DSL 管线", "dsl", null, ValidDslJson, 1, "hash");
        pipeline.Id = 55;
        pipelineStore.GetAsync(pipeline.Id, Arg.Any<CancellationToken>()).Returns(pipeline);
        var handler = new BindAiKnowledgeChunkPipelineCommandHandler(store, pipelineStore,
            Substitute.For<IAiKnowledgeAccessGuard>(), TimeProvider.System);

        var version = knowledge.Version!.Value;
        Assert.True(await handler.Handle(Bind(pipeline.Id, version), default));
        await store.Received(1).UpdateAsync(Arg.Any<AiKnowledgeBase>(), true, Arg.Any<DateTime>(),
            Arg.Any<CancellationToken>());

        // 同一实例再次提交同一绑定：BindActivePipeline 判定无变化，不触发无意义的全库重建。
        Assert.True(await handler.Handle(Bind(pipeline.Id, version), default));
        await store.Received(1).UpdateAsync(Arg.Any<AiKnowledgeBase>(), true, Arg.Any<DateTime>(),
            Arg.Any<CancellationToken>());
        Assert.Equal(pipeline.Id, knowledge.ActivePipelineVersionId!.Value);
    }

    [Fact]
    public async Task 绑定应拒绝跨库管线与过期表单并在CAS失败时冲突()
    {
        var knowledge = Knowledge();
        var store = Substitute.For<IAiKnowledgeStore>();
        store.GetAsync(knowledge.Id, Arg.Any<CancellationToken>()).Returns(knowledge);
        var pipelineStore = Substitute.For<IAiKnowledgeChunkPipelineStore>();
        var foreign = AiKnowledgeChunkPipeline.Create(999, "他库管线", "dsl", null, ValidDslJson, 1, "hash");
        foreign.Id = 77;
        pipelineStore.GetAsync(foreign.Id, Arg.Any<CancellationToken>()).Returns(foreign);
        var handler = new BindAiKnowledgeChunkPipelineCommandHandler(store, pipelineStore,
            Substitute.For<IAiKnowledgeAccessGuard>(), TimeProvider.System);

        var version = knowledge.Version!.Value;
        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(Bind(foreign.Id, version), default).AsTask());
        await store.DidNotReceive().UpdateAsync(Arg.Any<AiKnowledgeBase>(), Arg.Any<bool>(),
            Arg.Any<DateTime>(), Arg.Any<CancellationToken>());

        // 表单停留期间库行已被他人修改 → 强 CAS 直接冲突，不做弱更新。
        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            handler.Handle(Bind(foreign.Id, version + 1), default).AsTask());

        var own = AiKnowledgeChunkPipeline.Create(knowledge.Id, "本库管线", "dsl", null, ValidDslJson, 1, "hash");
        own.Id = 88;
        pipelineStore.GetAsync(own.Id, Arg.Any<CancellationToken>()).Returns(own);
        store.UpdateAsync(Arg.Any<AiKnowledgeBase>(), true, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(false);
        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            handler.Handle(Bind(own.Id, version), default).AsTask());
    }

    [Fact]
    public async Task 解绑管线应回到库级配置并触发整库重建()
    {
        var knowledge = Knowledge();
        knowledge.BindActivePipeline(11);
        var store = Substitute.For<IAiKnowledgeStore>();
        store.GetAsync(knowledge.Id, Arg.Any<CancellationToken>()).Returns(knowledge);
        store.UpdateAsync(Arg.Any<AiKnowledgeBase>(), true, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var handler = new BindAiKnowledgeChunkPipelineCommandHandler(store,
            Substitute.For<IAiKnowledgeChunkPipelineStore>(), Substitute.For<IAiKnowledgeAccessGuard>(),
            TimeProvider.System);

        Assert.True(await handler.Handle(new BindAiKnowledgeChunkPipelineCommand(knowledge.Id,
            new AiKnowledgePipelineBindingBo
            {
                Version = knowledge.Version!.Value,
                PipelineVersionId = null
            }), default));

        Assert.Null(knowledge.ActivePipelineVersionId);
        await store.Received(1).UpdateAsync(Arg.Any<AiKnowledgeBase>(), true, Arg.Any<DateTime>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 删除未绑定版本应删除成功且生效版本应被拒绝()
    {
        var knowledge = Knowledge();
        knowledge.BindActivePipeline(55);
        var store = Substitute.For<IAiKnowledgeStore>();
        store.GetAsync(knowledge.Id, Arg.Any<CancellationToken>()).Returns(knowledge);
        var pipelineStore = Substitute.For<IAiKnowledgeChunkPipelineStore>();
        pipelineStore.DeleteAsync(knowledge.Id, 66, Arg.Any<CancellationToken>()).Returns(true);
        var handler = new DeleteAiKnowledgeChunkPipelineCommandHandler(store, pipelineStore,
            Substitute.For<IAiKnowledgeAccessGuard>());

        Assert.True(await handler.Handle(new DeleteAiKnowledgeChunkPipelineCommand(knowledge.Id, 66), default));
        await pipelineStore.Received(1).DeleteAsync(knowledge.Id, 66, Arg.Any<CancellationToken>());

        // 生效中的版本是库级唯一事实源：必须先解绑再删除。
        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new DeleteAiKnowledgeChunkPipelineCommand(knowledge.Id, 55), default).AsTask());
        await pipelineStore.DidNotReceive().DeleteAsync(knowledge.Id, 55, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 删除不存在或跨库的版本应报错且不触达他库数据()
    {
        var knowledge = Knowledge();
        var store = Substitute.For<IAiKnowledgeStore>();
        store.GetAsync(knowledge.Id, Arg.Any<CancellationToken>()).Returns(knowledge);
        var pipelineStore = Substitute.For<IAiKnowledgeChunkPipelineStore>();
        pipelineStore.DeleteAsync(knowledge.Id, 99, Arg.Any<CancellationToken>()).Returns(false);
        var handler = new DeleteAiKnowledgeChunkPipelineCommandHandler(store, pipelineStore,
            Substitute.For<IAiKnowledgeAccessGuard>());

        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new DeleteAiKnowledgeChunkPipelineCommand(knowledge.Id, 99), default).AsTask());

        // 存储层按 knowledge_id 过滤：他库版本行删除影响 0 行 → 报错而非误删。
        pipelineStore.DeleteAsync(999, 99, Arg.Any<CancellationToken>()).Returns(false);
        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new DeleteAiKnowledgeChunkPipelineCommand(999, 99), default).AsTask());
    }

    [Fact]
    public async Task 提交人工边界应结构预检并调用文档重跑()
    {
        var documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
        const string json = "{\"version\":1,\"boundaries\":[{\"start\":0,\"end\":10}]}";
        documentStore.ApplyManualBoundariesAsync(100, 501, json, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var handler = new ReplaceAiKnowledgeDocumentManualBoundariesCommandHandler(documentStore,
            Substitute.For<IAiKnowledgeAccessGuard>(), TimeProvider.System);

        Assert.True(await handler.Handle(new ReplaceAiKnowledgeDocumentManualBoundariesCommand(100, 501,
            new AiKnowledgeManualBoundariesBo { BoundariesJson = $"  {json}  " }), default));

        await documentStore.Received(1).ApplyManualBoundariesAsync(100, 501, json, Arg.Any<DateTime>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非法人工边界应在提交期给出可读原因且不触达存储()
    {
        var documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
        var handler = new ReplaceAiKnowledgeDocumentManualBoundariesCommandHandler(documentStore,
            Substitute.For<IAiKnowledgeAccessGuard>(), TimeProvider.System);

        await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new ReplaceAiKnowledgeDocumentManualBoundariesCommand(100, 501,
                new AiKnowledgeManualBoundariesBo { BoundariesJson = "{" }), default).AsTask());
        await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new ReplaceAiKnowledgeDocumentManualBoundariesCommand(100, 501,
                new AiKnowledgeManualBoundariesBo
                {
                    // end 不大于 start：结构问题在提交期拒绝，可读原因先于索引期坐标复验暴露。
                    BoundariesJson = "{\"version\":1,\"boundaries\":[{\"start\":10,\"end\":10}]}"
                }), default).AsTask());
        await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new ReplaceAiKnowledgeDocumentManualBoundariesCommand(100, 501,
                new AiKnowledgeManualBoundariesBo
                {
                    BoundariesJson = "{\"version\":1,\"boundaries\":[],\"extra\":1}"
                }), default).AsTask());

        await documentStore.DidNotReceive().ApplyManualBoundariesAsync(Arg.Any<long>(), Arg.Any<long>(),
            Arg.Any<string?>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 空人工边界应清除且文档不存在时应报错()
    {
        var documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
        documentStore.ApplyManualBoundariesAsync(100, 501, null, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(true);
        documentStore.ApplyManualBoundariesAsync(100, 502, null, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(false);
        var handler = new ReplaceAiKnowledgeDocumentManualBoundariesCommandHandler(documentStore,
            Substitute.For<IAiKnowledgeAccessGuard>(), TimeProvider.System);

        Assert.True(await handler.Handle(new ReplaceAiKnowledgeDocumentManualBoundariesCommand(100, 501,
            new AiKnowledgeManualBoundariesBo { BoundariesJson = "   " }), default));
        await documentStore.Received(1).ApplyManualBoundariesAsync(100, 501, null, Arg.Any<DateTime>(),
            Arg.Any<CancellationToken>());

        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new ReplaceAiKnowledgeDocumentManualBoundariesCommand(100, 502,
                new AiKnowledgeManualBoundariesBo()), default).AsTask());
    }

    [Fact]
    public async Task 管线列表查询应要求管理位并映射版本行()
    {
        var guard = Substitute.For<IAiKnowledgeAccessGuard>();
        guard.EnsureAsync(100, AiKnowledgeResourceAccess.ManageBit, Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        var pipelineStore = Substitute.For<IAiKnowledgeChunkPipelineStore>();
        var pipeline = AiKnowledgeChunkPipeline.Create(100, "DSL 管线", "dsl", null, ValidDslJson, 1, "hash");
        pipelineStore.ListAsync(100, Arg.Any<CancellationToken>()).Returns([pipeline]);
        var handler = new GetAiKnowledgeChunkPipelinesQueryHandler(pipelineStore, guard);

        var rows = await handler.Handle(new GetAiKnowledgeChunkPipelinesQuery(100), default);

        var row = Assert.Single(rows);
        Assert.Equal(pipeline.Id, row.Id);
        Assert.Equal(100, row.KnowledgeId);
        Assert.Equal("DSL 管线", row.Name);
        Assert.Equal("dsl", row.Kind);
        Assert.Equal(1, row.PipelineVersion);
        Assert.Equal("hash", row.PipelineHash);
        Assert.Null(row.TemplateSnapshotJson);
        Assert.Equal(ValidDslJson, row.DslJson);
    }

    private static CreateAiKnowledgeChunkPipelineCommand CreateDslCommand(long knowledgeId = 100, string name = "DSL 管线")
        => new(knowledgeId, new AiKnowledgeChunkPipelineBo { Name = name, Kind = "dsl", DslJson = ValidDslJson });

    private static BindAiKnowledgeChunkPipelineCommand Bind(long pipelineVersionId, int version)
        => new(100, new AiKnowledgePipelineBindingBo { Version = version, PipelineVersionId = pipelineVersionId });

    /// <summary>构造 1 个 split 源算子 + <paramref name="transformCount"/> 个 filter 变换算子的 DSL。</summary>
    private static string BuildDsl(int transformCount)
    {
        var transforms = string.Join(",",
            Enumerable.Range(0, transformCount).Select(_ => "{\"op\":\"filter\",\"mode\":\"drop_empty\"}"));
        return $"{{\"version\":1,\"operators\":[{{\"op\":\"split\",\"mode\":\"char\"}},{transforms}]}}";
    }

    private static (CreateAiKnowledgeChunkPipelineCommandHandler Handler,
        IAiKnowledgeChunkPipelineStore PipelineStore, List<AiKnowledgeChunkPipeline> Added)
        CreateHandler(AiKnowledgeBase knowledge, params int[] nextVersions)
    {
        var store = Substitute.For<IAiKnowledgeStore>();
        store.GetAsync(knowledge.Id, Arg.Any<CancellationToken>()).Returns(knowledge);
        var pipelineStore = Substitute.For<IAiKnowledgeChunkPipelineStore>();
        var pendingVersions = new Queue<int>(nextVersions);
        pipelineStore.NextVersionAsync(knowledge.Id, Arg.Any<CancellationToken>())
            .Returns(_ => pendingVersions.Dequeue());
        var added = new List<AiKnowledgeChunkPipeline>();
        pipelineStore.AddAsync(Arg.Do<AiKnowledgeChunkPipeline>(added.Add), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        return (new CreateAiKnowledgeChunkPipelineCommandHandler(store, pipelineStore,
            Substitute.For<IAiKnowledgeAccessGuard>(), Options.Create(new AiRagOptions())), pipelineStore, added);
    }

    private static AiKnowledgeBase Knowledge()
    {
        var knowledge = AiKnowledgeBase.Create("测试库", null, "embedding-model", 1, "KB-PIPELINE");
        knowledge.Id = 100;
        return knowledge;
    }
}
