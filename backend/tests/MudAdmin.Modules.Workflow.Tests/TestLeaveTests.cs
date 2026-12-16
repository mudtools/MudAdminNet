using System.Globalization;

using FreeSql;
using MudAdmin.Persistence.FreeSql.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Numbering;
using IUnitOfWork = MudAdmin.Api.Contracts.Persistence.IUnitOfWork;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Completion;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Engine;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>请假单领域规则（天数计算与状态缺省）</summary>
public class TestLeaveTests
{
    private static readonly DateTime Start = new(2026, 11, 18, 9, 0, 0, DateTimeKind.Unspecified);

    [Fact]
    public void 新增_天数应为日期差加一()
    {
        var leave = TestLeave.Create("事假", Start, Start.AddDays(2), "事假两天", null);

        Assert.Equal(3, leave.LeaveDays);
        Assert.Equal(WorkflowStatus.Draft, leave.Status);
        // 领域不再自行造号，编号由应用层取号器写入
        Assert.Equal(string.Empty, leave.ApplyCode);
    }

    [Fact]
    public void 新增_同日请假为一天()
        => Assert.Equal(1, TestLeave.CalcLeaveDays(Start, Start));

    [Fact]
    public void 新增_类型必填()
        => Assert.Throws<DomainException>(() => TestLeave.Create(" ", Start, Start.AddDays(1), null, null));

    [Fact]
    public void 新增_结束早于开始应拒绝()
        => Assert.Throws<DomainException>(() =>
            TestLeave.Create("事假", Start, Start.AddDays(-1), null, null));

    [Fact]
    public async Task 新增命令_申请编号经取号器生成()
    {
        var repository = new FakeLeaveRepository();
        var generator = new FakeCodeGenerator();
        var handler = new AddTestLeaveCommandHandler(repository, generator);

        var vo = await handler.Handle(new AddTestLeaveCommand(new TestLeaveBo
        {
            LeaveType = "事假",
            StartDate = Start,
            EndDate = Start.AddDays(1),
            Status = WorkflowStatus.Finish
        }), CancellationToken.None);

        Assert.Equal("LEAVE-20261118-0001", vo.ApplyCode);
        Assert.Equal(WorkflowStatus.Draft, vo.Status);
        Assert.Equal(TestLeaveCodes.LeaveApplyRuleCode, Assert.Single(generator.Requests).RuleCode);
        Assert.NotNull(repository.Added);
        Assert.Equal("LEAVE-20261118-0001", repository.Added!.ApplyCode);
    }

    [Fact]
    public async Task 修改_他人单据与运行中单据均拒绝且客户端不能改写状态()
    {
        var repository = new FakeLeaveRepository();
        var own = Seed(repository, 1, createBy: 7, status: WorkflowStatus.Draft);
        var waiting = Seed(repository, 2, createBy: 7, status: WorkflowStatus.Waiting);
        var other = Seed(repository, 3, createBy: 8, status: WorkflowStatus.Draft);
        var user = new FakeCurrentUser(7);

        var otherError = await Assert.ThrowsAsync<ServiceException>(() =>
            new UpdateTestLeaveCommandHandler(repository, user).Handle(
                new UpdateTestLeaveCommand(Body(3, "finish")), CancellationToken.None).AsTask());
        Assert.Equal("请假单不存在", otherError.Message);

        var statusError = await Assert.ThrowsAsync<ServiceException>(() =>
            new UpdateTestLeaveCommandHandler(repository, user).Handle(
                new UpdateTestLeaveCommand(Body(2)), CancellationToken.None).AsTask());
        Assert.Contains("不允许修改", statusError.Message, StringComparison.Ordinal);

        var updated = await new UpdateTestLeaveCommandHandler(repository, user).Handle(
            new UpdateTestLeaveCommand(Body(1, "finish")), CancellationToken.None);
        Assert.Equal(WorkflowStatus.Draft, updated.Status);
        Assert.Equal(WorkflowStatus.Draft, own.Status);
        Assert.Equal("事假", waiting.LeaveType);
        Assert.Equal("事假", other.LeaveType);
        Assert.Equal(1, repository.UpdateAttempts);
    }

