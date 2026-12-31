using System.Globalization;
using System.Text.Json;

using Mediator;

using NSubstitute;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.AI.Automation;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Application.Monitor;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.AI.Automation;

/// <summary>
/// AI 自动任务（业务化任务定义）单元测试：
/// 执行计划换算与反解析、结构化请求转既有自定义任务命令体、归属与执行器守卫、
/// 总开关约束、2000 字中文提示词落库长度、选项聚合与执行计划预览。
/// </summary>
public sealed class AiAutoTaskTests
{
    private const long JobIdValue = 1761900000000000001;
    private const string JobIdText = "1761900000000000001";
    private const long OwnerUserId = 7;
    private const long AgentIdValue = 7;
    private const string OwnedExecutor = AiAgentRunTaskOptions.ExecutorName;

    [Theory]
    [InlineData("daily", "09:30", null, null, "0 30 9 * * ?")]
    [InlineData("weekly", "10:05", 1, null, "0 5 10 ? * MON")]
    [InlineData("weekly", "23:59", 7, null, "0 59 23 ? * SUN")]
    [InlineData("monthly", "08:00", null, 31, "0 0 8 31 * ?")]
    public void 常用频率换算为Quartz表达式(string kind, string time, int? weekday, int? day, string expectedCron)
    {
        var schedule = new AiAutoTaskScheduleBo(kind, time, weekday, day, null);

        Assert.True(AiAutoTaskSchedule.TryBuild(schedule, Cron(), out var triggerType, out var cron, out var error));
        Assert.Null(error);
        Assert.Equal(CustomJobTriggerTypes.Cron, triggerType);
        Assert.Equal(expectedCron, cron);
    }

    [Fact]
    public void 仅手动不生成Cron表达式()
    {
        var schedule = new AiAutoTaskScheduleBo(AiAutoTaskSchedule.KindManual, null, null, null, null);

        Assert.True(AiAutoTaskSchedule.TryBuild(schedule, Cron(), out var triggerType, out var cron, out var error));
        Assert.Null(error);
        Assert.Equal(CustomJobTriggerTypes.Manual, triggerType);
        Assert.Null(cron);
    }

    [Fact]
    public void 自定义Cron合法原样保留且非法被拒()
    {
        var valid = new AiAutoTaskScheduleBo(AiAutoTaskSchedule.KindCustom, null, null, null, "0 0 9 ? * MON-FRI");
        Assert.True(AiAutoTaskSchedule.TryBuild(valid, Cron("0 0 9 ? * MON-FRI"), out var triggerType, out var cron,
            out var error));
        Assert.Null(error);
        Assert.Equal(CustomJobTriggerTypes.Cron, triggerType);
        Assert.Equal("0 0 9 ? * MON-FRI", cron);

        var blank = new AiAutoTaskScheduleBo(AiAutoTaskSchedule.KindCustom, null, null, null, "  ");
        Assert.False(AiAutoTaskSchedule.TryBuild(blank, Cron(), out _, out _, out var blankError));
        Assert.Equal("请填写 Cron 表达式", blankError);

        var invalid = new AiAutoTaskScheduleBo(AiAutoTaskSchedule.KindCustom, null, null, null, "not-cron");
        Assert.False(AiAutoTaskSchedule.TryBuild(invalid, Cron("0 0 9 ? * MON-FRI"), out _, out _,
            out var invalidError));
        Assert.Equal("Cron 表达式非法", invalidError);
    }

    [Theory]
    [InlineData(null, null, null, null, "请选择执行时间")]
    [InlineData("", null, null, null, "请选择执行时间")]
    [InlineData("daily", "25:00", null, null, "请选择执行时间")]
    [InlineData("weekly", "09:00", null, null, "请选择星期几")]
    [InlineData("weekly", "09:00", 8, null, "请选择星期几")]
    [InlineData("monthly", "09:00", null, null, "请选择每月日期（1~31）")]
    [InlineData("monthly", "09:00", null, 0, "请选择每月日期（1~31）")]
    [InlineData("monthly", "09:00", null, 32, "请选择每月日期（1~31）")]
    [InlineData("yearly", "09:00", null, null, "不支持的执行计划类型：yearly")]
    public void 非法执行计划返回中文原因(string? kind, string? time, int? weekday, int? day, string expected)
    {
        var schedule = kind is null && time is null
            ? null
            : new AiAutoTaskScheduleBo(kind, time, weekday, day, null);

        Assert.False(AiAutoTaskSchedule.TryBuild(schedule, Cron(), out _, out _, out var error));
        Assert.Equal(expected, error);
    }

