using System.Text.Json;

using Mediator;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

using MudAdmin.Api.Automation;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.Ai.Automation;
using MudAdmin.Application.System.Ports;
using MudAdmin.AI;
using MudAdmin.AI.Tools;
using MudAdmin.Domain.System;
using MudAdmin.Identity;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;
using MudAdmin.Domain.AI;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// 自动运行执行引擎（docs/需求说明-05-AI.md）：
/// 用确定性假 IAiChatClient / 内存存储驱动，验证身份合成、白名单透传、提案裁决、
/// 预算收敛、终态与投递解耦、租约丢失语义；不依赖真实大模型。
/// </summary>
[Trait("Category", "Component")]
public sealed class AiAgentRunEngineTests
{
    private const long OwnerUserId = 42;

    [Fact]
    public async Task 只读任务应成功并投递结果()
    {
        var (engine, store, _, messages) = Build(
            reply: new AiChatReply("s-1", "结论：一切正常", "m1", InputTokens: 10, OutputTokens: 5, ToolCalls: 2));

        var outcome = await engine.ExecuteAsync(NewRun(), CancellationToken.None);

        Assert.Equal(SysAiAgentRun.StatusSucceeded, outcome.Status);
        Assert.Null(outcome.ErrorCode);
        Assert.Equal(2, outcome.UsedTurns);
        Assert.Equal(SysAiAgentRun.DeliveryDelivered, outcome.DeliveryStatus);
        Assert.Equal(SysAiAgentRun.StatusSucceeded, (await store.FindByIdAsync(1))!.Status);
        Assert.Equal(15, (await store.FindByIdAsync(1))!.UsedTokens);
        Assert.Equal(new long[] { OwnerUserId }, messages.Recipients);
        Assert.Contains("AI 自动任务完成", messages.Payload!.Message, StringComparison.Ordinal);
        Assert.EndsWith("/ai/agent-run?id=1", messages.Payload.Path, StringComparison.Ordinal);
    }

    /// <summary>creator 模式必须在请求作用域内把身份交给聊天链路（角色/部门/数据权限由既有装配决定）。</summary>
    [Fact]
    public async Task creator模式应在身份作用域内驱动会话()
    {
        LoginUser? seen = null;
        var (engine, _, chat, _) = Build(reply: Reply("ok"), onChat: _ => seen = CurrentUserAmbient.Current);

        var outcome = await engine.ExecuteAsync(NewRun(), CancellationToken.None);

        Assert.Equal(SysAiAgentRun.StatusSucceeded, outcome.Status);
        Assert.NotNull(seen);
        Assert.Equal(OwnerUserId, seen!.UserId);
        Assert.False(seen.IsSuperAdmin);
        Assert.Equal("mud-admin-2026", seen.ClientId);
        Assert.NotNull(chat.LastRequest?.AutoRun);
        Assert.Empty(chat.LastRequest!.AutoRun!.AutoExecutableWriteTools!);
        // 提示词必须包含服务端注入的约束段，且不受 taskPrompt 内容影响
        var prompt = Assert.Single(chat.LastRequest.Messages).Content;
        Assert.Contains("本次为无人值守自动运行", prompt, StringComparison.Ordinal);
        Assert.Contains("只能使用系统已授权的工具", prompt, StringComparison.Ordinal);
    }

    /// <summary>执行身份取 ExecutedUserId（实际以谁的身份跑），缺失时才回落任务归属人。</summary>
    [Fact]
    public async Task creator模式执行身份应优先使用ExecutedUserId()
    {
        LoginUser? seen = null;
        var (engine, _, _, _) = Build(reply: Reply("ok"), onChat: _ => seen = CurrentUserAmbient.Current);

        var outcome = await engine.ExecuteAsync(NewRun(ownerUserId: OwnerUserId, executedUserId: 99),
            CancellationToken.None);

        Assert.Equal(SysAiAgentRun.StatusSucceeded, outcome.Status);
        Assert.NotNull(seen);
        Assert.Equal(99, seen!.UserId);
    }

