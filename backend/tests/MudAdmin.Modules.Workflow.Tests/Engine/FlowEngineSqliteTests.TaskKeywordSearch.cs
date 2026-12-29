using FreeSql;
using Microsoft.Extensions.DependencyInjection;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Domain;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 任务分页关键字检索回归：待办 / 已办 / 抄送三处的 Keyword 口径一致
/// （流程名称、流程编码、业务编码、业务标题、当前节点名称），
/// 对应业务端「我的任务」搜索栏首行的「关键词」查询。
/// </summary>
public sealed partial class FlowEngineSqliteTests
{
    private const string KeywordBusinessId = "KW-SEARCH-001";

    [Fact]
    public async Task 任务分页关键字应命中业务编码_待办已办抄送口径一致()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var waitPage = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetFlowTaskWaitPageQuery, PageResult<FlowTaskVo>>>();
        var finishPage = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetFlowTaskFinishPageQuery, PageResult<FlowHisTaskVo>>>();
        var copyPage = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetFlowTaskCopyPageQuery, PageResult<FlowTaskVo>>>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = KeywordBusinessId,
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id,
            SkipType = WorkflowSkipType.Pass,
            Message = "提交",
            FlowCopyList = [new FlowCopyUserBo { UserId = CcUser.ToString(CultureInfo.InvariantCulture), NickName = "抄送人" }]
        }, default);

        // 待办：主管按业务编码关键字命中，不相关关键字不应带出该实例
        _currentUser.LoginUser = User(ShortApprover);
        var hitWait = await waitPage.Handle(new GetFlowTaskWaitPageQuery(
            new PageQuery { PageNum = 1, PageSize = 20 }, new FlowTaskBo { Keyword = KeywordBusinessId }, false), default);
        Assert.Contains(hitWait.Rows, row => row.InstanceId == instanceId);

        var missWait = await waitPage.Handle(new GetFlowTaskWaitPageQuery(
            new PageQuery { PageNum = 1, PageSize = 20 }, new FlowTaskBo { Keyword = "KW-查无此单" }, false), default);
        Assert.DoesNotContain(missWait.Rows, row => row.InstanceId == instanceId);

        // 完成主管节点，实例结束，产生已办记录
        var shortTask = await SingleTaskAsync(fsql, instanceId, "short");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = shortTask.Id, SkipType = WorkflowSkipType.Pass, Message = "同意"
        }, default);

        // 已办：同一关键字命中
        var hitFinish = await finishPage.Handle(new GetFlowTaskFinishPageQuery(
            new PageQuery { PageNum = 1, PageSize = 20 }, new FlowTaskBo { Keyword = KeywordBusinessId }, false), default);
        Assert.Contains(hitFinish.Rows, row => row.InstanceId == instanceId);

        var missFinish = await finishPage.Handle(new GetFlowTaskFinishPageQuery(
            new PageQuery { PageNum = 1, PageSize = 20 }, new FlowTaskBo { Keyword = "KW-查无此单" }, false), default);
        Assert.DoesNotContain(missFinish.Rows, row => row.InstanceId == instanceId);

        // 抄送：抄送人用同一关键字命中
        _currentUser.LoginUser = User(CcUser);
        var hitCopy = await copyPage.Handle(new GetFlowTaskCopyPageQuery(
            new PageQuery { PageNum = 1, PageSize = 20 }, new FlowTaskBo { Keyword = KeywordBusinessId }), default);
        Assert.Contains(hitCopy.Rows, row => row.InstanceId == instanceId);

        var missCopy = await copyPage.Handle(new GetFlowTaskCopyPageQuery(
            new PageQuery { PageNum = 1, PageSize = 20 }, new FlowTaskBo { Keyword = "KW-查无此单" }), default);
        Assert.DoesNotContain(missCopy.Rows, row => row.InstanceId == instanceId);
    }
}
