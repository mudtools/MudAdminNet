using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Utils;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 节点扩展属性 Handler（源 FlwNodeExtServiceImpl.getNodeExt）：
/// 基础设置页签（自定义参数，文本域）+ 权限页签（按钮权限多选，默认勾选 copy/back/termination/file）。
/// </summary>
public sealed class GetNodeExtQueryHandler : IQueryHandler<GetNodeExtQuery, IReadOnlyList<NodeExtVo>>
{
    /// <summary>
    /// 权限页签的按钮清单（值 → 文案）。默认勾选项由 <see cref="WorkflowConstants.DefaultButtonPermissions"/> 决定，
    /// 保证「设计器默认值」与「运行期读模型兜底」同源，不再两处各写一份。
    /// </summary>
    private static readonly (string Value, string Label)[] ButtonPermissions =
    [
        ("pop", "是否弹窗选人"),
        ("trust", "是否能委托"),
        ("transfer", "是否能转办"),
        ("copy", "是否能抄送"),
        ("back", "是否显示退回"),
        ("addSign", "是否能加签"),
        ("subSign", "是否能减签"),
        ("termination", "是否能终止"),
        ("file", "是否能上传附件")
    ];

    public ValueTask<IReadOnlyList<NodeExtVo>> Handle(GetNodeExtQuery query, CancellationToken cancellationToken)
        => new(new List<NodeExtVo>
        {
            new()
            {
                Code = "wf_basic_tab",
                Name = "基础设置",
                Type = 1,
                Childs =
                [
                    new ChildNodeVo
                    {
                        Code = "VariablesEnum",
                        Label = "自定义参数",
                        Type = 2,
                        Must = false,
                        Multiple = false,
                        Desc = "节点执行时可设置自定义参数，多个参数以逗号分隔，如：key1=value1,key2=value2",
                        Dict = []
                    },
                    new ChildNodeVo
                    {
                        Code = "ApproverFallback",
                        Label = "无人可审时",
                        Type = 3,
                        Must = false,
                        Multiple = false,
                        Desc = "办理人解析为空时的兜底：候选池由用户认领、挂起等待管理员改派、指定人员直接派给所选人",
                        Dict =
                        [
                            new DictItemVo("不兜底", string.Empty, false),
                            new DictItemVo("候选池（用户认领）", "candidate", false),
                            new DictItemVo("挂起（等待改派）", "suspend", false),
                            new DictItemVo("指定人员", "__static", false)
                        ]
                    },
                    new ChildNodeVo
                    {
                        Code = WorkflowConstants.ExtAllowSelfApprove,
                        Label = "发起人自审",
                        Type = 3,
                        Must = false,
                        Multiple = false,
                        Desc = "直属上级/部门负责人/逐级审批默认剔除发起人本人；需要发起人审批自己时改为「允许」",
                        Dict =
                        [
                            new DictItemVo("不允许", string.Empty, true),
                            new DictItemVo("允许", "true", false)
                        ]
                    }
                ]
            },
            new()
            {
                Code = "wf_button_tab",
                Name = "权限",
                Type = 2,
                Childs =
                [
                    new ChildNodeVo
                    {
                        Code = WorkflowConstants.ExtButtonPermission,
                        Label = "权限按钮",
                        Type = 4,
                        Must = false,
                        Multiple = true,
                        Desc = "控制该节点的按钮权限；未配置时按默认集（抄送/退回/终止/附件）生效",
                        Dict = ButtonPermissions
                            .Select(item => new DictItemVo(item.Label, item.Value,
                                WorkflowConstants.DefaultButtonPermissions.Contains(item.Value)))
                            .ToList()
                    }
                ]
            }
        });
}
