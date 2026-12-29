using System.Globalization;
using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Application.Monitor;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Serialization;

using NSubstitute;

namespace MudAdmin.UnitTests.SystemManagement.Monitor;

/// <summary>
/// 自定义定时任务命令与领域不变量测试（docs/需求说明-01-系统基础设施.md）：
/// 覆盖长度上限、必填、执行器开放与不可变、触发方式互斥、Cron 语法、间隔/重试范围、
/// 重名校验、删除/暂停恢复状态，异常统一为中文 <see cref="DomainException"/>。
/// </summary>
public sealed class SysJobCommandTests
{
    private const string OpenExecutor = "demoJobClean";
    private const long JobIdValue = 1761900000000000001;

    [Fact]
    public async Task 新增合法Cron任务应落库并返回稳定JobKey()
    {
        var repository = Substitute.For<ISysJobRepository>();
        var handler = new AddSysJobCommandHandler(repository, Registry(Descriptor()), Cron(), Ids());

        var vo = await handler.Handle(
            new AddSysJobCommand(Body(paused: true)), CancellationToken.None);

        Assert.Equal("custom-1761900000000000001", vo.JobKey);
        Assert.Equal(JobIdValue.ToString(CultureInfo.InvariantCulture), vo.JobId);
        Assert.True(vo.Paused);
        await repository.Received(1).AddAsync(Arg.Any<SysJob>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 任务名称空白或超长应报错()
    {
        var repository = Substitute.For<ISysJobRepository>();
        var handler = new AddSysJobCommandHandler(repository, Registry(Descriptor()), Cron(), Ids());

        var empty = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new AddSysJobCommand(Body(jobName: "   ")), CancellationToken.None).AsTask());
        Assert.Equal("任务名称不能为空", empty.Message);

        var tooLong = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new AddSysJobCommand(Body(jobName: new string('任', CustomJobConstants.MaxJobNameLength + 1))),
                CancellationToken.None).AsTask());
        Assert.Equal($"任务名称不能超过 {CustomJobConstants.MaxJobNameLength} 个字符", tooLong.Message);
    }

    [Fact]
    public async Task 描述与执行参数超长应报错()
    {
        var repository = Substitute.For<ISysJobRepository>();
        var handler = new AddSysJobCommandHandler(repository, Registry(Descriptor()), Cron(), Ids());

        var description = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new AddSysJobCommand(Body(description: new string('述', CustomJobConstants.MaxDescriptionLength + 1))),
                CancellationToken.None).AsTask());
        Assert.Equal($"任务描述不能超过 {CustomJobConstants.MaxDescriptionLength} 个字符", description.Message);

        var parameters = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new AddSysJobCommand(Body(jobParams: new string('p', CustomJobConstants.MaxJobParamsLength + 1))),
                CancellationToken.None).AsTask());
        Assert.Equal($"执行参数不能超过 {CustomJobConstants.MaxJobParamsLength} 个字符", parameters.Message);
    }

    [Fact]
    public async Task 执行器缺失未开放或参数必填为空应报错()
    {
        var repository = Substitute.For<ISysJobRepository>();

        var missing = await Assert.ThrowsAsync<DomainException>(() =>
            new AddSysJobCommandHandler(repository, Registry(Descriptor()), Cron(), Ids())
                .Handle(new AddSysJobCommand(Body(executorName: "notOpen")), CancellationToken.None).AsTask());
        Assert.Equal("执行器不存在或未开放自定义调度：notOpen", missing.Message);

        var closed = await Assert.ThrowsAsync<DomainException>(() =>
            new AddSysJobCommandHandler(repository, Registry(Descriptor(customSchedulable: false)), Cron(), Ids())
                .Handle(new AddSysJobCommand(Body()), CancellationToken.None).AsTask());
        Assert.Equal($"执行器未开放自定义调度：{OpenExecutor}", closed.Message);

        var blank = await Assert.ThrowsAsync<DomainException>(() =>
            new AddSysJobCommandHandler(repository, Registry(Descriptor()), Cron(), Ids())
                .Handle(new AddSysJobCommand(Body(executorName: "  ")), CancellationToken.None).AsTask());
        Assert.Equal("执行器不能为空", blank.Message);

        var requiredParams = await Assert.ThrowsAsync<DomainException>(() =>
            new AddSysJobCommandHandler(repository, Registry(Descriptor(paramsRequired: true)), Cron(), Ids())
                .Handle(new AddSysJobCommand(Body(jobParams: " ")), CancellationToken.None).AsTask());
        Assert.Equal($"执行器 {OpenExecutor} 要求填写执行参数", requiredParams.Message);
    }

    [Fact]
    public async Task Cron触发方式缺表达式带间隔或语法非法应报错()
    {
        var repository = Substitute.For<ISysJobRepository>();

        var noCron = await Assert.ThrowsAsync<DomainException>(() =>
            new AddSysJobCommandHandler(repository, Registry(Descriptor()), Cron(), Ids())
                .Handle(new AddSysJobCommand(Body(cron: null)), CancellationToken.None).AsTask());
        Assert.Equal("Cron 触发方式必须填写 Cron 表达式", noCron.Message);

        var withInterval = await Assert.ThrowsAsync<DomainException>(() =>
            new AddSysJobCommandHandler(repository, Registry(Descriptor()), Cron(), Ids())
                .Handle(new AddSysJobCommand(Body(interval: 60)), CancellationToken.None).AsTask());
        Assert.Equal("Cron 触发方式不能填写固定间隔", withInterval.Message);

        var invalid = await Assert.ThrowsAsync<DomainException>(() =>
            new AddSysJobCommandHandler(repository, Registry(Descriptor()), Cron(valid: false), Ids())
                .Handle(new AddSysJobCommand(Body(cron: "0 0 9 * *")), CancellationToken.None).AsTask());
        Assert.Equal("Cron 表达式非法：0 0 9 * *", invalid.Message);
    }

    [Fact]
    public async Task 固定间隔与仅手动触发方式的互斥字段应报错()
    {
        var repository = Substitute.For<ISysJobRepository>();
        var handler = new AddSysJobCommandHandler(repository, Registry(Descriptor()), Cron(), Ids());

        var intervalWithCron = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new AddSysJobCommand(Body(triggerType: "interval", cron: "0 0 3 * * ?", interval: 60)),
                CancellationToken.None).AsTask());
        Assert.Equal("固定间隔触发方式不能填写 Cron 表达式", intervalWithCron.Message);

        var manualWithPlan = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new AddSysJobCommand(Body(triggerType: "manual", cron: "0 0 3 * * ?")), CancellationToken.None).AsTask());
        Assert.Equal("仅手动触发方式不能填写计划字段", manualWithPlan.Message);

        var unsupported = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new AddSysJobCommand(Body(triggerType: "weekly", cron: null)), CancellationToken.None).AsTask());
        Assert.Equal("不支持的触发方式：weekly", unsupported.Message);
    }

    [Fact]
    public async Task 间隔与重试范围越界应报错()
    {
        var repository = Substitute.For<ISysJobRepository>();
        var handler = new AddSysJobCommandHandler(repository, Registry(Descriptor()), Cron(), Ids());

        var interval = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new AddSysJobCommand(Body(triggerType: "interval", cron: null,
                interval: CustomJobConstants.MinIntervalSeconds - 1)), CancellationToken.None).AsTask());
        Assert.Equal(
            $"固定间隔必须在 {CustomJobConstants.MinIntervalSeconds}~{CustomJobConstants.MaxIntervalSeconds} 秒之间",
            interval.Message);

        var retryTimes = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new AddSysJobCommand(Body(maxRetry: CustomJobConstants.MaxRetryTimesUpper + 1)),
                CancellationToken.None).AsTask());
        Assert.Equal($"最大重试次数必须在 0~{CustomJobConstants.MaxRetryTimesUpper} 之间", retryTimes.Message);

        var retryInterval = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new AddSysJobCommand(Body(retryInterval: CustomJobConstants.MaxRetryIntervalSeconds + 1)),
                CancellationToken.None).AsTask());
        Assert.Equal(
            $"重试间隔必须在 {CustomJobConstants.MinRetryIntervalSeconds}~{CustomJobConstants.MaxRetryIntervalSeconds} 秒之间",
            retryInterval.Message);
    }

    [Fact]
    public async Task 重名任务应拒绝且不落库()
    {
        var repository = Substitute.For<ISysJobRepository>();
        repository.ExistsByNameAsync("每日清理", null, Arg.Any<CancellationToken>()).Returns(true);
        var handler = new AddSysJobCommandHandler(repository, Registry(Descriptor()), Cron(), Ids());

        var exception = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new AddSysJobCommand(Body()), CancellationToken.None).AsTask());

        Assert.Equal("任务名称已存在：每日清理", exception.Message);
        await repository.DidNotReceive().AddAsync(Arg.Any<SysJob>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 新建与修改参数不符合执行器Schema应拒绝且不落库()
    {
        const string schema = """
                              {
                                "type": "object",
                                "additionalProperties": false,
                                "required": ["mode"],
                                "properties": {
                                  "mode": { "type": "string", "enum": ["fast", "slow"] },
                                  "days": { "type": "integer", "minimum": 1 }
                                }
                              }
                              """;
        var repository = Substitute.For<ISysJobRepository>();
        var add = new AddSysJobCommandHandler(repository,
            Registry(Descriptor(paramsSchema: schema)), Cron(), Ids());

        var invalid = await Assert.ThrowsAsync<DomainException>(() =>
            add.Handle(new AddSysJobCommand(Body(jobParams: "{\"mode\":\"turbo\",\"unknown\":1}")),
                CancellationToken.None).AsTask());
        Assert.Contains("执行参数不符合执行器参数契约", invalid.Message, StringComparison.Ordinal);
        Assert.Contains("$.unknown", invalid.Message, StringComparison.Ordinal);
        Assert.Contains("$.mode", invalid.Message, StringComparison.Ordinal);
        await repository.DidNotReceive().AddAsync(Arg.Any<SysJob>(), Arg.Any<CancellationToken>());

        var added = await add.Handle(new AddSysJobCommand(Body(jobParams: "{\"mode\":\"fast\",\"days\":7}")),
            CancellationToken.None);
        Assert.Equal(OpenExecutor, added.ExecutorName);
        await repository.Received(1).AddAsync(Arg.Any<SysJob>(), Arg.Any<CancellationToken>());

        var entity = CreateEntity(triggerType: "cron", cron: "0 0 3 * * ?");
        var updateRepository = Substitute.For<ISysJobRepository>();
        updateRepository.GetAsync(JobIdValue, Arg.Any<CancellationToken>()).Returns(entity);
        updateRepository.UpdateAsync(Arg.Any<SysJob>(), Arg.Any<CancellationToken>()).Returns(true);
        var update = new UpdateSysJobCommandHandler(updateRepository,
            Registry(Descriptor(paramsSchema: schema)), Cron());

        var updateInvalid = await Assert.ThrowsAsync<DomainException>(() =>
            update.Handle(new UpdateSysJobCommand(Body(jobParams: "{\"mode\":\"fast\",\"days\":0}")
                with { JobId = JobIdValue }), CancellationToken.None).AsTask());
        Assert.Contains("$.days", updateInvalid.Message, StringComparison.Ordinal);
        await updateRepository.DidNotReceive().UpdateAsync(Arg.Any<SysJob>(), Arg.Any<CancellationToken>());

        var updated = await update.Handle(new UpdateSysJobCommand(Body(jobParams: "{\"mode\":\"slow\",\"days\":3}")
            with { JobId = JobIdValue }), CancellationToken.None);
        Assert.Equal(JobIdValue.ToString(CultureInfo.InvariantCulture), updated.JobId);
    }

    [Fact]
    public async Task 修改任务主键缺失不存在或执行器变化应报错()
    {
        var repository = Substitute.For<ISysJobRepository>();
        var handler = new UpdateSysJobCommandHandler(repository, Registry(Descriptor()), Cron());

        var noId = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new UpdateSysJobCommand(Body()), CancellationToken.None).AsTask());
        Assert.Equal("任务主键不能为空", noId.Message);

        var missing = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new UpdateSysJobCommand(Body(triggerType: "manual", cron: null)
                with { JobId = JobIdValue }), CancellationToken.None).AsTask());
        Assert.Equal($"任务不存在或已被删除：{JobIdValue}", missing.Message);

        repository.GetAsync(JobIdValue, Arg.Any<CancellationToken>())
            .Returns(CreateEntity(triggerType: "manual"));
        var executorChanged = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new UpdateSysJobCommand(Body(triggerType: "manual", cron: null, executorName: "other")
                with { JobId = JobIdValue }), CancellationToken.None).AsTask());
        Assert.Equal("执行器创建后不可修改", executorChanged.Message);
    }

    [Fact]
    public async Task 修改任务应更新字段并在并发失败时报错()
    {
        var repository = Substitute.For<ISysJobRepository>();
        var entity = CreateEntity(triggerType: "cron", cron: "0 0 3 * * ?");
        repository.GetAsync(JobIdValue, Arg.Any<CancellationToken>()).Returns(entity);
        repository.UpdateAsync(Arg.Any<SysJob>(), Arg.Any<CancellationToken>()).Returns(true);
        var handler = new UpdateSysJobCommandHandler(repository, Registry(Descriptor()), Cron());

        var vo = await handler.Handle(
            new UpdateSysJobCommand(Body(jobName: "日志清理", triggerType: "manual", cron: null)
            with { JobId = JobIdValue }), CancellationToken.None);

        Assert.Equal("日志清理", vo.JobName);
        Assert.Null(entity.CronExpression);
        Assert.Null(entity.IntervalSeconds);
        await repository.Received(1).UpdateAsync(entity, Arg.Any<CancellationToken>());

        repository.UpdateAsync(entity, Arg.Any<CancellationToken>()).Returns(false);
        var conflict = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new UpdateSysJobCommand(Body(jobName: "日志清理", triggerType: "manual", cron: null)
            with { JobId = JobIdValue }), CancellationToken.None).AsTask());
        Assert.Equal("任务修改失败，请刷新后重试", conflict.Message);
    }

    [Fact]
    public async Task 删除不存在的任务应报错()
    {
        var repository = Substitute.For<ISysJobRepository>();
        var handler = new DeleteSysJobCommandHandler(repository);

        var exception = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new DeleteSysJobCommand(JobIdValue), CancellationToken.None).AsTask());

        Assert.Equal($"任务不存在或已被删除：{JobIdValue}", exception.Message);
    }

    [Fact]
    public async Task 暂停与恢复应更新定义状态()
    {
        var repository = Substitute.For<ISysJobRepository>();
        repository.UpdateAsync(Arg.Any<SysJob>(), Arg.Any<CancellationToken>()).Returns(true);
        var entity = CreateEntity(triggerType: "manual");
        repository.GetAsync(JobIdValue, Arg.Any<CancellationToken>()).Returns(entity);

        await new PauseSysJobCommandHandler(repository)
            .Handle(new PauseSysJobCommand(JobIdValue), CancellationToken.None);
        Assert.True(entity.Paused);
        await repository.Received(1).UpdateAsync(entity, Arg.Any<CancellationToken>());

        await new ResumeSysJobCommandHandler(repository)
            .Handle(new ResumeSysJobCommand(JobIdValue), CancellationToken.None);
        Assert.False(entity.Paused);
        await repository.Received(2).UpdateAsync(entity, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 自动运行任务提示词超长与system白名单应在保存侧拒绝()
    {
        var repository = Substitute.For<ISysJobRepository>();
        var descriptor = Descriptor(name: "aiAgentRun", paramsRequired: true, paramsSchema: AiAgentRunTaskSchema.Json);
        var handler = new AddSysJobCommandHandler(repository, Registry(descriptor), Cron(), Ids());

        var tooLong = TaskJson(new AiAgentRunTaskOptions(7,
            new string('任', AiAgentRunTaskOptions.MaxTaskPromptChars + 1)));
        var longError = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new AddSysJobCommand(Body(executorName: "aiAgentRun", jobParams: tooLong)),
                CancellationToken.None).AsTask());
        Assert.Contains("提示词", longError.Message, StringComparison.Ordinal);

        var systemWrite = TaskJson(new AiAgentRunTaskOptions(7, "巡检",
            RunIdentity: SysAiAgentRun.IdentitySystem, WriteToolWhitelist: ["business:propose_document"]));
        var systemError = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new AddSysJobCommand(Body(executorName: "aiAgentRun", jobParams: systemWrite)),
                CancellationToken.None).AsTask());
        Assert.Contains("system 模式", systemError.Message, StringComparison.Ordinal);
        await repository.DidNotReceive().AddAsync(Arg.Any<SysJob>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 自动运行任务智能体白名单与接收人应在保存侧校验()
    {
        var repository = Substitute.For<ISysJobRepository>();
        var descriptor = Descriptor(name: "aiAgentRun", paramsRequired: true, paramsSchema: AiAgentRunTaskSchema.Json);

        var agentReader = Substitute.For<IAiAgentRuntimeReader>();
        agentReader.GetAsync(Arg.Any<long>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns((AiPublishedAgent?)null);
        var toolCatalog = Substitute.For<IAiToolCatalog>();
        toolCatalog.ListAsync(Arg.Any<CancellationToken>())
            .Returns([
                new AiToolDescriptor("propose_document", "文档提案", "生成文档", "业务",
                    "business:propose_document", RequiresGrant: true, Capability: AiToolCapability.WritesFiles),
                new AiToolDescriptor(AiAgentRunReservedTools.SaveMemory, "保存记忆", "保存记忆", "内置",
                    "builtin:save_memory", RequiresGrant: false, Capability: AiToolCapability.WritesFiles)
            ]);
        var userRepository = Substitute.For<ISysUserRepository>();
        userRepository.GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns((SysUser?)null);

        var handler = new AddSysJobCommandHandler(repository, Registry(descriptor), Cron(), Ids(),
            agentReader, userRepository, toolCatalog);

        var baseTask = TaskJson(new AiAgentRunTaskOptions(7, "巡检"));
        var agentError = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new AddSysJobCommand(Body(executorName: "aiAgentRun", jobParams: baseTask)),
                CancellationToken.None).AsTask());
        Assert.Contains("智能体", agentError.Message, StringComparison.Ordinal);

        agentReader.GetAsync(Arg.Any<long>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(PublishedAgent());

        var invalidWhitelist = TaskJson(new AiAgentRunTaskOptions(7, "巡检",
            WriteToolWhitelist: ["business:unknown"]));
        var whitelistError = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new AddSysJobCommand(Body(executorName: "aiAgentRun", jobParams: invalidWhitelist)),
                CancellationToken.None).AsTask());
        Assert.Contains("白名单", whitelistError.Message, StringComparison.Ordinal);

        var memoryWhitelist = TaskJson(new AiAgentRunTaskOptions(7, "巡检",
            WriteToolWhitelist: ["builtin:save_memory"]));
        var memoryError = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new AddSysJobCommand(Body(executorName: "aiAgentRun", jobParams: memoryWhitelist)),
                CancellationToken.None).AsTask());
        Assert.Contains("白名单", memoryError.Message, StringComparison.Ordinal);

        var invalidRecipient = TaskJson(new AiAgentRunTaskOptions(7, "巡检",
            RecipientUserIds: [5]));
        var recipientError = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new AddSysJobCommand(Body(executorName: "aiAgentRun", jobParams: invalidRecipient)),
                CancellationToken.None).AsTask());
        Assert.Contains("接收人", recipientError.Message, StringComparison.Ordinal);
        await repository.DidNotReceive().AddAsync(Arg.Any<SysJob>(), Arg.Any<CancellationToken>());

        var valid = TaskJson(new AiAgentRunTaskOptions(7, "巡检",
            WriteToolWhitelist: ["business:propose_document"]));
        await handler.Handle(new AddSysJobCommand(Body(executorName: "aiAgentRun", jobParams: valid)),
            CancellationToken.None);
        await repository.Received(1).AddAsync(Arg.Any<SysJob>(), Arg.Any<CancellationToken>());
    }

    /// <summary>按执行参数 Schema 的字段口径序列化（不写记录上的计算属性）</summary>
    private static string TaskJson(AiAgentRunTaskOptions task) => JsonSerializer.Serialize(new
    {
        agentId = task.AgentId,
        taskPrompt = task.TaskPrompt,
        runIdentity = task.RunIdentity,
        maxTurns = task.MaxTurns,
        budgetTokens = task.BudgetTokens,
        timeoutSeconds = task.TimeoutSeconds,
        writeToolWhitelist = task.WriteToolWhitelist,
        recipientUserIds = task.RecipientUserIds,
        retryOnFailure = task.RetryOnFailure,
        resumeRunId = task.ResumeRunId
    }, JsonDefaults.Web);

    private static AiPublishedAgent PublishedAgent() => new(
        7, 70, "agent-7", "巡检助手", "负责巡检", 1, "hash",
        new AiAgentSnapshot("single", "chat-main",
            new AiAgentPromptSnapshot("system.assistant", 1, "正文"),
            new AiAgentModelParameters(), new AiAgentKnowledgeConfig(),
            new AiAgentSkillsConfig(), new AiAgentOrchestrationConfig(), new AiAgentBasicConfig()),
        []);

    private static SysJob CreateEntity(string triggerType = "cron", string? cron = "0 0 3 * * ?")
        => SysJob.Create(JobIdValue, "每日清理", OpenExecutor, triggerType, cron, null, null, null, null, null, false);

    private static CustomJobBo Body(string jobName = "每日清理", string executorName = OpenExecutor,
        string? triggerType = "cron", string? cron = "0 0 3 * * ?", int? interval = null,
        string? jobParams = null, int? maxRetry = null, int? retryInterval = null,
        string? description = null, bool paused = false) =>
        new(null, jobName, executorName, triggerType, cron, interval, jobParams, maxRetry, retryInterval,
            description, paused);

    private static JobExecutorDescriptor Descriptor(bool customSchedulable = true, bool paramsRequired = false,
        string? paramsSchema = null, string name = OpenExecutor)
        => new(name, typeof(SysJobCommandTests), "mudadmin", "单元测试执行器")
        {
            CustomSchedulable = customSchedulable,
            ParamsRequired = paramsRequired,
            ParamsSchema = paramsSchema
        };

    private static IJobExecutorRegistry Registry(JobExecutorDescriptor descriptor)
    {
        var registry = Substitute.For<IJobExecutorRegistry>();
        registry.All.Returns(new Dictionary<string, JobExecutorDescriptor>(StringComparer.OrdinalIgnoreCase)
        {
            [descriptor.Name] = descriptor
        });
        registry.Resolve(descriptor.Name).Returns(descriptor);
        return registry;
    }

    private static ICronScheduleValidator Cron(bool valid = true)
    {
        var validator = Substitute.For<ICronScheduleValidator>();
        validator.IsValid(Arg.Any<string?>()).Returns(valid);
        return validator;
    }

    private static IIdGenerator Ids(long value = JobIdValue)
    {
        var generator = Substitute.For<IIdGenerator>();
        generator.NextId().Returns(value);
        return generator;
    }
}