    /// <summary>system 模式：无归属、非超管，写工具白名单即使声明也必须为空（引擎侧兜底）。</summary>
    [Fact]
    public async Task system模式应合成只读身份并清空写工具白名单()
    {
        LoginUser? seen = null;
        var (engine, _, chat, _) = Build(
            taskOptions: new AiAgentRunTaskOptions(7, "巡检", RunIdentity: SysAiAgentRun.IdentitySystem,
                WriteToolWhitelist: ["propose_document"]),
            reply: Reply("ok"),
            onChat: _ => seen = CurrentUserAmbient.Current);

        var run = NewRun(runIdentity: SysAiAgentRun.IdentitySystem, executedUserId: 0);
        var outcome = await engine.ExecuteAsync(run, CancellationToken.None);

        Assert.Equal(SysAiAgentRun.StatusSucceeded, outcome.Status);
        Assert.NotNull(seen);
        Assert.Equal(0, seen!.UserId);
        Assert.False(seen.IsSuperAdmin);
        Assert.Equal("ai-agent-runtime", seen.Username);
        Assert.NotNull(chat.LastRequest?.AutoRun);
        Assert.NotNull(chat.LastRequest!.AutoRun!.AutoExecutableWriteTools);
        Assert.Empty(chat.LastRequest.AutoRun.AutoExecutableWriteTools!);
    }

    /// <summary>白名单内提案按创建者身份复用既有确认命令自动闭环，重复调用只执行一次。</summary>
    [Fact]
    public async Task 白名单内提案应自动确认且重复执行只成功一次()
    {
        var pending = new AiPendingAction(900, "发起流程", "markdown", "摘要",
            ActionKind: "start_process",
            ToolKey: AiToolKeys.Business(AiToolCatalog.StartProcessProposalToolName));

        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<ConfirmAiToolActionCommand>(), Arg.Any<CancellationToken>())
            .Returns(new AiToolActionResult(true, "已发起"));

        var (engine, _, _, _) = Build(
            taskOptions: new AiAgentRunTaskOptions(7, "发起流程",
                WriteToolWhitelist: [AiToolKeys.Business(AiToolCatalog.StartProcessProposalToolName)]),
            pendingAction: pending,
            mediator: mediator,
            reply: Reply("ok", toolCalls: 1));

        var first = await engine.ExecuteAsync(NewRun(), CancellationToken.None);
        var second = await engine.ExecuteAsync(NewRun(), CancellationToken.None);