    [Fact]
    public async Task 修改_管理员可修改他人草稿但仍受状态约束()
    {
        var repository = new FakeLeaveRepository();
        Seed(repository, 1, createBy: 8, status: WorkflowStatus.Draft);
        Seed(repository, 2, createBy: 8, status: WorkflowStatus.Finish);
        var admin = new FakeCurrentUser(1, true);

        var vo = await new UpdateTestLeaveCommandHandler(repository, admin).Handle(
            new UpdateTestLeaveCommand(Body(1)), CancellationToken.None);
        Assert.Equal(1, vo.Id);
        await Assert.ThrowsAsync<ServiceException>(() =>
            new UpdateTestLeaveCommandHandler(repository, admin).Handle(
                new UpdateTestLeaveCommand(Body(2)), CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task 提交_他人或运行中单据在启动流程前拒绝()
    {
        var repository = new FakeLeaveRepository();
        Seed(repository, 1, createBy: 8, status: WorkflowStatus.Draft);
        Seed(repository, 2, createBy: 7, status: WorkflowStatus.Waiting);
        var user = new FakeCurrentUser(7);

        await Assert.ThrowsAsync<ServiceException>(() =>
            new SubmitTestLeaveCommandHandler(repository, null!, new FakeCodeGenerator(), user).Handle(
                new SubmitTestLeaveCommand(Body(1)), CancellationToken.None).AsTask());
        await Assert.ThrowsAsync<ServiceException>(() =>
            new SubmitTestLeaveCommandHandler(repository, null!, new FakeCodeGenerator(), user).Handle(
                new SubmitTestLeaveCommand(Body(2)), CancellationToken.None).AsTask());
        Assert.Equal(0, repository.UpdateAttempts);
    }

    [Fact]
    public async Task 提交_新建单据强制草稿且忽略客户端状态()
    {
        var repository = new FakeLeaveRepository
        {
            // 在流程启动前让仓储抛错，避免测试依赖引擎；仍能检查进入引擎前的新建状态。
            AddFailure = new InvalidOperationException("测试在落库后停止")
        };
        var handler = new SubmitTestLeaveCommandHandler(repository, null!, new FakeCodeGenerator(),
            new FakeCurrentUser(7));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.Handle(new SubmitTestLeaveCommand(Body(null, WorkflowStatus.Finish)),
                CancellationToken.None).AsTask());

        Assert.NotNull(repository.Added);
        Assert.Equal(WorkflowStatus.Draft, repository.Added!.Status);
        Assert.Equal(WorkflowStatus.Draft, Assert.Single(repository.Leaves).Value.Status);
    }

    [Fact]
    public async Task 删除_整批预校验拒绝越权或运行中单据且不触发级联()
    {
        var repository = new FakeLeaveRepository();
        Seed(repository, 1, createBy: 7, status: WorkflowStatus.Draft);
        Seed(repository, 2, createBy: 8, status: WorkflowStatus.Draft);
        Seed(repository, 3, createBy: 7, status: WorkflowStatus.Waiting);
        var user = new FakeCurrentUser(7);
        var handler = new DeleteTestLeaveCommandHandler(repository, null!, user);

        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new DeleteTestLeaveCommand([1, 2]), CancellationToken.None).AsTask());
        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new DeleteTestLeaveCommand([1, 3]), CancellationToken.None).AsTask());
        Assert.Equal(3, repository.Leaves.Count);
        Assert.Equal(0, repository.DeleteAttempts);
    }

    [Fact]
    public async Task 删除_仅级联实际获准删除的请假单实例()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_leave_delete_{Guid.NewGuid():N}.db");
        var fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={dbPath}").Build();
        try
        {
            new WorkflowEntityMappings().Apply(fsql);
            fsql.CodeFirst.SyncStructure<TestLeave>();
            fsql.CodeFirst.SyncStructure<FlowDefinition>();
            fsql.CodeFirst.SyncStructure<FlowInstance>();
            fsql.CodeFirst.SyncStructure<FlowTask>();
            fsql.CodeFirst.SyncStructure<FlowHisTask>();
            fsql.CodeFirst.SyncStructure<FlowTaskUser>();
            fsql.CodeFirst.SyncStructure<FlowCc>();
            fsql.CodeFirst.SyncStructure<FlowEventWait>();
            fsql.CodeFirst.SyncStructure<FlowToken>();

            var repository = new TestLeaveRepository(fsql, TimeProvider.System);
            fsql.Insert(new FlowDefinition
            {
                Id = 1,
                FlowCode = TestLeaveCodes.DefaultFlowCode,
                FlowName = "请假流程",
                Version = "1",
                IsPublish = WorkflowPublishStatus.Published
            }).ExecuteAffrows();
            foreach (var id in new long[] { 1, 2 })
            {
                var leave = Seed(repository, id, id == 1 ? 7 : 8, WorkflowStatus.Draft);
                await repository.AddAsync(leave);
                fsql.Insert(new FlowInstance
                {
                    Id = id,
                    DefinitionId = 1,
                    BusinessId = TestLeaveCodes.BusinessIdOf(id),
                    NodeType = WorkflowNodeType.Between,
                    NodeCode = "apply",
                    FlowStatus = WorkflowStatus.Waiting,
                    ActivityStatus = WorkflowActivityStatus.Active,
                    CreateBy = leave.CreateBy
                }).ExecuteAffrows();
            }

            fsql.Insert(new FlowDefinition
            {
                Id = 2,
                FlowCode = "other_business",
                FlowName = "其它业务流程",
                Version = "1",
                IsPublish = WorkflowPublishStatus.Published
            }).ExecuteAffrows();
            fsql.Insert(new FlowInstance
            {
                Id = 99,
                DefinitionId = 2,
                BusinessId = TestLeaveCodes.BusinessIdOf(1),
                NodeType = WorkflowNodeType.Between,
                NodeCode = "apply",
                FlowStatus = WorkflowStatus.Finish,
                ActivityStatus = WorkflowActivityStatus.Active,
                CreateBy = 7
            }).ExecuteAffrows();

            var user = new FakeCurrentUser(7);
            var runtime = new FlowEngineRepository(fsql, TimeProvider.System);
            var engine = CreateEngine(fsql, user);
            var handler = new DeleteTestLeaveCommandHandler(repository, engine, user);

            Assert.True(await handler.Handle(new DeleteTestLeaveCommand([1]), CancellationToken.None));
            Assert.Null(await repository.GetAsync(1));
            Assert.NotNull(await repository.GetAsync(2));
            Assert.Null(await runtime.GetInstanceAsync(1));
            Assert.NotNull(await runtime.GetInstanceAsync(2));
            Assert.NotNull(await runtime.GetInstanceAsync(99));
        }
        finally
        {
            fsql.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(dbPath);
        }
    }

    /// <summary>
    /// 装配一个只用于"删除示例单据"链路的最小引擎：只接真实仓储与当前用户，其余协作者留空。
    /// 构造依赖全部集中在这里，后续增删协作者只改本方法，不必逐处改用例。
    /// </summary>
    private static WorkflowEngine CreateEngine(IFreeSql fsql, FakeCurrentUser user)
    {
        var timeProvider = TimeProvider.System;
        var displayOptions = Options.Create(new DisplayOptions());
        var runtime = new FlowEngineRepository(fsql, timeProvider);
        var definitions = new FlowDefinitionRepository(fsql, timeProvider, Substitute.For<ITransactionState>());
        var taskWriter = new WorkflowTaskWriter(runtime, timeProvider, user);
        var notifier = new WorkflowNotifier(runtime, [], null!, user, timeProvider);
        var planner = new WorkflowNextTaskPlanner(runtime, taskWriter, null!, null!, null!, null!, user,
            timeProvider, displayOptions, NullLogger<WorkflowNextTaskPlanner>.Instance);
        var assignments = new WorkflowTaskAssignmentService(definitions, runtime, taskWriter, user, null!,
            timeProvider, NullLogger<WorkflowTaskAssignmentService>.Instance);
        var advancements = new WorkflowAdvancementService(runtime, taskWriter, planner, notifier, null!, null!,
            null!, null!);
        return new WorkflowEngine(
            assignments,
            new WorkflowInterventionService(definitions, runtime, taskWriter, planner, notifier, null!, null!, user,
                timeProvider, NullLogger<WorkflowInterventionService>.Instance),
            new WorkflowEventWaitService(definitions, runtime, taskWriter, null!, null!, notifier, null!,
                timeProvider, displayOptions, NullLogger<WorkflowEventWaitService>.Instance),
            new WorkflowInstanceLifecycleService(definitions, runtime, taskWriter, assignments, notifier, null!, null!,
                user, timeProvider, NullLogger<WorkflowInstanceLifecycleService>.Instance),
            new WorkflowTaskCompletionService(definitions, runtime,
                new WorkflowTaskVotingService(definitions, runtime, taskWriter, null!, notifier, timeProvider),
                new WorkflowCompletionChain([]), new WorkflowCompletionOutcomeWriter(runtime, taskWriter, advancements,
                    planner, notifier, null!, null!, null!), timeProvider),
            new WorkflowTakeBackService(definitions, runtime, taskWriter, planner, null!, notifier, user),
            new WorkflowInstanceStarter(
                new WorkflowStartContextLoader(definitions, new WorkflowDefinitionStartGuard(definitions), runtime,
                    Substitute.For<IWorkflowStartAuthorizer>(), user),
                new WorkflowStartInstanceWriter(runtime, taskWriter, planner, null!, advancements, notifier),
                new WorkflowAutoStartService(runtime, definitions, new WorkflowDefinitionStartGuard(definitions),
                    null!, null!, null!, user, timeProvider),
                Substitute.For<IUnitOfWork>()));
    }

    [Fact]
    public void 修改_起止日变化应重算天数()
    {
        var leave = TestLeave.Create("事假", Start, Start.AddDays(1), null, null);

        leave.UpdateDetails("年假", Start, Start.AddDays(4), "年假五天", null);

        Assert.Equal(5, leave.LeaveDays);
        Assert.Equal("年假", leave.LeaveType);
        Assert.Equal(WorkflowStatus.Draft, leave.Status);
    }

    [Fact]
    public void 修改_传入状态应覆盖()
    {
        var leave = TestLeave.Create("事假", Start, Start.AddDays(1), null, null);

        leave.UpdateDetails("事假", Start, Start.AddDays(1), null, "back");

        Assert.Equal("back", leave.Status);
    }

    private sealed class FakeLeaveRepository : ITestLeaveRepository
    {
        public Dictionary<long, TestLeave> Leaves { get; } = [];
        public TestLeave? Added { get; private set; }
        public int UpdateAttempts { get; private set; }
        public int DeleteAttempts { get; private set; }
        public Exception? AddFailure { get; init; }

        public Task<TestLeave?> GetAsync(long id, CancellationToken ct = default)
            => Task.FromResult(Leaves.TryGetValue(id, out var leave) ? Clone(leave) : null);

        public Task AddAsync(TestLeave leave, CancellationToken ct = default)
        {
            if (leave.Id == 0)
            {
                leave.Id = Leaves.Count == 0 ? 1 : Leaves.Keys.Max() + 1;
            }
            Leaves[leave.Id] = Clone(leave);
            Added = leave;
            if (AddFailure is not null)
            {
                throw AddFailure;
            }
            return Task.CompletedTask;
        }

        public Task<bool> UpdateIfWritableAsync(TestLeave leave, IReadOnlyCollection<string> allowedStatuses,
            long? createBy, CancellationToken ct = default)
        {
            UpdateAttempts++;
            if (!Leaves.TryGetValue(leave.Id, out var stored)
                || !allowedStatuses.Contains(stored.Status)
                || (createBy is { } ownerId && stored.CreateBy != ownerId))
            {
                return Task.FromResult(false);
            }
            Leaves[leave.Id] = Clone(leave);
            return Task.FromResult(true);
        }

        public Task<bool> DeleteIfWritableAsync(long id, IReadOnlyCollection<string> allowedStatuses,
            long? createBy, CancellationToken ct = default)
        {
            DeleteAttempts++;
            if (!Leaves.TryGetValue(id, out var stored)
                || !allowedStatuses.Contains(stored.Status)
                || (createBy is { } ownerId && stored.CreateBy != ownerId))
            {
                return Task.FromResult(false);
            }
            return Task.FromResult(Leaves.Remove(id));
        }

        public Task<int> UpdateStatusByBusinessIdAsync(string businessId, string status,
            CancellationToken ct = default)
        {
            if (TestLeaveCodes.TryParseBusinessId(businessId, out var id)
                && Leaves.TryGetValue(id, out var leave))
            {
                leave.Status = status;
                return Task.FromResult(1);
            }
            return Task.FromResult(0);
        }

        private static TestLeave Clone(TestLeave leave)
        {
            var copy = TestLeave.Create(leave.LeaveType, leave.StartDate, leave.EndDate, leave.Remark, leave.Status);
            copy.Id = leave.Id;
            copy.ApplyCode = leave.ApplyCode;
            copy.CreateBy = leave.CreateBy;
            copy.CreateTime = leave.CreateTime;
            copy.UpdateTime = leave.UpdateTime;
            return copy;
        }
    }

    private static TestLeaveBo Body(long? id, string? status = null) => new()
    {
        Id = id,
        LeaveType = "年假",
        StartDate = Start,
        EndDate = Start.AddDays(1),
        Status = status
    };

    private static TestLeave Seed(FakeLeaveRepository repository, long id, long createBy, string status)
    {
        var leave = TestLeave.Create("事假", Start, Start.AddDays(1), null, status);
        leave.Id = id;
        leave.CreateBy = createBy;
        repository.Leaves[id] = leave;
        return leave;
    }

    private static TestLeave Seed(TestLeaveRepository repository, long id, long createBy, string status)
    {
        var leave = TestLeave.Create("事假", Start, Start.AddDays(1), null, status);
        leave.Id = id;
        leave.CreateBy = createBy;
        return leave;
    }

    private sealed class FakeCurrentUser(long userId, bool isAdmin = false) : ICurrentUser
    {
        public LoginUser LoginUser { get; } = new()
        {
            UserId = userId,
            RolePermission = isAdmin
                ? new HashSet<string> { SystemConstants.SuperAdminRoleKey }
                : new HashSet<string>()
        };
    }

    private sealed class FakeCodeGenerator : IBillCodeGenerator
    {
        public List<BillCodeRequest> Requests { get; } = [];

        public Task<BillCodeResult> NextAsync(BillCodeRequest request, CancellationToken ct = default)
        {
            Requests.Add(request);
            var serial = Requests.Count;
            return Task.FromResult(new BillCodeResult($"LEAVE-20261118-{serial:0000}", request.RuleCode,
                "20261118", serial, DateTimeOffset.UnixEpoch));
        }

        public Task<BillCodePreview> PreviewAsync(string ruleCode,
            IReadOnlyDictionary<string, string?>? variables = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task EnsureUsableAsync(string ruleCode, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
