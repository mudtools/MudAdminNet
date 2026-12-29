using FreeSql;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.Modules.AiKnowledge.Persistence.Indexing;
using MudAdmin.Modules.AiKnowledge.Persistence.Stores;
using MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.ReadModels;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using NSubstitute;
using System.Runtime.InteropServices;

namespace MudAdmin.Modules.AiKnowledge.Tests.Queries;

/// <summary>
///后端回归：跨库文档队列 / 死信分页 / 运行期诊断 / 跨库批量重跑 / OCR 失败分类落库。
/// 可见性用真实 SQLite 子查询下推，能力位用受控替身，避免只测内存过滤。
/// </summary>
public sealed class AiKnowledgeOpsSqliteTests : IDisposable
{
    private const long VisibleKnowledgeId = 100;
    private const long SecondVisibleKnowledgeId = 102;
    private const long HiddenKnowledgeId = 101;
    private static readonly DateTime BaseTime = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(),
        $"mudadmin_ai_ops_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public AiKnowledgeOpsSqliteTests()
    {
        File.Copy(SqliteSchemaTemplate.Get(GetType().FullName, fsql =>
        {
            new AiKnowledgeEntityMappings().Apply(fsql);
            fsql.CodeFirst.SyncStructure<AiKnowledgeBase>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeDocument>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeVectorDelete>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeOcrSnapshot>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeOcrCorrection>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeOcrPublishTask>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeVectorTarget>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeVectorOutbox>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeChunk>();
        }), _dbPath, overwrite: true);
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false).Build();
        new AiKnowledgeEntityMappings().Apply(_fsql);
        _fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 跨库文档队列应下推可见性并按更新时间倒序分页()
    {
        await SeedKnowledgeAsync(VisibleKnowledgeId, "可见库");
        await SeedKnowledgeAsync(HiddenKnowledgeId, "隐藏库");
        await SeedDocumentAsync(VisibleKnowledgeId, 200, "新文档.txt", "C-200", AiKnowledgeDocumentStatus.Ready,
            AiKnowledgeVectorSyncStatus.Synced, BaseTime.AddMinutes(2));
        await SeedDocumentAsync(VisibleKnowledgeId, 201, "旧文档.txt", "C-201", AiKnowledgeDocumentStatus.Failed,
            AiKnowledgeVectorSyncStatus.Failed, BaseTime.AddMinutes(1), ocrFailureKind: "NoTextFound");
        await SeedDocumentAsync(HiddenKnowledgeId, 202, "越权文档.txt", "C-202", AiKnowledgeDocumentStatus.Ready,
            AiKnowledgeVectorSyncStatus.Synced, BaseTime.AddMinutes(3));

        var handler = new GetAiKnowledgeOpsDocumentsQueryHandler(_fsql, Guard([VisibleKnowledgeId]));
        var result = await handler.Handle(new GetAiKnowledgeOpsDocumentsQuery(Page(1, 10), null, null, null, null,
            null, false, false), CancellationToken.None);

        Assert.Equal(2, result.Total);
        Assert.Equal([200L, 201L], result.Rows.Select(row => row.Id));
        Assert.All(result.Rows, row => Assert.True(row.CanReprocess));
        Assert.Null(result.Rows.Single(row => row.Id == 200).OcrFailureKind);
        Assert.Equal("NoTextFound", result.Rows.Single(row => row.Id == 201).OcrFailureKind);
    }

    [Fact]
    public async Task OCR失败分类筛选应只返回匹配行且与计数口径一致()
    {
        await SeedKnowledgeAsync(VisibleKnowledgeId, "可见库");
        await SeedDocumentAsync(VisibleKnowledgeId, 200, "无文本.txt", "C-200", AiKnowledgeDocumentStatus.Failed,
            AiKnowledgeVectorSyncStatus.Failed, BaseTime, ocrFailureKind: "NoTextFound");
        await SeedDocumentAsync(VisibleKnowledgeId, 201, "预算耗尽.txt", "C-201", AiKnowledgeDocumentStatus.Failed,
            AiKnowledgeVectorSyncStatus.Failed, BaseTime.AddMinutes(1), ocrFailureKind: "BudgetExhausted");
        await SeedDocumentAsync(VisibleKnowledgeId, 202, "正常.txt", "C-202", AiKnowledgeDocumentStatus.Ready,
            AiKnowledgeVectorSyncStatus.Synced, BaseTime.AddMinutes(2));

        var handler = new GetAiKnowledgeOpsDocumentsQueryHandler(_fsql, Guard([VisibleKnowledgeId]));
        var result = await handler.Handle(new GetAiKnowledgeOpsDocumentsQuery(Page(1, 10), null, null, null, null,
            null, false, false, "NoTextFound"), CancellationToken.None);

        var row = Assert.Single(result.Rows);
        Assert.Equal(200L, row.Id);
        Assert.Equal(1, result.Total);
    }