    [Fact]
    public void 反解析与换算双向一致()
    {
        Assert.Equal(new AiAutoTaskScheduleDto("daily", "09:30", null, null, null),
            AiAutoTaskSchedule.Parse("cron", "0 30 9 * * ?"));
        Assert.Equal(new AiAutoTaskScheduleDto("weekly", "10:05", 1, null, null),
            AiAutoTaskSchedule.Parse("cron", "0 5 10 ? * MON"));
        Assert.Equal(new AiAutoTaskScheduleDto("weekly", "23:59", 7, null, null),
            AiAutoTaskSchedule.Parse("cron", "0 59 23 ? * SUN"));
        Assert.Equal(new AiAutoTaskScheduleDto("monthly", "08:00", null, 31, null),
            AiAutoTaskSchedule.Parse("cron", "0 0 8 31 * ?"));
        Assert.Equal(new AiAutoTaskScheduleDto("manual", null, null, null, null),
            AiAutoTaskSchedule.Parse("manual", null));
    }

    [Fact]
    public void 无法匹配模板的Cron落自定义并原样保留()
    {
        var custom = AiAutoTaskSchedule.Parse("cron", "0 0 9 ? * MON-FRI");
        Assert.Equal(new AiAutoTaskScheduleDto("custom", null, null, null, "0 0 9 ? * MON-FRI"), custom);

        var missing = AiAutoTaskSchedule.Parse("cron", null);
        Assert.Equal(new AiAutoTaskScheduleDto("custom", null, null, null, null), missing);

        var interval = AiAutoTaskSchedule.Parse("interval", null);
        Assert.Equal(new AiAutoTaskScheduleDto("custom", null, null, null, null), interval);
    }

    [Fact]
    public void 请求体生成任务参数并映射高级字段()
    {
        var body = Body(
            agentId: AgentIdValue.ToString(CultureInfo.InvariantCulture),
            taskPrompt: " 汇总昨日新增告警并生成日报 ",
            runIdentity: "CREATOR",
            maxTurns: 12,
            budgetTokens: 8_000,
            timeoutSeconds: 240,
            writeToolWhitelist: ["business:propose_document", "business:propose_document"],
            recipientUserIds: ["11", "12", "11"],
            retryOnFailure: true,
            schedule: new AiAutoTaskScheduleBo("daily", "09:00", null, null, null));

        var result = AiAutoTaskRules.BuildJobBody(body, null, true, Cron());

        Assert.Equal(OwnedExecutor, result.ExecutorName);
        Assert.Equal("每日告警日报", result.JobName);
        Assert.Equal(CustomJobTriggerTypes.Cron, result.TriggerType);
        Assert.Equal("0 0 9 * * ?", result.CronExpression);
        Assert.Null(result.MaxRetryTimes);
        Assert.Null(result.RetryInterval);
        Assert.Equal("任务说明", result.Description);
        Assert.False(result.Paused);

        using var document = JsonDocument.Parse(result.JobParams!);
        var root = document.RootElement;
        Assert.Equal(AgentIdValue, root.GetProperty("agentId").GetInt64());
        Assert.Equal("汇总昨日新增告警并生成日报", root.GetProperty("taskPrompt").GetString());
        Assert.Equal("creator", root.GetProperty("runIdentity").GetString());
        Assert.Equal(12, root.GetProperty("maxTurns").GetInt32());
        Assert.Equal(8_000, root.GetProperty("budgetTokens").GetInt32());
        Assert.Equal(240, root.GetProperty("timeoutSeconds").GetInt32());
        var whitelist = root.GetProperty("writeToolWhitelist").EnumerateArray()
            .Select(item => item.GetString()).ToArray();
        Assert.Equal("business:propose_document", Assert.Single(whitelist));
        var recipients = root.GetProperty("recipientUserIds").EnumerateArray()
            .Select(item => item.GetInt64()).ToArray();
        Assert.Equal(11L, recipients[0]);
        Assert.Equal(12L, recipients[1]);
        Assert.True(root.GetProperty("retryOnFailure").GetBoolean());
        Assert.False(root.TryGetProperty("resumeRunId", out _));
    }

