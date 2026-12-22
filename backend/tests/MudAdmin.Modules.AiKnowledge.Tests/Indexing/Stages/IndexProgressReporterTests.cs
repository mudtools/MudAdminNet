using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Tests.Indexing.Stages;

public sealed class IndexProgressReporterTests
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private static readonly DateTime Now = new(2026, 12, 16, 8, 0, 0, DateTimeKind.Utc);
    private readonly IAiKnowledgeIndexLeaseStore _leaseStore = Substitute.For<IAiKnowledgeIndexLeaseStore>();
    private readonly AiKnowledgeIndexLease _lease = new(DocumentId, KnowledgeId, 300, "文件.txt", "text/plain",
        10, 1, 1, Now.AddMinutes(5), "run-1");

    [Fact]
    public void 进度计划应按配置权重折算阶段边界()
    {
        var reporter = CreateReporter(new AiRagOptions
        {
            IndexProgressParseWeight = 10,
            IndexProgressChunkWeight = 20,
            IndexProgressEmbedWeight = 60,
            IndexProgressSyncWeight = 10
        });

        var plan = reporter.CreatePlan();

        Assert.Equal(10, plan.ParseEnd);
        Assert.Equal(30, plan.ChunkEnd);
        Assert.Equal(90, plan.EmbedEnd);
    }

    [Fact]
    public async Task 嵌入进度应从分块结束点起算并检查取消()
    {
        var reporter = CreateReporter(new AiRagOptions());
        var plan = reporter.CreatePlan();
        _leaseStore.IsCancelRequestedAsync(DocumentId, 1, _lease.RunId, Arg.Any<CancellationToken>()).Returns(false);

        await reporter.ReportEmbeddingProgressAsync(_lease, plan, 1, 2, CancellationToken.None);

        await _leaseStore.Received(1).ReportIndexProgressAsync(DocumentId, 1, _lease.LeaseUntil, _lease.RunId,
            AiKnowledgeIndexProgress.StageEmbedding,
            plan.ChunkEnd + (int)Math.Round((plan.EmbedEnd - plan.ChunkEnd) * 0.5, MidpointRounding.AwayFromZero),
            Arg.Any<CancellationToken>());
        await _leaseStore.Received(1).IsCancelRequestedAsync(DocumentId, 1, _lease.RunId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 取消检查只读仓储并在标志为真时抛取消控制流异常()
    {
        _leaseStore.IsCancelRequestedAsync(DocumentId, 1, _lease.RunId, Arg.Any<CancellationToken>()).Returns(true);
        var reporter = CreateReporter(new AiRagOptions());

        await Assert.ThrowsAsync<IndexCanceledException>(() =>
            reporter.CheckCancelAsync(_lease, CancellationToken.None));
        await _leaseStore.DidNotReceive().CancelIndexAsync(Arg.Any<AiKnowledgeIndexLease>(),
            Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 进度上报失败不应击穿索引()
    {
        var reporter = CreateReporter(new AiRagOptions());
        _leaseStore.ReportIndexProgressAsync(Arg.Any<long>(), Arg.Any<int>(), Arg.Any<DateTime>(), Arg.Any<string>(),
                Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("db down")));

        await reporter.ReportProgressAsync(_lease, AiKnowledgeIndexProgress.StageParsing, 5,
            CancellationToken.None);
    }

    [Fact]
    public async Task 失败通知在消息服务缺失时应显式跳过()
    {
        var knowledge = CreateKnowledge(ownerId: 7);
        var document = CreateDocument();
        var reporter = CreateReporter(new AiRagOptions());

        await reporter.NotifyFailureAsync(document, knowledge, "失败原因", CancellationToken.None);
    }

    [Fact]
    public async Task 失败通知应发给知识库负责人()
    {
        var knowledge = CreateKnowledge(ownerId: 7);
        var document = CreateDocument();
        var messages = Substitute.For<IMessageService>();
        IReadOnlyList<long>? recipients = null;
        PushPayload? payload = null;
        messages.PublishMessageAsync(Arg.Any<IReadOnlyList<long>>(), Arg.Any<PushPayload>(),
            Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                recipients = call.ArgAt<IReadOnlyList<long>>(0);
                payload = call.ArgAt<PushPayload>(1);
                return Task.CompletedTask;
            });
        var reporter = CreateReporter(new AiRagOptions(), messages);

        await reporter.NotifyFailureAsync(document, knowledge, "模型不可用", CancellationToken.None);

        Assert.Equal([7L], recipients);
        Assert.NotNull(payload);
        Assert.Contains("模型不可用", payload!.Message, StringComparison.Ordinal);
    }

    private IndexProgressReporter CreateReporter(AiRagOptions rag, IMessageService? messages = null)
        => new(_leaseStore, messages is null ? [] : [messages], Options.Create(rag),
            NullLogger<IndexProgressReporter>.Instance);

    private static AiKnowledgeRow CreateKnowledge(long ownerId)
    {
        var knowledge = AiKnowledgeRow.Create("测试知识库", null, "embedding", ownerId, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        return knowledge;
    }

    private static AiKnowledgeDocument CreateDocument()
    {
        var document = AiKnowledgeDocument.Create(KnowledgeId, 300, "文件.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        document.Id = DocumentId;
        return document;
    }
}
