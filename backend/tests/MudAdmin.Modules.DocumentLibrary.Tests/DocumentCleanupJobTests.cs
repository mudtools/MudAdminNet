using Mediator;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using Quartz;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Modules.DocumentLibrary.Application;
using MudAdmin.Modules.DocumentLibrary.Application.Ports;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.Modules.DocumentLibrary.Jobs;
using MudAdmin.Modules.DocumentLibrary.Persistence;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.DocumentLibrary.Tests;

public sealed class DocumentCleanupJobTests : IAsyncLifetime
{
    private static readonly DateTime Now = new(2026, 11, 30, 4, 0, 0, DateTimeKind.Utc);
    private readonly DocumentTestDatabase _database = new();

    public Task InitializeAsync() => _database.InitializeAsync();

    public Task DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task 回收站清理应严格按保留期边界跳过引用文档且重复执行幂等()
    {
        var cutoff = Now.AddDays(-30);
        await InsertDeletedAsync(40, cutoff.AddDays(-1));
        await InsertDeletedAsync(41, cutoff);
        await InsertDeletedAsync(42, cutoff.AddDays(1));
        await InsertDeletedAsync(43, cutoff.AddDays(-2));
        var references = Substitute.For<IDocumentKnowledgeReferenceReader>();
        references.HasReferenceAsync(43, Arg.Any<CancellationToken>()).Returns(true);
        var handler = new PurgeExpiredDocumentsCommandHandler(Repository(), references,
            Substitute.For<IResourceGrantService>(),
            Options.Create(new RetentionOptions { DocumentRecycleDays = 30 }), new FixedTimeProvider(Now));

        Assert.Equal(1, await handler.Handle(new PurgeExpiredDocumentsCommand(100), CancellationToken.None));
        Assert.Equal(0, await handler.Handle(new PurgeExpiredDocumentsCommand(100), CancellationToken.None));

        Assert.Null(await _database.Fsql.Select<Document>().DisableGlobalFilter().Where(a => a.Id == 40).FirstAsync());
        Assert.NotNull(await _database.Fsql.Select<Document>().DisableGlobalFilter().Where(a => a.Id == 41).FirstAsync());
        Assert.NotNull(await _database.Fsql.Select<Document>().DisableGlobalFilter().Where(a => a.Id == 42).FirstAsync());
        Assert.NotNull(await _database.Fsql.Select<Document>().DisableGlobalFilter().Where(a => a.Id == 43).FirstAsync());
    }