    [Fact]
    public void 省略可选字段时任务参数不写入空值()
    {
        var body = Body(recipientUserIds: null, writeToolWhitelist: null, retryOnFailure: null);

        var result = AiAutoTaskRules.BuildJobBody(body, null, true, Cron());

        using var document = JsonDocument.Parse(result.JobParams!);
        var root = document.RootElement;
        Assert.False(root.TryGetProperty("writeToolWhitelist", out _));
        Assert.False(root.TryGetProperty("recipientUserIds", out _));
        Assert.False(root.TryGetProperty("retryOnFailure", out _));
        Assert.Equal("creator", root.GetProperty("runIdentity").GetString());
        Assert.True(AiAgentRunTaskOptions.Parse(result.JobParams) is { AgentId: AgentIdValue });
    }

    [Fact]
    public void 两千汉字提示词序列化后不超过任务参数上限()
    {
        var prompt = new string('任', AiAgentRunTaskOptions.MaxTaskPromptChars);
        var body = Body(taskPrompt: prompt);

        var result = AiAutoTaskRules.BuildJobBody(body, null, true, Cron());

        Assert.True(result.JobParams!.Length <= CustomJobConstants.MaxJobParamsLength,
            $"序列化长度 {result.JobParams!.Length} 超过上限 {CustomJobConstants.MaxJobParamsLength}");
        var parsed = AiAgentRunTaskOptions.Parse(result.JobParams);
        Assert.NotNull(parsed);
        Assert.Equal(prompt, parsed!.TaskPrompt);
        Assert.True(AiAgentRunTaskValidator.Validate(parsed, out var error));
        Assert.Null(error);
    }

    [Fact]
    public void 总开关关闭时拒绝启用但允许保存草稿()
    {
        var enabled = Assert.Throws<DomainException>(() =>
            AiAutoTaskRules.BuildJobBody(Body(paused: false), null, false, Cron()));
        Assert.Equal(AiAutoTaskRules.AutomationDisabledMessage, enabled.Message);

        var draft = AiAutoTaskRules.BuildJobBody(Body(paused: true), null, false, Cron());
        Assert.True(draft.Paused);
    }

    [Fact]
    public void 非法智能体或接收人主键被拒()
    {
        var missingAgent = Assert.Throws<DomainException>(() =>
            AiAutoTaskRules.BuildJobBody(Body(agentId: "abc"), null, true, Cron()));
        Assert.Equal("目标智能体不存在或未发布", missingAgent.Message);

        var zeroAgent = Assert.Throws<DomainException>(() =>
            AiAutoTaskRules.BuildJobBody(Body(agentId: "0"), null, true, Cron()));
        Assert.Equal("目标智能体不存在或未发布", zeroAgent.Message);

        var badRecipient = Assert.Throws<DomainException>(() =>
            AiAutoTaskRules.BuildJobBody(Body(recipientUserIds: ["11", "oops"]), null, true, Cron()));
        Assert.Equal("接收人主键必须为正数", badRecipient.Message);
    }

