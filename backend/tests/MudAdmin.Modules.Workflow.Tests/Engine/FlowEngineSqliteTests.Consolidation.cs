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
/// 结构收敛回归用例：抄送接收行（flow_cc）已读状态与参与人校验。
/// 抄送轨迹仍保留 flow_his_task(flow_status=copy)，接收人与已读只认 flow_cc。
/// </summary>
public sealed partial class FlowEngineSqliteTests
{
    private const long CcUser = 241;

    [Fact]
    public async Task 我的抄送_接收行未读且标记已读幂等()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var copyPage = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetFlowTaskCopyPageQuery, PageResult<FlowTaskVo>>>();
        var markRead = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<MarkFlowCcReadCommand, bool>>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "P5001",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id,
            SkipType = WorkflowSkipType.Pass,
            FlowCopyList = [new FlowCopyUserBo { UserId = CcUser.ToString(CultureInfo.InvariantCulture), NickName = "抄送人" }]
        }, default);

        // 接收人一行：轨迹 id 指向抄送历史，未读
        var cc = Assert.Single(await fsql.Select<FlowCc>()
            .Where(a => a.InstanceId == instanceId && a.UserId == CcUser
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
        Assert.Equal(WorkflowCcReadStatus.Unread, cc.ReadStatus);
        Assert.Null(cc.ReadAt);
        var copyHis = await fsql.Select<FlowHisTask>()
            .Where(a => a.Id == cc.HisTaskId)
            .FirstAsync();
        Assert.Equal(WorkflowTaskStatus.Copy, copyHis!.FlowStatus);
        // 接收人不再写 flow_task_user 抄送行
        Assert.False(await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == copyHis.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .AnyAsync());

        _currentUser.LoginUser = User(CcUser);
        var page = await copyPage.Handle(new GetFlowTaskCopyPageQuery(
            new PageQuery { PageNum = 1, PageSize = 10 }, new FlowTaskBo()), default);
        var row = Assert.Single(page.Rows);
        Assert.True(row.CcUnread);
        Assert.Equal(copyHis.Id, row.Id);

        // 首次标记成功，重复标记幂等返回 false
        Assert.True(await markRead.Handle(new MarkFlowCcReadCommand(row.Id), default));
        Assert.False(await markRead.Handle(new MarkFlowCcReadCommand(row.Id), default));

        page = await copyPage.Handle(new GetFlowTaskCopyPageQuery(
            new PageQuery { PageNum = 1, PageSize = 10 }, new FlowTaskBo()), default);
        Assert.False(Assert.Single(page.Rows).CcUnread);

        // 他人不能标记本人抄送行
        _currentUser.LoginUser = User(Initiator);
        Assert.False(await markRead.Handle(new MarkFlowCcReadCommand(row.Id), default));
        Assert.Equal(WorkflowCcReadStatus.Read, (await fsql.Select<FlowCc>()
            .Where(a => a.Id == cc.Id).FirstAsync())!.ReadStatus);
    }
}
