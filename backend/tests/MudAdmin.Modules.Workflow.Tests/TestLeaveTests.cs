using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>请假单领域规则（对应源 TestLeaveServiceImpl.insertByBo / updateByBo 的天数计算与状态缺省）</summary>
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
            EndDate = Start.AddDays(1)
        }), CancellationToken.None);

        Assert.Equal("LEAVE-20261118-0001", vo.ApplyCode);
        Assert.Equal(TestLeaveCodes.LeaveApplyRuleCode, Assert.Single(generator.Requests).RuleCode);
        Assert.NotNull(repository.Added);
        Assert.Equal("LEAVE-20261118-0001", repository.Added!.ApplyCode);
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
        public TestLeave? Added { get; private set; }

        public Task<TestLeave?> GetAsync(long id, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<TestLeave>> GetListAsync(string? leaveType, int? startLeaveDays,
            int? endLeaveDays, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task AddAsync(TestLeave leave, CancellationToken ct = default)
        {
            Added = leave;
            return Task.CompletedTask;
        }

        public Task<bool> UpdateAsync(TestLeave leave, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<int> UpdateStatusByBusinessIdAsync(string businessId, string status,
            CancellationToken ct = default)
            => throw new NotSupportedException();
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