    [Fact]
    public void 执行计划非法时请求体构建给出同一原因()
    {
        var body = Body(schedule: new AiAutoTaskScheduleBo("custom", null, null, null, "bad"));

        var error = Assert.Throws<DomainException>(() => AiAutoTaskRules.BuildJobBody(body, null, true, Cron()));

        Assert.Equal("Cron 表达式非法", error.Message);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-1")]
    public async Task 非法任务主键按不存在处理(string jobId)
    {
        var repository = Substitute.For<ISysJobRepository>();
        var currentUser = CurrentUser(OwnerUserId);

        var error = await Assert.ThrowsAsync<DomainException>(() =>
            AiAutoTaskRules.LoadOwnedJobAsync(repository, currentUser, jobId, CancellationToken.None));

        Assert.Equal(AiAutoTaskRules.NotFoundMessage, error.Message);
        await repository.DidNotReceive().GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非本人任务按不存在处理而超管可见()
    {
        var repository = Substitute.For<ISysJobRepository>();
        repository.GetAsync(JobIdValue, Arg.Any<CancellationToken>())
            .Returns(Job(createBy: 99));

        var denied = await Assert.ThrowsAsync<DomainException>(() =>
            AiAutoTaskRules.LoadOwnedJobAsync(repository, CurrentUser(OwnerUserId), JobIdText,
                CancellationToken.None));
        Assert.Equal(AiAutoTaskRules.NotFoundMessage, denied.Message);

        var admin = await AiAutoTaskRules.LoadOwnedJobAsync(repository, CurrentUser(1, isAdmin: true),
            JobIdText, CancellationToken.None);
        Assert.Equal(JobIdValue, admin.JobId);

        repository.GetAsync(JobIdValue, Arg.Any<CancellationToken>())
            .Returns(Job(createBy: OwnerUserId));
        var owned = await AiAutoTaskRules.LoadOwnedJobAsync(repository, CurrentUser(OwnerUserId),
            JobIdText, CancellationToken.None);
        Assert.Equal(JobIdValue, owned.JobId);
    }

    [Fact]
    public async Task 非自动任务执行器的任务按不存在处理()
    {
        var repository = Substitute.For<ISysJobRepository>();
        repository.GetAsync(JobIdValue, Arg.Any<CancellationToken>())
            .Returns(Job(createBy: OwnerUserId, executorName: "demoJobClean"));

        var error = await Assert.ThrowsAsync<DomainException>(() =>
            AiAutoTaskRules.LoadOwnedJobAsync(repository, CurrentUser(OwnerUserId), JobIdText,
                CancellationToken.None));

        Assert.Equal(AiAutoTaskRules.NotFoundMessage, error.Message);
    }

    [Fact]
    public async Task 新建任务经Mediator编排既有新增命令()
    {
        var mediator = Substitute.For<IMediator>();
#pragma warning disable CA2012
        mediator.Send(Arg.Any<AddSysJobCommand>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(Vo()));
#pragma warning restore CA2012
        var handler = new CreateAiAutoTaskCommandHandler(mediator, Cron(), AiOptions(enabled: true));

        var id = await handler.Handle(new CreateAiAutoTaskCommand(Body()), CancellationToken.None);

        Assert.Equal(JobIdText, id);
        var command = (AddSysJobCommand)mediator.ReceivedCalls()
            .Single(call => call.GetMethodInfo().Name == "Send")
            .GetArguments()[0]!;
        Assert.Null(command.Body.JobId);
        Assert.Equal(OwnedExecutor, command.Body.ExecutorName);
        Assert.NotNull(command.Body.JobParams);
    }

    [Fact]
    public async Task 新建任务总开关关闭拒绝启用()
    {
        var mediator = Substitute.For<IMediator>();
        var handler = new CreateAiAutoTaskCommandHandler(mediator, Cron(), AiOptions(enabled: false));

        var error = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new CreateAiAutoTaskCommand(Body(paused: false)), CancellationToken.None).AsTask());

        Assert.Equal(AiAutoTaskRules.AutomationDisabledMessage, error.Message);
        await mediator.DidNotReceive().Send(Arg.Any<AddSysJobCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 修改任务携带原主键并复用更新命令()
    {
        var repository = Substitute.For<ISysJobRepository>();
        repository.GetAsync(JobIdValue, Arg.Any<CancellationToken>()).Returns(Job(createBy: OwnerUserId));
        var mediator = Substitute.For<IMediator>();
#pragma warning disable CA2012
        mediator.Send(Arg.Any<UpdateSysJobCommand>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(Vo()));
#pragma warning restore CA2012
        var handler = new UpdateAiAutoTaskCommandHandler(mediator, repository, CurrentUser(OwnerUserId), Cron(),
            AiOptions(enabled: true));

        var updated = await handler.Handle(
            new UpdateAiAutoTaskCommand(JobIdText, Body(jobName: "新名称")), CancellationToken.None);

        Assert.True(updated);
        var command = (UpdateSysJobCommand)mediator.ReceivedCalls()
            .Single(call => call.GetMethodInfo().Name == "Send")
            .GetArguments()[0]!;
        Assert.Equal(JobIdValue, command.Body.JobId);
        Assert.Equal("新名称", command.Body.JobName);
    }

    [Fact]
    public async Task 删除暂停恢复均经守卫后转发命令()
    {
        var repository = Substitute.For<ISysJobRepository>();
        repository.GetAsync(JobIdValue, Arg.Any<CancellationToken>()).Returns(Job(createBy: OwnerUserId));
        var mediator = Substitute.For<IMediator>();
#pragma warning disable CA2012
        mediator.Send(Arg.Any<DeleteSysJobCommand>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(true));
        mediator.Send(Arg.Any<PauseSysJobCommand>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(true));
        mediator.Send(Arg.Any<ResumeSysJobCommand>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(true));
#pragma warning restore CA2012
        var user = CurrentUser(OwnerUserId);

        Assert.True(await new DeleteAiAutoTaskCommandHandler(mediator, repository, user)
            .Handle(new DeleteAiAutoTaskCommand(JobIdText), CancellationToken.None));
        Assert.True(await new PauseAiAutoTaskCommandHandler(mediator, repository, user)
            .Handle(new PauseAiAutoTaskCommand(JobIdText), CancellationToken.None));
        Assert.True(await new ResumeAiAutoTaskCommandHandler(mediator, repository, user, AiOptions(enabled: true))
            .Handle(new ResumeAiAutoTaskCommand(JobIdText), CancellationToken.None));

        await mediator.Received(1).Send(new DeleteSysJobCommand(JobIdValue), Arg.Any<CancellationToken>());
        await mediator.Received(1).Send(new PauseSysJobCommand(JobIdValue), Arg.Any<CancellationToken>());
        await mediator.Received(1).Send(new ResumeSysJobCommand(JobIdValue), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 恢复任务总开关关闭拒绝且不转发命令()
    {
        var repository = Substitute.For<ISysJobRepository>();
        repository.GetAsync(JobIdValue, Arg.Any<CancellationToken>()).Returns(Job(createBy: OwnerUserId));
        var mediator = Substitute.For<IMediator>();
        var handler = new ResumeAiAutoTaskCommandHandler(mediator, repository, CurrentUser(OwnerUserId),
            AiOptions(enabled: false));

        var error = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new ResumeAiAutoTaskCommand(JobIdText), CancellationToken.None).AsTask());

        Assert.Equal(AiAutoTaskRules.AutomationDisabledMessage, error.Message);
        await mediator.DidNotReceive().Send(Arg.Any<ResumeSysJobCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 立即运行在内存调度模式返回人话拒绝()
    {
        var repository = Substitute.For<ISysJobRepository>();
        repository.GetAsync(JobIdValue, Arg.Any<CancellationToken>()).Returns(Job(createBy: OwnerUserId));
        var scheduler = Scheduler(manageable: false);
        var handler = new TriggerAiAutoTaskCommandHandler(repository, CurrentUser(OwnerUserId), scheduler);

        var error = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new TriggerAiAutoTaskCommand(JobIdText), CancellationToken.None).AsTask());

        Assert.Equal(AiAutoTaskRules.NotManageableMessage, error.Message);
        await scheduler.DidNotReceive().TriggerByKeyAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>(),
            Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 立即运行任务未同步到执行端返回人话拒绝()
    {
        var repository = Substitute.For<ISysJobRepository>();
        repository.GetAsync(JobIdValue, Arg.Any<CancellationToken>()).Returns(Job(createBy: OwnerUserId));
        var scheduler = Scheduler(manageable: true);
        scheduler.TriggerByKeyAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new KeyNotFoundException()));
        var handler = new TriggerAiAutoTaskCommandHandler(repository, CurrentUser(OwnerUserId), scheduler);

        var error = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new TriggerAiAutoTaskCommand(JobIdText), CancellationToken.None).AsTask());