    [Fact]
    public async Task 无编辑权限时行级能力位应为false()
    {
        await SeedKnowledgeAsync(VisibleKnowledgeId, "可见库");
        await SeedDocumentAsync(VisibleKnowledgeId, 200, "文档.txt", "C-200", AiKnowledgeDocumentStatus.Failed,
            AiKnowledgeVectorSyncStatus.Failed, BaseTime);

        var handler = new GetAiKnowledgeOpsDocumentsQueryHandler(_fsql, Guard([VisibleKnowledgeId], canEdit: false));
        var result = await handler.Handle(new GetAiKnowledgeOpsDocumentsQuery(Page(1, 10), null, null, null, null,
            null, false, false), CancellationToken.None);

        var row = Assert.Single(result.Rows);
        Assert.False(row.CanReprocess);
        Assert.False(row.CanRemove);
    }

    [Fact]
    public async Task 死信列表应只列已死信墓碑并跟随重置能力位()
    {
        await SeedKnowledgeAsync(VisibleKnowledgeId, "可见库");
        await SeedKnowledgeAsync(HiddenKnowledgeId, "隐藏库");
        await SeedVectorDeleteAsync(900, VisibleKnowledgeId, 200, BaseTime.AddMinutes(2), BaseTime.AddMinutes(2));
        await SeedVectorDeleteAsync(901, VisibleKnowledgeId, 201, BaseTime.AddMinutes(1), BaseTime.AddMinutes(1));
        await SeedVectorDeleteAsync(902, HiddenKnowledgeId, 202, BaseTime.AddMinutes(3), BaseTime.AddMinutes(3));
        // 未到死信的墓碑不应出现（即便可见）。
        await SeedVectorDeleteAsync(903, VisibleKnowledgeId, 203, BaseTime, deadLetteredAtValue: null);

        var handler = new GetAiKnowledgeVectorDeletesQueryHandler(_fsql,
            Guard([VisibleKnowledgeId], canEdit: false));
        var result = await handler.Handle(new GetAiKnowledgeVectorDeletesQuery(Page(1, 10), null, null),
            CancellationToken.None);

        Assert.Equal(2, result.Total);
        Assert.Equal([900L, 901L], result.Rows.Select(row => row.Id));
        Assert.All(result.Rows, row =>
        {
            Assert.False(row.CanReset);
            Assert.Equal("Fake", row.Provider);
        });
    }

    [Fact]
    public async Task 队列总览应按状态与向量状态双维度计数且只统计可见库()
    {
        await SeedKnowledgeAsync(VisibleKnowledgeId, "可见库");
        await SeedKnowledgeAsync(HiddenKnowledgeId, "隐藏库");
        await SeedDocumentAsync(VisibleKnowledgeId, 200, "就绪.txt", "C-200", AiKnowledgeDocumentStatus.Ready,
            AiKnowledgeVectorSyncStatus.Synced, BaseTime.AddMinutes(3));
        await SeedDocumentAsync(VisibleKnowledgeId, 201, "失败.txt", "C-201", AiKnowledgeDocumentStatus.Failed,
            AiKnowledgeVectorSyncStatus.Failed, BaseTime.AddMinutes(2));
        await SeedDocumentAsync(VisibleKnowledgeId, 204, "排队.txt", "C-204", AiKnowledgeDocumentStatus.Pending,
            AiKnowledgeVectorSyncStatus.Pending, BaseTime.AddMinutes(1));
        await SeedDocumentAsync(HiddenKnowledgeId, 202, "越权.txt", "C-202", AiKnowledgeDocumentStatus.Ready,
            AiKnowledgeVectorSyncStatus.Synced, BaseTime);
        await SeedVectorDeleteAsync(900, VisibleKnowledgeId, 200, BaseTime, BaseTime);
        await SeedVectorDeleteAsync(902, HiddenKnowledgeId, 202, BaseTime, BaseTime);

        var handler = new GetAiKnowledgeOpsSummaryQueryHandler(_fsql, Guard([VisibleKnowledgeId]));
        var summary = await handler.Handle(new GetAiKnowledgeOpsSummaryQuery(), CancellationToken.None);

        Assert.Equal(3, summary.Total);
        Assert.Equal(1, summary.Ready);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(1, summary.Pending);
        Assert.Equal(0, summary.Processing);
        Assert.Equal(0, summary.Cancelled);
        Assert.Equal(1, summary.VectorSynced);
        Assert.Equal(1, summary.VectorFailed);
        Assert.Equal(1, summary.VectorPending);
        Assert.Equal(1, summary.DeadLettered);
    }

