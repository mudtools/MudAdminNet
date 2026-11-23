using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// SpEL 内置 Bean：<c>spelRuleComponent</c>（对应源 MudAdmin <c>SpelRuleComponent</c>）。
/// 设计器中办理人/条件可写 <c>#{@spelRuleComponent.selectDeptLeaderById(#initiatorDeptId)}</c>
/// 让流程落到"发起人所在部门负责人"；方法签名与源端一致（入参部门 id，返回用户 id）。
/// 业务系统可仿照本类注册自己的 <see cref="IWorkflowSpelBean"/>（Bean 名对齐定义里的 @名称）。
/// </summary>
public sealed class SpelRuleComponentBean(ISystemDirectory directory) : IWorkflowSpelBean
{
    /// <summary>表达式中的 Bean 名（源端 Spring bean 名）</summary>
    public string Name => "spelRuleComponent";

    /// <summary>通过发起人部门 id 获取部门负责人（源 <c>SpelRuleComponent.selectDeptLeaderById</c>）</summary>
    public long SelectDeptLeaderById(long initiatorDeptId)
    {
        var leaderId = directory.GetDeptLeaderId(initiatorDeptId);
        if (leaderId is null or <= 0)
        {
            // 与源端文案一致，直接透出给发起人/审批人
            throw new ServiceException("当前部门未设置负责人，请联系管理员操作。");
        }
        return leaderId.Value;
    }
}