        Assert.Equal(AiAutoTaskRules.NotSyncedMessage, error.Message);
    }

    [Fact]
    public async Task 立即运行按稳定JobKey触发()
    {
        var job = Job(createBy: OwnerUserId);
        var repository = Substitute.For<ISysJobRepository>();
        repository.GetAsync(JobIdValue, Arg.Any<CancellationToken>()).Returns(job);
        var scheduler = Scheduler(manageable: true);
        var handler = new TriggerAiAutoTaskCommandHandler(repository, CurrentUser(OwnerUserId), scheduler);

        var triggered = await handler.Handle(new TriggerAiAutoTaskCommand(JobIdText),
            CancellationToken.None);

        Assert.True(triggered);
        await scheduler.Received(1).TriggerByKeyAsync(job.JobKey, job.JobGroup, null, null,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 立即运行越权任务不触达调度器()
    {
        var repository = Substitute.For<ISysJobRepository>();
        repository.GetAsync(JobIdValue, Arg.Any<CancellationToken>()).Returns(Job(createBy: 99));
        var scheduler = Scheduler(manageable: true);
        var handler = new TriggerAiAutoTaskCommandHandler(repository, CurrentUser(OwnerUserId), scheduler);

        var error = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new TriggerAiAutoTaskCommand(JobIdText), CancellationToken.None).AsTask());

        Assert.Equal(AiAutoTaskRules.NotFoundMessage, error.Message);
        await scheduler.DidNotReceive().TriggerByKeyAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>(),
            Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 可写工具策略排除只读与记忆写入类工具()
    {
        var catalog = Substitute.For<IAiToolCatalog>();
        catalog.ListAsync(Arg.Any<CancellationToken>()).Returns(new List<AiToolDescriptor>
        {
            new("write_doc", "写文档", "desc", "business", "business:propose_document", true,
                AiToolCapability.WritesFiles),
            new("read_doc", "读文档", "desc", "business", "business:query_document", false,
                AiToolCapability.ReadOnly),
            new(AiAgentRunReservedTools.SaveMemory, "保存记忆", "desc", "builtin", "builtin:save_memory", false,
                AiToolCapability.WritesFiles),
            new("approve_flow", "审批流程", "desc", "business", "business:approve_task", true,
                AiToolCapability.WritesFiles)
        });

        var tools = await AiAgentRunToolPolicy.AllowedWriteToolsAsync(catalog, CancellationToken.None);

        Assert.Equal("business:approve_task,business:propose_document",
            string.Join(",", tools.Select(tool => tool.ToolKey)));
        var keys = await AiAgentRunToolPolicy.AllowedWriteToolKeysAsync(catalog, CancellationToken.None);
        Assert.DoesNotContain("business:query_document", keys);
        Assert.DoesNotContain("builtin:save_memory", keys);
        Assert.Contains("business:propose_document", keys);
        Assert.DoesNotContain("business:propose_document",
            await AiAgentRunToolPolicy.AllowedWriteToolKeysAsync(null, CancellationToken.None));
    }

    [Fact]
    public async Task 选项聚合返回总开关默认值与过滤后的候选()
    {
        var agentReader = Substitute.For<IAiAgentRuntimeReader>();
        agentReader.ListPublishedAsync(AiAgentDomains.Admin, Arg.Any<CancellationToken>())
            .Returns(new List<AiPublishedAgent> { PublishedAgent(9, "普通助手") });
        var catalog = Substitute.For<IAiToolCatalog>();
        catalog.ListAsync(Arg.Any<CancellationToken>()).Returns(new List<AiToolDescriptor>
        {
            new("write_doc", "写文档", "生成文档", "business", "business:propose_document", true,
                AiToolCapability.WritesFiles),
            new("read_doc", "读文档", "查询文档", "business", "business:query_document", false,
                AiToolCapability.ReadOnly)
        });
        var user = Substitute.For<ICurrentUser>();
        user.LoginUser.Returns(new LoginUser { UserId = OwnerUserId, Nickname = "张三", Username = "zhangsan" });
        var handler = new GetAiAutoTaskOptionsQueryHandler(agentReader, user,
            AiOptions(enabled: false, maxTurnsDefault: 12, timeoutSecondsDefault: 180), catalog);

        var options = await handler.Handle(new GetAiAutoTaskOptionsQuery(), CancellationToken.None);

        Assert.False(options.AutomationEnabled);
        Assert.Equal(OwnerUserId.ToString(CultureInfo.InvariantCulture), options.CurrentUser?.Id);
        Assert.Equal("张三", options.CurrentUser?.Name);
        var agent = Assert.Single(options.Agents);
        Assert.Equal("9", agent.Id);
        Assert.Equal("普通助手", agent.Name);
        var tool = Assert.Single(options.WriteTools);
        Assert.Equal("business:propose_document", tool.ToolKey);
        Assert.Equal(AiAgentRunTaskOptions.MaxTaskPromptChars, options.Limits.TaskPromptMaxChars);
        Assert.Equal(12, options.Limits.MaxTurnsDefault);
        Assert.Equal(180, options.Limits.TimeoutSecondsDefault);
    }

    [Fact]
    public async Task 计划预览复用换算结果与解释器未来时刻()
    {
        var plan = Substitute.For<ISchedulePlanExplainer>();
        var fireTimes = new List<DateTimeOffset>
        {
            new(2026, 12, 31, 1, 0, 0, TimeSpan.Zero),
            new(2027, 1, 1, 1, 0, 0, TimeSpan.Zero),
            new(2027, 1, 2, 1, 0, 0, TimeSpan.Zero)
        };
        plan.Explain(CustomJobTriggerTypes.Cron, "0 0 9 * * ?", null, 3, null)
            .Returns(new SchedulePlanExplanationDto(CustomJobTriggerTypes.Cron, "0 0 9 * * ?", true, fireTimes,
                "每天 09:00"));
        var handler = new PreviewAiAutoTaskScheduleQueryHandler(Cron(), plan);

        var preview = await handler.Handle(
            new PreviewAiAutoTaskScheduleQuery(new AiAutoTaskScheduleBo("daily", "09:00", null, null, null)),
            CancellationToken.None);

        Assert.True(preview.Valid);
        Assert.Null(preview.Error);
        Assert.Equal(CustomJobTriggerTypes.Cron, preview.TriggerType);
        Assert.Equal("0 0 9 * * ?", preview.CronExpression);
        Assert.Equal(3, preview.NextFireTimes.Count);
        plan.Received(1).Explain(CustomJobTriggerTypes.Cron, "0 0 9 * * ?", null, 3, null);
    }

    [Fact]
    public async Task 计划预览非法输入不抛异常且不调用解释器()
    {
        var plan = Substitute.For<ISchedulePlanExplainer>();
        var handler = new PreviewAiAutoTaskScheduleQueryHandler(Cron("0 0 9 * * ?"), plan);

        var preview = await handler.Handle(
            new PreviewAiAutoTaskScheduleQuery(new AiAutoTaskScheduleBo("custom", null, null, null, "bad")),
            CancellationToken.None);

        Assert.False(preview.Valid);
        Assert.Equal("Cron 表达式非法", preview.Error);
        Assert.Empty(preview.NextFireTimes);
        plan.DidNotReceive().Explain(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<int?>(), Arg.Any<int>(),
            Arg.Any<DateTimeOffset?>());
    }

    [Fact]
    public async Task 计划预览解释失败时透出原因()
    {
        var plan = Substitute.For<ISchedulePlanExplainer>();
        plan.Explain(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<int?>(), Arg.Any<int>(), Arg.Any<DateTimeOffset?>())
            .Returns(new SchedulePlanExplanationDto(CustomJobTriggerTypes.Cron, "0 0 8 31 * ?", false, [], "日期超出"));
        var handler = new PreviewAiAutoTaskScheduleQueryHandler(Cron(), plan);

        var preview = await handler.Handle(
            new PreviewAiAutoTaskScheduleQuery(new AiAutoTaskScheduleBo("monthly", "08:00", null, 31, null)),
            CancellationToken.None);

        Assert.False(preview.Valid);
        Assert.Equal("日期超出", preview.Error);
        Assert.Empty(preview.NextFireTimes);
    }

    private static AiAutoTaskBo Body(
        string jobName = "每日告警日报",
        string agentId = "7",
        string taskPrompt = "汇总昨日新增告警并生成日报",
        string? runIdentity = null,
        int? maxTurns = null,
        int? budgetTokens = null,
        int? timeoutSeconds = null,
        IReadOnlyList<string>? writeToolWhitelist = null,
        IReadOnlyList<string>? recipientUserIds = null,
        bool? retryOnFailure = null,
        AiAutoTaskScheduleBo? schedule = null,
        bool paused = false) =>
        new(
            JobName: jobName,
            Description: "任务说明",
            AgentId: agentId,
            TaskPrompt: taskPrompt,
            RunIdentity: runIdentity,
            MaxTurns: maxTurns,
            BudgetTokens: budgetTokens,
            TimeoutSeconds: timeoutSeconds,
            WriteToolWhitelist: writeToolWhitelist,
            RecipientUserIds: recipientUserIds,
            RetryOnFailure: retryOnFailure,
            Schedule: schedule ?? new AiAutoTaskScheduleBo("daily", "09:00", null, null, null),
            Paused: paused);

    private static SysJob Job(long createBy, string executorName = OwnedExecutor)
    {
        var entity = SysJob.Create(JobIdValue, "每日告警日报", executorName, CustomJobTriggerTypes.Cron,
            "0 0 9 * * ?", null, null, null, null, "任务说明", false);
        entity.CreateBy = createBy;
        return entity;
    }

    private static CustomJobVo Vo() => new(
        JobIdText, $"custom-{JobIdValue}", "每日告警日报", OwnedExecutor, "custom", "任务说明",
        CustomJobTriggerTypes.Cron, "0 0 9 * * ?", null, null, null, null, false, null, null);

    private static ICronScheduleValidator Cron(params string[] validExpressions)
    {
        var allow = new HashSet<string>(validExpressions, StringComparer.Ordinal);
        var validator = Substitute.For<ICronScheduleValidator>();
        validator.IsValid(Arg.Any<string?>())
            .Returns(call => call.Arg<string?>() is { } cron && allow.Contains(cron));
        return validator;
    }

    private static IOptions<AiOptions> AiOptions(bool enabled, int maxTurnsDefault = 10,
        int timeoutSecondsDefault = 300) =>
        Options.Create(new AiOptions
        {
            Automation = new AiAutomationOptions
            {
                Enabled = enabled,
                MaxTurnsDefault = maxTurnsDefault,
                TimeoutSecondsDefault = timeoutSecondsDefault
            }
        });

    private static IJobScheduler Scheduler(bool manageable)
    {
        var scheduler = Substitute.For<IJobScheduler>();
        scheduler.Manageable.Returns(manageable);
        return scheduler;
    }

    private static ICurrentUser CurrentUser(long userId, bool isAdmin = false)
    {
        var loginUser = new LoginUser { UserId = userId };
        if (isAdmin)
        {
            loginUser.RolePermission.Add(SystemConstants.SuperAdminRoleKey);
        }

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.LoginUser.Returns(loginUser);
        currentUser.IsAdmin.Returns(isAdmin);
        currentUser.UserId.Returns(userId);
        return currentUser;
    }

    private static AiPublishedAgent PublishedAgent(long agentId, string name) => new(
        agentId, agentId + 1, $"agent-{agentId}", name, "负责汇总", 1, "hash",
        new AiAgentSnapshot("single", "chat-main",
            new AiAgentPromptSnapshot("system.assistant", 1, "正文"),
            new AiAgentModelParameters(), new AiAgentKnowledgeConfig(),
            new AiAgentSkillsConfig(), new AiAgentOrchestrationConfig(), new AiAgentBasicConfig()),
        []);
}