    [Fact]
    public async Task 运行期诊断应反映配置快照风险水位与引擎可用性()
    {
        await SeedKnowledgeAsync(VisibleKnowledgeId, "可见库");
        await SeedDocumentAsync(VisibleKnowledgeId, 200, "大文档.txt", "C-200", AiKnowledgeDocumentStatus.Ready,
            AiKnowledgeVectorSyncStatus.Synced, BaseTime, chunkCount: 80);
        var vectorOptions = new AiVectorStoreOptions
        {
            Provider = OpsVectorStore.ProviderName,
            CollectionPrefix = "mud",
            BuiltInMaxChunks = 200
        };
        var services = Services(new AiRagOptions(), vectorOptions);
        var engine = Substitute.For<IDocumentOcrEngine>();
        engine.IsAvailable.Returns(false);
        engine.UnavailableReason.Returns("模型文件缺失");

        var handler = new GetAiKnowledgeOpsStatusQueryHandler(services, _fsql,
            Guard([VisibleKnowledgeId]), engine,
            services.GetRequiredService<IOptions<AiRagOptions>>(),
            services.GetRequiredService<IOptions<AiVectorStoreOptions>>());
        var status = await handler.Handle(new GetAiKnowledgeOpsStatusQuery(), CancellationToken.None);

        Assert.Equal(OpsVectorStore.ProviderName, status.Provider);
        Assert.True(status.Healthy);
        Assert.Equal(80, status.BuiltInMaxDocumentChunks);
        Assert.Equal(0.4d, status.BuiltInRiskLevel);
        Assert.False(status.EngineAvailable);
        Assert.Equal("模型文件缺失", status.EngineUnavailableReason);
        Assert.True(status.RestartRequired);
        services.Dispose();
    }

    [Fact]
    public async Task 内置库规模超阈值时应给出迁移建议并暴露关键词回退率()
    {
        await SeedKnowledgeAsync(VisibleKnowledgeId, "可见库");
        await SeedKnowledgeAsync(HiddenKnowledgeId, "隐藏库");
        // 规模口径只统计「已发布且文档就绪」的分段：未就绪文档的分段不计入。
        await SeedPublishedDocumentAsync(VisibleKnowledgeId, 201);
        for (var index = 1; index <= 3; index++)
        {
            await SeedChunkAsync(index, VisibleKnowledgeId, 201);
        }
        await SeedDocumentAsync(VisibleKnowledgeId, 209, "排队中文档.txt", "C-209",
            AiKnowledgeDocumentStatus.Pending, AiKnowledgeVectorSyncStatus.Pending, BaseTime);
        await SeedChunkAsync(4, VisibleKnowledgeId, 209);
        // 隐藏库的分段不得计入规模口径（可见性下推）。
        await SeedPublishedDocumentAsync(HiddenKnowledgeId, 202);
        await SeedChunkAsync(5, HiddenKnowledgeId, 202);

        var vectorOptions = new AiVectorStoreOptions
        {
            Provider = AiVectorStoreOptions.BuiltIn,
            CollectionPrefix = "mud"
        };
        var rag = new AiRagOptions { BuiltInVectorScaleWarningChunks = 2 };
        var services = Services(rag, vectorOptions,
            new BuiltInVectorStore(_fsql, Options.Create(vectorOptions), Options.Create(rag),
                NullLogger<BuiltInVectorStore>.Instance));

        var handler = new GetAiKnowledgeOpsStatusQueryHandler(services, _fsql,
            Guard([VisibleKnowledgeId]), Substitute.For<IDocumentOcrEngine>(),
            services.GetRequiredService<IOptions<AiRagOptions>>(),
            services.GetRequiredService<IOptions<AiVectorStoreOptions>>());
        var status = await handler.Handle(new GetAiKnowledgeOpsStatusQuery(), CancellationToken.None);

        Assert.Equal(3, status.VisibleChunks);
        Assert.Equal(2, status.BuiltInScaleWarningChunks);
        Assert.Contains("建议迁移 PgVector/Qdrant", status.VectorScaleAdvice);
        Assert.Equal(AiKnowledgeMetrics.KeywordSearchCountValue, status.KeywordSearchCount);
        Assert.Equal(AiKnowledgeMetrics.KeywordLikeFallbackCountValue, status.KeywordLikeFallbackCount);
        Assert.InRange(status.KeywordFallbackRate, 0d, 1d);
        // 索引侧降级累计与指标静态值同源，保证运维状态不另造口径。
        Assert.Equal(AiKnowledgeMetrics.TokenizerFallbackCountValue, status.TokenizerFallbackCount);
        Assert.Equal(AiKnowledgeMetrics.EmbeddingDegradedBlocksValue, status.EmbeddingDegradedBlocks);
        Assert.Equal(AiKnowledgeMetrics.ChunkingFallbackCountValue, status.ChunkingFallbackCount);

        // 未超阈值（或关闭告警）时不产生迁移建议，避免噪声诊断。
        services.Dispose();
        var quietServices = Services(new AiRagOptions(), vectorOptions,
            new BuiltInVectorStore(_fsql, Options.Create(vectorOptions), Options.Create(new AiRagOptions()),
                NullLogger<BuiltInVectorStore>.Instance));
        var quietHandler = new GetAiKnowledgeOpsStatusQueryHandler(quietServices, _fsql,
            Guard([VisibleKnowledgeId]), Substitute.For<IDocumentOcrEngine>(),
            quietServices.GetRequiredService<IOptions<AiRagOptions>>(),
            quietServices.GetRequiredService<IOptions<AiVectorStoreOptions>>());
        var quiet = await quietHandler.Handle(new GetAiKnowledgeOpsStatusQuery(), CancellationToken.None);
        Assert.Null(quiet.VectorScaleAdvice);
        quietServices.Dispose();
    }