        Assert.Equal(SysAiAgentRun.StatusSucceeded, first.Status);
        // 同一轮槽位被取走后第二次不再产生提案
        Assert.Equal(SysAiAgentRun.StatusSucceeded, second.Status);
        await mediator.Received(1).Send(Arg.Any<ConfirmAiToolActionCommand>(), Arg.Any<CancellationToken>());
    }

    /// <summary>未授权提案不得自动执行，转 NeedsAttention 并把提案留给人工。</summary>
    [Fact]
    public async Task 未授权提案应转需人工且不调用确认命令()
    {
        var pending = new AiPendingAction(901, "发起流程", "markdown", "摘要",
            ActionKind: "start_process",
            ToolKey: AiToolKeys.Business(AiToolCatalog.StartProcessProposalToolName));

        var mediator = Substitute.For<IMediator>();
        var (engine, store, _, _) = Build(
            taskOptions: new AiAgentRunTaskOptions(7, "只做只读巡检"),
            pendingAction: pending,
            mediator: mediator,
            reply: Reply("ok"));

        var outcome = await engine.ExecuteAsync(NewRun(), CancellationToken.None);

        Assert.Equal(SysAiAgentRun.StatusNeedsAttention, outcome.Status);
        Assert.Equal(AiAgentRunErrorCodes.ProposalBlocked, outcome.ErrorCode);
        Assert.Equal(SysAiAgentRun.StatusNeedsAttention, (await store.FindByIdAsync(1))!.Status);
        await mediator.DidNotReceive().Send(Arg.Any<ConfirmAiToolActionCommand>(), Arg.Any<CancellationToken>());
    }

    /// <summary>确认命令失败（如归属校验不通过）同样转 NeedsAttention，绝不静默重开。</summary>
    [Fact]
    public async Task 提案确认失败应转需人工()
    {
        var pending = new AiPendingAction(902, "发起流程", "markdown", "摘要",
            ActionKind: "start_process",
            ToolKey: AiToolKeys.Business(AiToolCatalog.StartProcessProposalToolName));

        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<ConfirmAiToolActionCommand>(), Arg.Any<CancellationToken>())
            .Returns(new AiToolActionResult(false, "无权办理"));

        var (engine, _, _, _) = Build(
            taskOptions: new AiAgentRunTaskOptions(7, "发起流程",
                WriteToolWhitelist: [AiToolKeys.Business(AiToolCatalog.StartProcessProposalToolName)]),
            pendingAction: pending,
            mediator: mediator,
            reply: Reply("ok"));

        var outcome = await engine.ExecuteAsync(NewRun(), CancellationToken.None);

        Assert.Equal(SysAiAgentRun.StatusNeedsAttention, outcome.Status);
        Assert.Equal(AiAgentRunErrorCodes.ProposalBlocked, outcome.ErrorCode);
    }

    /// <summary>轮次预算越限：引擎以假件返回的 BudgetExceeded 为准转 NeedsAttention，不再继续消耗。</summary>
    [Fact]
    public async Task 轮次越限应转需人工并记账()
    {
        var (engine, store, _, _) = Build(reply: Reply("已达到上限", toolCalls: 11, budgetExceeded: true));

        var outcome = await engine.ExecuteAsync(NewRun(maxTurns: 10), CancellationToken.None);

        Assert.Equal(SysAiAgentRun.StatusNeedsAttention, outcome.Status);
        Assert.Equal(AiAgentRunErrorCodes.MaxTurnsExceeded, outcome.ErrorCode);
        Assert.Equal(11, outcome.UsedTurns);
        var row = await store.FindByIdAsync(1);
        Assert.Equal(SysAiAgentRun.StatusNeedsAttention, row!.Status);
        Assert.Equal(11, row.UsedTurns);
    }

    /// <summary>token 预算越限同样转 NeedsAttention（预算为 0 表示不限）。</summary>
    [Fact]
    public async Task token预算越限应转需人工()
    {
        var (engine, _, _, _) = Build(reply: Reply("内容", inputTokens: 900, outputTokens: 200));

        var outcome = await engine.ExecuteAsync(NewRun(budgetTokens: 1000), CancellationToken.None);

        Assert.Equal(SysAiAgentRun.StatusNeedsAttention, outcome.Status);
        Assert.Equal(AiAgentRunErrorCodes.BudgetExceeded, outcome.ErrorCode);
    }

    /// <summary>投递失败不得改写运行终态，只把 delivery_status 标为 Failed。</summary>
    [Fact]
    public async Task 投递失败不应改变成功终态()
    {
        var messages = Substitute.For<IMessageService>();
        messages.PublishMessageAsync(Arg.Any<IReadOnlyList<long>>(), Arg.Any<PushPayload>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("消息服务不可用"));

        var (engine, store, _, _) = Build(reply: Reply("ok"), messages: messages);

        var outcome = await engine.ExecuteAsync(NewRun(), CancellationToken.None);

        Assert.Equal(SysAiAgentRun.StatusSucceeded, outcome.Status);
        Assert.Equal(SysAiAgentRun.DeliveryFailed, outcome.DeliveryStatus);
        var row = await store.FindByIdAsync(1);
        Assert.Equal(SysAiAgentRun.StatusSucceeded, row!.Status);
        Assert.Equal(SysAiAgentRun.DeliveryFailed, row.DeliveryStatus);
    }

    /// <summary>无接收人时跳过投递，但运行终态仍是成功。</summary>
    [Fact]
    public async Task 无接收人时应跳过投递()
    {
        var (engine, store, _, messages) = Build(reply: Reply("ok"));
        // system 归因且未声明接收人：无投递对象，跳过投递但运行照常成功
        var run = NewRun(ownerUserId: 0, executedUserId: 0, runIdentity: SysAiAgentRun.IdentitySystem);

        var outcome = await engine.ExecuteAsync(run, CancellationToken.None);

        Assert.Equal(SysAiAgentRun.StatusSucceeded, outcome.Status);
        Assert.Equal(SysAiAgentRun.DeliverySkipped, outcome.DeliveryStatus);
        Assert.Null(messages.Recipients);
        Assert.Equal(SysAiAgentRun.DeliverySkipped, (await store.FindByIdAsync(1))!.DeliveryStatus);
    }

    /// <summary>早失败（关联任务被删）也必须告知配置人，而不是静默 Skipped。</summary>
    [Fact]
    public async Task 任务被删除时应失败并投递告警()
    {
        var (engine, store, _, messages) = Build(reply: Reply("ok"), jobExists: false);

        var outcome = await engine.ExecuteAsync(NewRun(), CancellationToken.None);

        Assert.Equal(SysAiAgentRun.StatusFailed, outcome.Status);
        Assert.Equal(AiAgentRunErrorCodes.TaskMissing, outcome.ErrorCode);
        Assert.Equal(SysAiAgentRun.DeliveryDelivered, outcome.DeliveryStatus);
        Assert.Contains("AI 自动任务失败", messages.Payload!.Message, StringComparison.Ordinal);
        Assert.Equal(SysAiAgentRun.StatusFailed, (await store.FindByIdAsync(1))!.Status);
    }

    /// <summary>创建者停用时引擎拒绝执行（触发侧已拦截，这里兜底）。</summary>
    [Fact]
    public async Task 创建者失效时应失败()
    {
        var (engine, _, _, _) = Build(reply: Reply("ok"), ownerStatus: "1");

        var outcome = await engine.ExecuteAsync(NewRun(), CancellationToken.None);

        Assert.Equal(SysAiAgentRun.StatusFailed, outcome.Status);
        Assert.Equal(AiAgentRunErrorCodes.OwnerInvalid, outcome.ErrorCode);
    }

    /// <summary>智能体未发布时直接失败，不发起会话。</summary>
    [Fact]
    public async Task 智能体未发布时应失败且不调用模型()
    {
        var (engine, _, chat, _) = Build(reply: Reply("ok"), agentExists: false);

        var outcome = await engine.ExecuteAsync(NewRun(), CancellationToken.None);

        Assert.Equal(SysAiAgentRun.StatusFailed, outcome.Status);
        Assert.Equal(AiAgentRunErrorCodes.AgentUnavailable, outcome.ErrorCode);
        Assert.Null(chat.LastRequest);
    }

    /// <summary>续租失败说明实例已不是持有者：置 Interrupted 交回收流程，且不覆盖其他实例的结果、不投递。</summary>
    [Fact]
    public async Task 失去租约应置中断态且不投递()
    {
        var (engine, store, _, messages) = Build(
            handler: async ct =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                return Reply("ok");
            },
            renewLeaseSucceeds: false, leaseSeconds: 1);

        var outcome = await engine.ExecuteAsync(NewRun(), CancellationToken.None);

        Assert.Equal(SysAiAgentRun.StatusInterrupted, outcome.Status);
        Assert.Equal(AiAgentRunErrorCodes.Interrupted, outcome.ErrorCode);
        Assert.Equal(SysAiAgentRun.StatusInterrupted, (await store.FindByIdAsync(1))!.Status);
        Assert.Null(messages.Recipients);
    }

    /// <summary>白名单含未注册 / 非写类工具键：运行前直接拒绝，不调用模型也不产生提案。</summary>
    [Fact]
    public async Task 白名单含未注册工具键应转需人工且不调用模型()
    {
        var catalog = BuildCatalog(); // 目录为空：任何写工具键都不合法
        var (engine, store, chat, _) = Build(
            taskOptions: new AiAgentRunTaskOptions(7, "巡检",
                WriteToolWhitelist: [AiToolKeys.Business(AiToolCatalog.StartProcessProposalToolName)]),
            toolCatalog: catalog);

        var outcome = await engine.ExecuteAsync(NewRun(), CancellationToken.None);

        Assert.Equal(SysAiAgentRun.StatusNeedsAttention, outcome.Status);
        Assert.Equal(AiAgentRunErrorCodes.InvalidWriteToolWhitelist, outcome.ErrorCode);
        Assert.Equal(SysAiAgentRun.StatusNeedsAttention, (await store.FindByIdAsync(1))!.Status);
        Assert.Null(chat.LastRequest);
    }

    /// <summary>记忆写入类工具在目录装配期被恒剔，白名单声明它们会静默失效，运行前必须转需人工。</summary>
    [Fact]
    public async Task 白名单含记忆写入工具应转需人工且不调用模型()
    {
        const string memoryTool = AiToolCatalog.SaveMemoryToolName;
        var memoryKey = AiToolKeys.Builtin(memoryTool);
        var catalog = Substitute.For<IAiToolCatalog>();
        catalog.ListAsync(Arg.Any<CancellationToken>())
            .Returns([new AiToolDescriptor(memoryTool, memoryTool, "保存记忆", "内置", memoryKey,
                RequiresGrant: false, Capability: AiToolCapability.WritesFiles)]);
        var (engine, store, chat, _) = Build(
            taskOptions: new AiAgentRunTaskOptions(7, "巡检", WriteToolWhitelist: [memoryKey]),
            toolCatalog: catalog);

        var outcome = await engine.ExecuteAsync(NewRun(), CancellationToken.None);

        Assert.Equal(SysAiAgentRun.StatusNeedsAttention, outcome.Status);
        Assert.Equal(AiAgentRunErrorCodes.InvalidWriteToolWhitelist, outcome.ErrorCode);
        Assert.Equal(SysAiAgentRun.StatusNeedsAttention, (await store.FindByIdAsync(1))!.Status);
        Assert.Null(chat.LastRequest);
    }

    /// <summary>预算已超限时不得再自动确认写提案：提案保持 Pending 留待人工，运行转需人工。</summary>
    [Fact]
    public async Task 预算越限不得自动确认提案()
    {
        var pending = new AiPendingAction(903, "发起流程", "markdown", "摘要",
            ActionKind: "start_process",
            ToolKey: AiToolKeys.Business(AiToolCatalog.StartProcessProposalToolName));
        var mediator = Substitute.For<IMediator>();
        var (engine, store, _, _) = Build(
            taskOptions: new AiAgentRunTaskOptions(7, "发起流程",
                WriteToolWhitelist: [AiToolKeys.Business(AiToolCatalog.StartProcessProposalToolName)]),
            pendingAction: pending,
            mediator: mediator,
            reply: Reply("ok", toolCalls: 11, budgetExceeded: true));

        var outcome = await engine.ExecuteAsync(NewRun(maxTurns: 10), CancellationToken.None);

        Assert.Equal(SysAiAgentRun.StatusNeedsAttention, outcome.Status);
        Assert.Equal(AiAgentRunErrorCodes.MaxTurnsExceeded, outcome.ErrorCode);
        Assert.Equal(SysAiAgentRun.StatusNeedsAttention, (await store.FindByIdAsync(1))!.Status);
        await mediator.DidNotReceive().Send(Arg.Any<ConfirmAiToolActionCommand>(), Arg.Any<CancellationToken>());
    }

    /// <summary>终态写入被忽略（记录已被取消/回收）时不得投递与现状矛盾的结果消息。</summary>
    [Fact]
    public async Task 终态写入被忽略时不应投递()
    {
        var store = new InMemoryRunStore();
        store.SetStatus(1, SysAiAgentRun.StatusCancelled);
        var (engine, _, _, messages) = Build(store: store, reply: Reply("ok"));

        var outcome = await engine.ExecuteAsync(NewRun(), CancellationToken.None);

        Assert.Equal(SysAiAgentRun.DeliverySkipped, outcome.DeliveryStatus);
        Assert.Null(messages.Recipients);
        Assert.Equal(SysAiAgentRun.StatusCancelled, (await store.FindByIdAsync(1))!.Status);
    }

    /// <summary>管理端取消运行后引擎必须中止，且不得用超时/中断覆盖已落库的 Cancelled 终态、不再投递。</summary>
    [Fact]
    public async Task 运行被取消后应中止且不覆盖终态()
    {
        var store = new InMemoryRunStore();
        var (engine, _, _, messages) = Build(
            store: store,
            leaseSeconds: 1,
            handler: async ct =>
            {
                await Task.Delay(200, CancellationToken.None);
                store.SetStatus(1, SysAiAgentRun.StatusCancelled);
                await Task.Delay(Timeout.Infinite, ct);
                return Reply("ok");
            });

        var outcome = await engine.ExecuteAsync(NewRun(), CancellationToken.None);

        Assert.Equal(SysAiAgentRun.StatusCancelled, outcome.Status);
        Assert.Equal(SysAiAgentRun.DeliverySkipped, outcome.DeliveryStatus);
        Assert.Equal(SysAiAgentRun.StatusCancelled, (await store.FindByIdAsync(1))!.Status);
        Assert.Null(messages.Recipients);
    }

    private static IAiToolCatalog BuildCatalog(params string[] writableToolKeys)
    {
        var catalog = Substitute.For<IAiToolCatalog>();
        catalog.ListAsync(Arg.Any<CancellationToken>())
            .Returns(writableToolKeys.Select(key => new AiToolDescriptor(
                key, key, "测试写工具", "业务", key,
                RequiresGrant: true, Capability: AiToolCapability.WritesFiles)).ToList());
        return catalog;
    }

    private static AiChatReply Reply(string content, int inputTokens = 1, int outputTokens = 1,
        int toolCalls = 0, bool budgetExceeded = false)
        => new("s-1", content, "m1", InputTokens: inputTokens, OutputTokens: outputTokens,
            ToolCalls: toolCalls, BudgetExceeded: budgetExceeded);

    private static AiAgentRunSnapshot NewRun(
        string runKey = "42:20261216010203",
        long jobId = 42,
        long ownerUserId = OwnerUserId,
        string runIdentity = SysAiAgentRun.IdentityCreator,
        long executedUserId = OwnerUserId,
        int maxTurns = 10,
        int budgetTokens = 0,
        int attempts = 1)
        => new(1, runKey, jobId, ownerUserId, runIdentity, executedUserId, runKey, 7, null,
            SysAiAgentRun.StatusRunning, attempts, maxTurns, 0, budgetTokens, 0, null, null, null,
            null, null, null, SysAiAgentRun.DeliveryPending, new DateTime(2026, 12, 16, 1, 2, 3, DateTimeKind.Utc));

    private static (AiAgentRunEngine Engine, InMemoryRunStore Store, FakeChatClient Chat,
        RecordingMessageService Messages) Build(
        AiChatReply? reply = null,
        Func<CancellationToken, Task<AiChatReply>>? handler = null,
        Action<CancellationToken>? onChat = null,
        AiAgentRunTaskOptions? taskOptions = null,
        AiPendingAction? pendingAction = null,
        IMediator? mediator = null,
        IMessageService? messages = null,
        bool jobExists = true,
        bool agentExists = true,
        string? ownerStatus = "0",
        bool renewLeaseSucceeds = true,
        int leaseSeconds = 30,
        InMemoryRunStore? store = null,
        IAiToolCatalog? toolCatalog = null)
    {
        taskOptions ??= new AiAgentRunTaskOptions(7, "每日巡检");
        var jobParams = JsonSerializer.Serialize(taskOptions, JsonDefaults.Storage);

        var jobRepository = Substitute.For<ISysJobRepository>();
        jobRepository.GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(jobExists ? new SysJob { JobId = 42, JobName = "每日巡检", JobParams = jobParams } : null);

        var agentReader = Substitute.For<IAiAgentRuntimeReader>();
        agentReader.GetAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(agentExists ? BuildPublishedAgent() : null);

        var loginUsers = Substitute.For<ILoginUserStore>();
        loginUsers.GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var userId = call.ArgAt<long>(0);
                return new LoginAccount(userId, "owner", "任务归属人", 1, "0", "x", ownerStatus);
            });

        var loginUserBuilder = Substitute.For<ILoginUserBuilder>();
        loginUserBuilder.BuildAsync(Arg.Any<LoginAccount>(), Arg.Any<string?>(), Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var account = call.ArgAt<LoginAccount>(0);
                return new LoginUser
                {
                    UserId = account.UserId,
                    Username = "owner",
                    Nickname = "任务归属人",
                    ClientId = "mud-admin-2026",
                    DeviceType = "pc"
                };
            });

        var pendingToApply = pendingAction;
        var chat = new FakeChatClient(async (request, ct) =>
        {
            onChat?.Invoke(ct);
            if (pendingToApply is not null)
            {
                request.AutoRun!.PendingAction = pendingToApply;
                // 模拟「只有首轮实际产出了提案」：后续运行不再复现同一提案
                pendingToApply = null;
            }

            return handler is not null ? await handler(ct) : reply ?? Reply("ok");
        });

        store ??= new InMemoryRunStore { RenewLeaseSucceeds = renewLeaseSucceeds };
        toolCatalog ??= BuildCatalog(AiToolKeys.Business(AiToolCatalog.StartProcessProposalToolName));
        var options = Options.Create(new AiOptions
        {
            Automation = new AiAutomationOptions
            {
                Enabled = true,
                LeaseSeconds = leaseSeconds,
                TimeoutSecondsDefault = 10
            }
        });
        var timeProvider = new FixedTimeProvider(new DateTimeOffset(2026, 12, 16, 1, 2, 3, TimeSpan.Zero));

        var recorder = new RecordingMessageService();
        var messageService = messages ?? recorder;

        var deliverer = new AiAgentRunDeliverer(NullLogger<AiAgentRunDeliverer>.Instance,
            store, jobRepository, messageService, CreateDictService());
        var engine = new AiAgentRunEngine(
            NullLogger<AiAgentRunEngine>.Instance,
            chat,
            loginUserBuilder,
            loginUsers,
            jobRepository,
            agentReader,
            store,
            deliverer,
            mediator ?? Substitute.For<IMediator>(),
            toolCatalog,
            timeProvider,
            options);

        return (engine, store, chat, recorder);
    }

    /// <summary>投递标题文案取自字典：用终态到中文标签的最小映射替身，保持既有标题断言口径。</summary>
    private static IDictService CreateDictService()
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Pending"] = "待运行",
            ["Running"] = "运行中",
            ["Succeeded"] = "成功",
            ["Failed"] = "失败",
            ["Cancelled"] = "已取消",
            ["Interrupted"] = "已中断",
            ["NeedsAttention"] = "需人工处理"
        };
        var service = Substitute.For<IDictService>();
        service.GetDictLabelAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(),
            Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var value = call.ArgAt<string?>(1);
                return Task.FromResult<string?>(value is null ? null : labels.GetValueOrDefault(value, value));
            });
        return service;
    }

    private static AiPublishedAgent BuildPublishedAgent() => new(
        7, 70, "agent-7", "巡检助手", "负责每日巡检",
        1, "hash", new AiAgentSnapshot("single", "chat-main",
            new AiAgentPromptSnapshot("system.assistant", 1, "正文"),
            new AiAgentModelParameters(), new AiAgentKnowledgeConfig(),
            new AiAgentSkillsConfig(), new AiAgentOrchestrationConfig(), new AiAgentBasicConfig()),
        []);

    private sealed class FakeChatClient(Func<AiChatRequest, CancellationToken, Task<AiChatReply>> handler) : IAiChatClient
    {
        public AiChatRequest? LastRequest { get; private set; }

        public Task<AiChatReply> ChatAsync(AiChatRequest request, CancellationToken ct = default)
        {
            LastRequest = request;
            return handler(request, ct);
        }
    }

    private sealed class RecordingMessageService : IMessageService
    {
        public IReadOnlyList<long>? Recipients { get; private set; }
        public PushPayload? Payload { get; private set; }

        public Task SendMessageAsync(long userId, string message, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task SendMessageAsync(long userId, PushPayload payload, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task SendMessageAsync(PushPayload payload, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishMessageAsync(IReadOnlyList<long> userIds, PushPayload payload,
            CancellationToken ct = default)
        {
            Recipients = userIds;
            Payload = payload;
            return Task.CompletedTask;
        }

        public Task PublishAllAsync(PushPayload payload, CancellationToken ct = default) => Task.CompletedTask;
    }

    /// <summary>内存存储：覆盖引擎用到的全部迁移，断言终态与投递字段不互相覆盖。</summary>
    private sealed class InMemoryRunStore : IAiAgentRunStore
    {
        private readonly Dictionary<long, AiAgentRunSnapshot> _runs = new()
        {
            [1] = NewRun()
        };

        public bool RenewLeaseSucceeds { get; init; } = true;

        /// <summary>测试辅助：模拟管理端把运行行推进到指定状态（如 Cancelled）。</summary>
        public void SetStatus(long id, string status)
        {
            if (_runs.TryGetValue(id, out var run))
            {
                _runs[id] = run with { Status = status };
            }
        }

        public Task<AiAgentRunSnapshot?> FindByIdAsync(long id, CancellationToken ct = default)
            => Task.FromResult(_runs.GetValueOrDefault(id));

        public Task<AiAgentRunSnapshot?> FindByRunKeyAsync(string runKey, CancellationToken ct = default)
            => Task.FromResult(_runs.Values.FirstOrDefault(run => run.RunKey == runKey));

        public Task<AiAgentRunDetails?> GetDetailsAsync(long id, CancellationToken ct = default)
            => throw new NotSupportedException("本用例不读取详情");

        public Task<bool> TryInsertPendingAsync(AiAgentRunCreate create, CancellationToken ct = default)
        {
            _runs[create.RunKey.GetHashCode()] = NewRun(create.RunKey);
            return Task.FromResult(true);
        }

        public Task<IReadOnlyList<AiAgentRunSnapshot>> TakePendingAsync(DateTime nowUtc,
            int pickupDelaySeconds, int leaseSeconds, int limit, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiAgentRunSnapshot>>([]);

        public Task<bool> RenewLeaseAsync(long id, int attempts, DateTime nowUtc, int leaseSeconds,
            CancellationToken ct = default)
            => Task.FromResult(RenewLeaseSucceeds && _runs.TryGetValue(id, out var run) && run.Attempts == attempts);

        public Task<IReadOnlyList<AiAgentRunSnapshot>> ListExpiredLeasesAsync(DateTime nowUtc, int limit,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiAgentRunSnapshot>>([]);

        public Task<bool> ReclaimExpiredLeaseAsync(long id, bool retryOnFailure, int maxAttempts,
            DateTime nowUtc, CancellationToken ct = default)
            => Task.FromResult(false);

        public Task<bool> UpdateProgressAsync(long id, int usedTurns, int usedTokens, DateTime nowUtc,
            long? agentVersionId = null, IReadOnlyList<AiToolCallTrace>? toolCalls = null,
            CancellationToken ct = default)
        {
            if (!_runs.TryGetValue(id, out var run))
            {
                return Task.FromResult(false);
            }

            _runs[id] = run with { UsedTurns = usedTurns, UsedTokens = usedTokens, AgentVersionId = agentVersionId };
            return Task.FromResult(true);
        }

        public Task<int> PurgeExpiredTerminalAsync(DateTime cutoffUtc, int batchSize,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> SetFinishedAsync(long id, string status, string? errorCode,
            string? errorMessage, string? resultSummary, DateTime finishedAt, CancellationToken ct = default)
        {
            if (!_runs.TryGetValue(id, out var run)
                || (run.Status is SysAiAgentRun.StatusSucceeded or SysAiAgentRun.StatusFailed
                    or SysAiAgentRun.StatusNeedsAttention or SysAiAgentRun.StatusCancelled))
            {
                return Task.FromResult(false);
            }

            _runs[id] = run with
            {
                Status = status,
                ErrorCode = errorCode,
                ErrorMessage = errorMessage,
                ResultSummary = resultSummary,
                FinishedAt = finishedAt,
                LeaseExpireAt = null
            };
            return Task.FromResult(true);
        }

        public Task<bool> MarkDeliveryAsync(long id, string deliveryStatus, CancellationToken ct = default)
        {
            if (!_runs.TryGetValue(id, out var run))
            {
                return Task.FromResult(false);
            }

            _runs[id] = run with { DeliveryStatus = deliveryStatus };
            return Task.FromResult(true);
        }

        public Task<bool> CancelAsync(long id, DateTime nowUtc, CancellationToken ct = default)
        {
            if (!_runs.TryGetValue(id, out var run) || run.Status is not (SysAiAgentRun.StatusPending
                    or SysAiAgentRun.StatusRunning))
            {
                return Task.FromResult(false);
            }

            _runs[id] = run with { Status = SysAiAgentRun.StatusCancelled, FinishedAt = nowUtc };
            return Task.FromResult(true);
        }

        public Task<bool> DeleteAsync(long id, CancellationToken ct = default)
            => Task.FromResult(_runs.Remove(id));

        public Task<PageResult<AiAgentRunListItem>> ListAsync(AiAgentRunListFilter filter,
            CancellationToken ct = default)
            => Task.FromResult(PageResult.Build<AiAgentRunListItem>());

        private static AiAgentRunSnapshot NewRun(string runKey = "42:20261216010203") =>
            new(1, runKey, 42, OwnerUserId, SysAiAgentRun.IdentityCreator, OwnerUserId, runKey, 7, null,
                SysAiAgentRun.StatusRunning, 1, 10, 0, 0, 0, null, null, null,
                null, null, null, SysAiAgentRun.DeliveryPending, new DateTime(2026, 12, 16, 1, 2, 3, DateTimeKind.Utc));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utc;
    }
}