    [Fact]
    public async Task 回收站清理每次不得超过批次上限()
    {
        var cutoff = Now.AddDays(-30);
        await InsertDeletedAsync(50, cutoff.AddDays(-1));
        await InsertDeletedAsync(51, cutoff.AddDays(-2));
        await InsertDeletedAsync(52, cutoff.AddDays(-3));
        var handler = new PurgeExpiredDocumentsCommandHandler(Repository(),
            Substitute.For<IDocumentKnowledgeReferenceReader>(),
            Substitute.For<IResourceGrantService>(),
            Options.Create(new RetentionOptions { DocumentRecycleDays = 30 }), new FixedTimeProvider(Now));

        Assert.Equal(2, await handler.Handle(new PurgeExpiredDocumentsCommand(2), CancellationToken.None));
        Assert.Equal(1, await _database.Fsql.Select<Document>().DisableGlobalFilter().CountAsync());
        Assert.Equal(1, await handler.Handle(new PurgeExpiredDocumentsCommand(2), CancellationToken.None));
        Assert.Equal(0, await _database.Fsql.Select<Document>().DisableGlobalFilter().CountAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task 回收站保留期非正应跳过清理(int retentionDays)
    {
        await InsertDeletedAsync(60, Now.AddDays(-365));
        var handler = new PurgeExpiredDocumentsCommandHandler(Repository(),
            Substitute.For<IDocumentKnowledgeReferenceReader>(),
            Substitute.For<IResourceGrantService>(),
            Options.Create(new RetentionOptions { DocumentRecycleDays = retentionDays }),
            new FixedTimeProvider(Now));

        Assert.Equal(0, await handler.Handle(new PurgeExpiredDocumentsCommand(100), CancellationToken.None));
        Assert.NotNull(await _database.Fsql.Select<Document>().DisableGlobalFilter().Where(a => a.Id == 60).FirstAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task 访问日志保留期非正应跳过清理(int retentionDays)
    {
        await InsertLogAsync(10, Now.AddDays(-365));
        var handler = new CleanupDocumentAccessLogsCommandHandler(new DocumentAccessLogRepository(_database.Fsql),
            Options.Create(new RetentionOptions { DocumentAccessLogDays = retentionDays }), new FixedTimeProvider(Now));

        Assert.Equal(0, await handler.Handle(new CleanupDocumentAccessLogsCommand(100), CancellationToken.None));
        Assert.Equal(1, await _database.Fsql.Select<DocumentAccessLog>().Where(a => a.Id == 10).CountAsync());
    }

    [Fact]
    public async Task 访问日志清理应只删除严格早于保留边界并循环处理完整批次()
    {
        var cutoff = Now.AddDays(-90);
        await InsertLogAsync(1, cutoff.AddTicks(-1));
        await InsertLogAsync(2, cutoff);
        await InsertLogAsync(3, cutoff.AddTicks(1));
        var handler = new CleanupDocumentAccessLogsCommandHandler(new DocumentAccessLogRepository(_database.Fsql),
            Options.Create(new RetentionOptions { DocumentAccessLogDays = 90 }), new FixedTimeProvider(Now));

        Assert.Equal(1, await handler.Handle(new CleanupDocumentAccessLogsCommand(1), CancellationToken.None));
        Assert.Equal(0, await handler.Handle(new CleanupDocumentAccessLogsCommand(1), CancellationToken.None));

        var ids = await _database.Fsql.Select<DocumentAccessLog>().ToListAsync(a => a.Id);
        Assert.Equal(new long[] { 2, 3 }, ids.OrderBy(id => id));
    }

    [Fact]
    public async Task 访问日志清理非正批次在取消后应退出而不能无限循环()
    {
        var repository = Substitute.For<IDocumentAccessLogRepository>();
        using var cancellation = new CancellationTokenSource();
        var calls = 0;
        repository.CleanupAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                calls++;
                if (calls == 1)
                {
                    cancellation.Cancel();
                    return Task.FromResult(0);
                }
                call.Arg<CancellationToken>().ThrowIfCancellationRequested();
                return Task.FromResult(0);
            });
        var handler = new CleanupDocumentAccessLogsCommandHandler(repository,
            Options.Create(new RetentionOptions { DocumentAccessLogDays = 90 }), new FixedTimeProvider(Now));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await handler.Handle(new CleanupDocumentAccessLogsCommand(0), cancellation.Token));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task 回收站Job应发送固定100批次命令()
    {
        var mediator = Substitute.For<IMediator>();
        // CA2012：NSubstitute 以"记录调用"方式配置返回值，不消费返回的 ValueTask，属框架约定
#pragma warning disable CA2012
        mediator.Send(Arg.Any<PurgeExpiredDocumentsCommand>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(3));
#pragma warning restore CA2012
        using var provider = Services(mediator).BuildServiceProvider();
        var job = new DocumentRecycleCleanupJob(NullLogger<DocumentRecycleCleanupJob>.Instance,
            PassThroughRetry(), Substitute.For<IJobLogWriter>(), provider.GetRequiredService<IServiceScopeFactory>());

        await job.Execute(Context("documentRecycleCleanup"));

        await mediator.Received(1).Send(Arg.Is<PurgeExpiredDocumentsCommand>(command => command.BatchSize == 100),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 访问日志Job应发送固定500批次命令()
    {
        var mediator = Substitute.For<IMediator>();
        // CA2012：NSubstitute 以"记录调用"方式配置返回值，不消费返回的 ValueTask，属框架约定
#pragma warning disable CA2012
        mediator.Send(Arg.Any<CleanupDocumentAccessLogsCommand>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(5));
#pragma warning restore CA2012
        using var provider = Services(mediator).BuildServiceProvider();
        var job = new DocumentAccessLogCleanupJob(NullLogger<DocumentAccessLogCleanupJob>.Instance,
            PassThroughRetry(), Substitute.For<IJobLogWriter>(), provider.GetRequiredService<IServiceScopeFactory>());

        await job.Execute(Context("documentAccessLogCleanup"));

        await mediator.Received(1).Send(Arg.Is<CleanupDocumentAccessLogsCommand>(command => command.BatchSize == 500),
            Arg.Any<CancellationToken>());
    }

    private DocumentRepository Repository()
    {
        var transactionState = Substitute.For<ITransactionState>();
        transactionState.IsActive.Returns(true);
        return new(_database.Fsql, transactionState);
    }

    private async Task InsertDeletedAsync(long id, DateTime deletedTime)
    {
        var document = Document.Create($"文档{id}", $"DOC_{id}", 1, id + 1000, ".txt", "text/plain", 10,
            1, 5, Now.AddDays(-60));
        document.Id = id;
        document.SoftDelete(1, deletedTime);
        await _database.Fsql.Insert(document).ExecuteAffrowsAsync();
    }

    private async Task InsertLogAsync(long id, DateTime createTime)
    {
        await _database.Fsql.Insert(new DocumentAccessLog
        {
            Id = id,
            DocumentId = 1,
            Action = "Preview",
            CreateTime = createTime
        }).ExecuteAffrowsAsync();
    }

    private static ServiceCollection Services(IMediator mediator)
    {
        var services = new ServiceCollection();
        services.AddSingleton(mediator);
        return services;
    }

    private static IJobRetryPolicy PassThroughRetry()
    {
        var policy = Substitute.For<IJobRetryPolicy>();
        policy.ExecuteAsync(Arg.Any<Func<CancellationToken, Task<JobExecutionResult>>>(), Arg.Any<int>(),
                Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Func<CancellationToken, Task<JobExecutionResult>>>()(
                call.Arg<CancellationToken>()));
        return policy;
    }

    private static IJobExecutionContext Context(string name)
    {
        var context = Substitute.For<IJobExecutionContext>();
        context.JobDetail.Returns(JobBuilder.Create<DocumentRecycleCleanupJob>().WithIdentity(name, "mudadmin").Build());
        context.MergedJobDataMap.Returns(new JobDataMap());
        context.FireInstanceId.Returns("fire-1");
        return context;
    }
}