    [Fact]
    public async Task 跨库批量重跑应按库分组部分成功且未匹配id留痕()
    {
        await SeedKnowledgeAsync(VisibleKnowledgeId, "可见库");
        await SeedKnowledgeAsync(SecondVisibleKnowledgeId, "次可见库");
        await SeedKnowledgeAsync(HiddenKnowledgeId, "隐藏库");
        await SeedDocumentAsync(VisibleKnowledgeId, 200, "甲.txt", "C-200", AiKnowledgeDocumentStatus.Failed,
            AiKnowledgeVectorSyncStatus.Failed, BaseTime);
        await SeedDocumentAsync(VisibleKnowledgeId, 201, "乙.txt", "C-201", AiKnowledgeDocumentStatus.Failed,
            AiKnowledgeVectorSyncStatus.Failed, BaseTime);
        await SeedDocumentAsync(SecondVisibleKnowledgeId, 202, "丙.txt", "C-202", AiKnowledgeDocumentStatus.Failed,
            AiKnowledgeVectorSyncStatus.Failed, BaseTime);
        await SeedDocumentAsync(HiddenKnowledgeId, 203, "越权.txt", "C-203", AiKnowledgeDocumentStatus.Failed,
            AiKnowledgeVectorSyncStatus.Failed, BaseTime);

        var mediator = Substitute.For<IMediator>();
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<BatchReprocessAiKnowledgeDocumentsCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                var command = call.Arg<BatchReprocessAiKnowledgeDocumentsCommand>();
                var failures = command.DocumentIds.Where(id => id == 201)
                    .Select(id => new AiKnowledgeBatchFailure(id, "文档正在索引中"))
                    .ToArray();
                return ValueTask.FromResult(new AiKnowledgeBatchResultVo(
                    command.DocumentIds.Count - failures.Length, failures));
            });

        var handler = new CrossKnowledgeBatchReprocessCommandHandler(_fsql, mediator,
            Guard([VisibleKnowledgeId, SecondVisibleKnowledgeId]));
        var result = await handler.Handle(
            new CrossKnowledgeBatchReprocessCommand([203, 202, 200, 201, 999]), CancellationToken.None);

        // 两个可见库各自成组；不可见库的 203 与不存在的 999 都按「不存在」留痕，不泄露存在性。
        Assert.Equal(2, result.Succeeded);
        Assert.Contains(result.Failures, failure =>
            failure.DocumentId == 201 && failure.Reason == "文档正在索引中");
        Assert.Contains(result.Failures, failure => failure.DocumentId == 203 &&
            failure.Reason == AiKnowledgeBatchRunner.NotFoundReason);
        Assert.Contains(result.Failures, failure => failure.DocumentId == 999 &&
            failure.Reason == AiKnowledgeBatchRunner.NotFoundReason);

        var batchCalls = mediator.ReceivedCalls()
            .Count(call => call.GetMethodInfo().Name == nameof(IMediator.Send)
                           && call.GetArguments()[0] is BatchReprocessAiKnowledgeDocumentsCommand);
        Assert.Equal(2, batchCalls);
    }

    [Fact]
    public async Task 跨库批量删除应按库分组部分成功且未匹配id留痕()
    {
        await SeedKnowledgeAsync(VisibleKnowledgeId, "可见库");
        await SeedKnowledgeAsync(SecondVisibleKnowledgeId, "次可见库");
        await SeedKnowledgeAsync(HiddenKnowledgeId, "隐藏库");
        await SeedDocumentAsync(VisibleKnowledgeId, 200, "甲.txt", "C-200", AiKnowledgeDocumentStatus.Failed,
            AiKnowledgeVectorSyncStatus.Failed, BaseTime);
        await SeedDocumentAsync(VisibleKnowledgeId, 201, "乙.txt", "C-201", AiKnowledgeDocumentStatus.Failed,
            AiKnowledgeVectorSyncStatus.Failed, BaseTime);
        await SeedDocumentAsync(SecondVisibleKnowledgeId, 202, "丙.txt", "C-202", AiKnowledgeDocumentStatus.Failed,
            AiKnowledgeVectorSyncStatus.Failed, BaseTime);
        await SeedDocumentAsync(HiddenKnowledgeId, 203, "越权.txt", "C-203", AiKnowledgeDocumentStatus.Failed,
            AiKnowledgeVectorSyncStatus.Failed, BaseTime);

        var mediator = Substitute.For<IMediator>();
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<BatchRemoveAiKnowledgeDocumentsCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                var command = call.Arg<BatchRemoveAiKnowledgeDocumentsCommand>();
                var failures = command.DocumentIds.Where(id => id == 201)
                    .Select(id => new AiKnowledgeBatchFailure(id, "文档正在索引中"))
                    .ToArray();
                return ValueTask.FromResult(new AiKnowledgeBatchResultVo(
                    command.DocumentIds.Count - failures.Length, failures));
            });

        var handler = new CrossKnowledgeBatchRemoveCommandHandler(_fsql, mediator,
            Guard([VisibleKnowledgeId, SecondVisibleKnowledgeId]));
        var result = await handler.Handle(
            new CrossKnowledgeBatchRemoveCommand([203, 202, 200, 201, 999]), CancellationToken.None);

        Assert.Equal(2, result.Succeeded);
        Assert.Contains(result.Failures, failure =>
            failure.DocumentId == 201 && failure.Reason == "文档正在索引中");
        Assert.Contains(result.Failures, failure => failure.DocumentId == 203 &&
            failure.Reason == AiKnowledgeBatchRunner.NotFoundReason);
        Assert.Contains(result.Failures, failure => failure.DocumentId == 999 &&
            failure.Reason == AiKnowledgeBatchRunner.NotFoundReason);

        var batchCalls = mediator.ReceivedCalls()
            .Count(call => call.GetMethodInfo().Name == nameof(IMediator.Send)
                           && call.GetArguments()[0] is BatchRemoveAiKnowledgeDocumentsCommand);
        Assert.Equal(2, batchCalls);
    }

    [Fact]
    public async Task 超过单批上限的跨库重跑应直接拒绝()
    {
        var handler = new CrossKnowledgeBatchReprocessCommandHandler(_fsql, Substitute.For<IMediator>(),
            Guard([VisibleKnowledgeId]));

        await Assert.ThrowsAsync<ServiceException>(() => handler.Handle(
            new CrossKnowledgeBatchReprocessCommand(Enumerable.Range(1, 101).Select(id => (long)id).ToArray()),
            CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task 全量重建应覆盖可见库全部文档且跳过索引中的文档()
    {
        await SeedKnowledgeAsync(VisibleKnowledgeId, "可见库");
        await SeedKnowledgeAsync(SecondVisibleKnowledgeId, "次可见库");
        await SeedKnowledgeAsync(HiddenKnowledgeId, "隐藏库");
        await SeedDocumentAsync(VisibleKnowledgeId, 200, "甲.txt", "C-200", AiKnowledgeDocumentStatus.Ready,
            AiKnowledgeVectorSyncStatus.Synced, BaseTime);
        await SeedDocumentAsync(VisibleKnowledgeId, 201, "乙.txt", "C-201", AiKnowledgeDocumentStatus.Failed,
            AiKnowledgeVectorSyncStatus.Failed, BaseTime);
        await SeedDocumentAsync(SecondVisibleKnowledgeId, 202, "丙.txt", "C-202", AiKnowledgeDocumentStatus.Ready,
            AiKnowledgeVectorSyncStatus.Synced, BaseTime);
        await SeedDocumentAsync(HiddenKnowledgeId, 203, "越权.txt", "C-203", AiKnowledgeDocumentStatus.Ready,
            AiKnowledgeVectorSyncStatus.Synced, BaseTime);
        await SeedDocumentAsync(VisibleKnowledgeId, 204, "丁.txt", "C-204", AiKnowledgeDocumentStatus.Processing,
            AiKnowledgeVectorSyncStatus.Pending, BaseTime);
        await _fsql.Update<AiKnowledgeDocument>()
            .Set(document => document.LeaseUntil, DateTime.UtcNow.AddMinutes(10))
            .Where(document => document.Id == 204)
            .ExecuteAffrowsAsync();

        var mediator = Substitute.For<IMediator>();
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<BatchReprocessAiKnowledgeDocumentsCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                var command = call.Arg<BatchReprocessAiKnowledgeDocumentsCommand>();
                return ValueTask.FromResult(new AiKnowledgeBatchResultVo(command.DocumentIds.Count, []));
            });

        var handler = new RebuildAllAiKnowledgeIndexesCommandHandler(_fsql, mediator,
            Guard([VisibleKnowledgeId, SecondVisibleKnowledgeId]), TimeProvider.System);
        var result = await handler.Handle(new RebuildAllAiKnowledgeIndexesCommand(), CancellationToken.None);

        Assert.Equal(3, result.Succeeded);
        Assert.Empty(result.Failures);
        var dispatched = mediator.ReceivedCalls()
            .Select(call => call.GetArguments().FirstOrDefault())
            .OfType<BatchReprocessAiKnowledgeDocumentsCommand>()
            .SelectMany(command => command.DocumentIds)
            .ToHashSet();
        // 两个可见库各自成组；隐藏库 203 不可见，处理中且租约有效的 204 交给当前运行自然结束。
        Assert.Equal(3, dispatched.Count);
        Assert.Contains(200L, dispatched);
        Assert.Contains(201L, dispatched);
        Assert.Contains(202L, dispatched);
        Assert.DoesNotContain(203L, dispatched);
        Assert.DoesNotContain(204L, dispatched);
    }

    [Fact]
    public async Task 重复执行全量重建应产出一致结果()
    {
        await SeedKnowledgeAsync(VisibleKnowledgeId, "可见库");
        await SeedDocumentAsync(VisibleKnowledgeId, 200, "甲.txt", "C-200", AiKnowledgeDocumentStatus.Ready,
            AiKnowledgeVectorSyncStatus.Synced, BaseTime);
        var mediator = Substitute.For<IMediator>();
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<BatchReprocessAiKnowledgeDocumentsCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                var command = call.Arg<BatchReprocessAiKnowledgeDocumentsCommand>();
                return ValueTask.FromResult(new AiKnowledgeBatchResultVo(command.DocumentIds.Count, []));
            });
        var handler = new RebuildAllAiKnowledgeIndexesCommandHandler(_fsql, mediator,
            Guard([VisibleKnowledgeId]), TimeProvider.System);

        var first = await handler.Handle(new RebuildAllAiKnowledgeIndexesCommand(), CancellationToken.None);
        var firstDispatched = DispatchedDocumentIds(mediator);
        mediator.ClearReceivedCalls();

        var second = await handler.Handle(new RebuildAllAiKnowledgeIndexesCommand(), CancellationToken.None);
        var secondDispatched = DispatchedDocumentIds(mediator);

        Assert.Equal(1, first.Succeeded);
        Assert.Equal(first.Succeeded, second.Succeeded);
        Assert.Empty(second.Failures);
        Assert.Equal(firstDispatched, secondDispatched);
    }

    private static long[] DispatchedDocumentIds(IMediator mediator) => mediator.ReceivedCalls()
        .Select(call => call.GetArguments().FirstOrDefault())
        .OfType<BatchReprocessAiKnowledgeDocumentsCommand>()
        .SelectMany(command => command.DocumentIds)
        .ToArray();

    [Fact]
    public async Task 全量重建无可见文档时不应派发任何命令()
    {
        await SeedKnowledgeAsync(VisibleKnowledgeId, "可见库");
        var mediator = Substitute.For<IMediator>();
        var handler = new RebuildAllAiKnowledgeIndexesCommandHandler(_fsql, mediator,
            Guard([VisibleKnowledgeId]), TimeProvider.System);

        var result = await handler.Handle(new RebuildAllAiKnowledgeIndexesCommand(), CancellationToken.None);

        Assert.Equal(0, result.Succeeded);
        Assert.Empty(result.Failures);
        await mediator.DidNotReceive().Send(Arg.Any<BatchReprocessAiKnowledgeDocumentsCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 重新索引应清空上一代OCR诊断与失败分类()
    {
        await SeedKnowledgeAsync(VisibleKnowledgeId, "可见库");
        await SeedDocumentAsync(VisibleKnowledgeId, 200, "文档.txt", "C-200", AiKnowledgeDocumentStatus.Ready,
            AiKnowledgeVectorSyncStatus.Synced, BaseTime, ocrFailureKind: "Corrupted");
        await _fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.OcrApplied, true)
            .Set(a => a.OcrPages, "1,2")
            .Set(a => a.UnreadablePages, "3")
            .Where(a => a.Id == 200)
            .ExecuteAffrowsAsync();

        var documentStore = new AiKnowledgeDocumentStore(_fsql, TimeProvider.System,
            new AiKnowledgeQueryScope(Substitute.For<ICurrentUser>(),
                Substitute.For<IAiKnowledgeAccessGuard>()),
            new AiKnowledgeVectorOutboxWriter(_fsql),
            Substitute.For<IDocumentKnowledgeImportGuard>(),
            Options.Create(new AiRagOptions()));

        Assert.True(await documentStore.ReprocessAsync(VisibleKnowledgeId, 200, AiKnowledgeOcrMode.Enhanced,
            BaseTime.AddMinutes(5)));
        var reloaded = await _fsql.Select<AiKnowledgeDocument>().Where(a => a.Id == 200).FirstAsync();
        Assert.NotNull(reloaded);
        Assert.Null(reloaded!.OcrFailureKind);
        Assert.False(reloaded.OcrApplied);
        Assert.Null(reloaded.OcrPages);
        Assert.Null(reloaded.UnreadablePages);
        Assert.Equal(AiKnowledgeOcrMode.Enhanced, reloaded.OcrMode);
    }

    private IAiKnowledgeAccessGuard Guard(long[] visibleIds, bool canEdit = true)
    {
        var guard = Substitute.For<IAiKnowledgeAccessGuard>();
        guard.ApplyVisibilityAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(_fsql.Select<AiKnowledgeBase>().Where(a => visibleIds.Contains(a.Id)));
        // 跨库 EXISTS 下推走谓词形态（FreeSql 无法翻译捕获的 ISelect 变量）。
        System.Linq.Expressions.Expression<Func<AiKnowledgeBase, bool>> predicate =
            a => visibleIds.Contains(a.Id);
        guard.GetVisibilityPredicateAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(predicate));
        guard.GetCapabilitiesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var capabilities = call.Arg<IReadOnlyCollection<long>>()
                    .ToDictionary(id => id,
                        _ => new AiKnowledgeCapabilities(true, true, canEdit, false));
                return Task.FromResult<IReadOnlyDictionary<long, AiKnowledgeCapabilities>>(capabilities);
            });
        return guard;
    }

    private static PageQuery Page(int pageNum, int pageSize)
        => new() { PageNum = pageNum, PageSize = pageSize };

    private async Task SeedKnowledgeAsync(long id, string name)
    {
        var knowledge = AiKnowledgeBase.Create(name, null, "embedding", 1, $"KB{id}");
        knowledge.Id = id;
        await _fsql.Insert(knowledge).ExecuteAffrowsAsync();
    }

    private async Task SeedDocumentAsync(long knowledgeId, long id, string fileName, string code, string status,
        string vectorSyncStatus, DateTime updateTime, string? ocrFailureKind = null, int chunkCount = 0)
    {
        var document = AiKnowledgeDocument.Create(knowledgeId, id + 1_000, fileName, "text/plain", 128, 7, code);
        document.Id = id;
        document.Status = status;
        document.VectorSyncStatus = vectorSyncStatus;
        document.IndexStage = AiKnowledgeIndexProgress.StageCompleted;
        document.IndexProgress = 100;
        document.ChunkCount = chunkCount;
        document.IndexDigest = $"digest-{id}";
        document.OcrFailureKind = ocrFailureKind;
        document.UpdateTime = updateTime;
        await _fsql.Insert(document).ExecuteAffrowsAsync();
    }

    private async Task SeedVectorDeleteAsync(long id, long knowledgeId, long documentId, DateTime at,
        DateTime? deadLetteredAtValue = null)
    {
        var delete = new AiKnowledgeVectorDelete
        {
            Id = id,
            DedupeKey = $"dedupe-{id}",
            KnowledgeId = knowledgeId,
            DocumentId = documentId,
            IndexGeneration = 1,
            Attempts = 1,
            FailureCount = AiKnowledgeVectorDelete.MaxDeleteFailures,
            Provider = "Fake",
            CollectionName = "collection",
            Dimension = 2,
            EmbeddingModelKey = "embedding",
            VectorIdsJson = "[]",
            Status = AiKnowledgeVectorDeleteStatus.DeadLetter,
            RetainUntil = at.AddDays(7),
            LastError = "清理失败",
            DeadLetteredAt = deadLetteredAtValue,
            Version = 1
        };
        await _fsql.Insert(delete).ExecuteAffrowsAsync();
    }

    private static ServiceProvider Services(AiRagOptions rag, AiVectorStoreOptions vector,
        IVectorStore? builtInStore = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(Options.Create(rag));
        services.AddSingleton(Options.Create(vector));
        services.AddKeyedSingleton<IVectorStore>(OpsVectorStore.ProviderName, new OpsVectorStore());
        if (builtInStore is not null)
        {
            services.AddKeyedSingleton<IVectorStore>(AiVectorStoreOptions.BuiltIn, builtInStore);
        }
        return services.BuildServiceProvider();
    }

    /// <summary>已就绪且已发布向量目标的文档（规模口径只统计这类文档的分段）。</summary>
    private async Task SeedPublishedDocumentAsync(long knowledgeId, long documentId)
    {
        var document = AiKnowledgeDocument.Create(knowledgeId, documentId + 1_000, $"文档{documentId}.txt",
            "text/plain", 128, 7, $"C-{documentId}");
        document.Id = documentId;
        document.Status = AiKnowledgeDocumentStatus.Ready;
        document.VectorSyncStatus = AiKnowledgeVectorSyncStatus.Synced;
        document.IndexStage = AiKnowledgeIndexProgress.StageCompleted;
        document.IndexProgress = 100;
        document.PublishedTargetId = TargetIdOf(documentId);
        await _fsql.Insert(document).ExecuteAffrowsAsync();
        await _fsql.Insert(new AiKnowledgeVectorTarget
        {
            Id = TargetIdOf(documentId),
            KnowledgeId = knowledgeId,
            DocumentId = documentId,
            IndexGeneration = 1,
            Attempts = 1,
            Provider = AiVectorStoreOptions.BuiltIn,
            CollectionName = "collection",
            Dimension = 2,
            EmbeddingModelKey = "embedding"
        }).ExecuteAffrowsAsync();
    }

    private async Task SeedChunkAsync(int chunkNo, long knowledgeId, long documentId)
    {
        var chunk = AiKnowledgeChunk.Create(documentId, knowledgeId, chunkNo, $"分段{chunkNo}", 3,
            VectorBytes(), 1, TargetIdOf(documentId), startPosition: 0, endPosition: 3);
        chunk.Id = 900 + chunkNo;
        await _fsql.Insert(chunk).ExecuteAffrowsAsync();
    }

    /// <summary>测试数据里向量目标主键按文档 id 派生，保证同库多文档不撞主键。</summary>
    private static long TargetIdOf(long documentId) => documentId * 10;

    private static byte[] VectorBytes()
        => MemoryMarshal.AsBytes(new float[] { 1, 0 }.AsSpan()).ToArray();

    private sealed class OpsVectorStore : IVectorStore
    {
        public const string ProviderName = "OpsFake";

        public string Provider => ProviderName;

        public Task EnsureCollectionAsync(AiVectorCollectionSpec collection, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task UpsertAsync(string collection, IReadOnlyList<AiVectorRecord> records, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DeleteAsync(string collection, IReadOnlyList<string> ids, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DeleteByFilterAsync(string collection, AiVectorFilter filter, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<IReadOnlyList<AiVectorMatch>> SearchAsync(string collection, ReadOnlyMemory<float> query,
            int topK, AiVectorFilter filter, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiVectorMatch>>([]);

        public Task<bool> IsHealthyAsync(CancellationToken ct = default) => Task.FromResult(true);
    }
}
