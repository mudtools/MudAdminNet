using System.Globalization;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 任务详情 Handler（源 <c>FlwTaskServiceImpl.selectById</c>）：任务 + 定义 + 实例 + 业务扩展，
/// 并补充按钮权限、节点自定义参数、抄送人、申请人节点标记与读权限校验。
/// </summary>
public sealed class GetFlowTaskQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetFlowTaskQuery, FlowTaskVo?>
{
    public async ValueTask<FlowTaskVo?> Handle(GetFlowTaskQuery query, CancellationToken cancellationToken)
    {
        await WorkflowParticipantGuard.LoadVisibleTaskAsync(fsql, currentUser, dataScope, query.TaskId,
            cancellationToken);
        var vo = await LoadAsync(query.TaskId, cancellationToken);
        if (vo is null)
        {
            return null;
        }

        var node = await fsql.Select<FlowNode>()
            .Where(a => a.DefinitionId == vo.DefinitionId
                        && a.NodeCode == vo.NodeCode
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync(cancellationToken);
        var ext = WorkflowNodeEventConfig.ReadExt(node?.Ext);
        vo.NodeKind = WorkflowNodeKindConfig.Parse(node?.Ext).Kind;
        // 节点未配置按钮权限（ext 无该键或值为空）时回退设计器默认集：
        // MIMIC 新建节点不会写 ext，若不兜底审批页只剩「通过」，与设计期预期不一致。
        var configured = SplitList(ext.GetValueOrDefault(WorkflowConstants.ExtButtonPermission));
        vo.ButtonList = configured.Length > 0 ? configured : WorkflowConstants.DefaultButtonPermissions;
        vo.VarList = ParseKeyValues(ext.GetValueOrDefault("VariablesEnum"));
        vo.CopyList = [];

        var nodes = await fsql.Select<FlowNode>()
            .Where(a => a.DefinitionId == vo.DefinitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);
        var skips = await fsql.Select<FlowSkip>()
            .Where(a => a.DefinitionId == vo.DefinitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);
        vo.ApplyNode = string.Equals(WorkflowPath.ResolveApplyNode(nodes, skips).NodeCode, vo.NodeCode,
            StringComparison.Ordinal);
        return vo;
    }

    private async Task<FlowTaskVo?> LoadAsync(long taskId, CancellationToken ct)
    {
        var vo = await fsql.Select<FlowTask, FlowDefinition, FlowInstance>()
            .LeftJoin((t, d, i) => d.Id == t.DefinitionId)
            .LeftJoin((t, d, i) => i.Id == t.InstanceId)
            .Where((t, d, i) => t.Id == taskId && (t.DelFlag == null || t.DelFlag != "1"))
            .FirstAsync((t, d, i) => new FlowTaskVo
            {
                Id = t.Id,
                CreateTime = t.CreateTime,
                UpdateTime = t.UpdateTime,
                DefinitionId = t.DefinitionId,
                InstanceId = t.InstanceId,
                FlowName = d.FlowName,
                BusinessId = i.BusinessId,
                NodeCode = t.NodeCode,
                NodeName = t.NodeName,
                NodeType = t.NodeType,
                FormBindingSnapshot = t.FormBinding,
                FlowCode = d.FlowCode,
                Version = d.Version,
                TaskVersion = t.Version,
                FlowStatus = i.FlowStatus,
                Category = d.Category,
                CreateBy = i.CreateBy,
                BusinessCode = i.BusinessCode,
                BusinessTitle = i.BusinessTitle
            }, ct);
        if (vo is not null)
        {
            (vo.FormCustom, vo.FormPath) = FormBindingView.Of(vo.FormBindingSnapshot);
        }
        return vo;
    }

    /// <summary>逗号分隔的多值配置（ButtonPermissionEnum）</summary>
    private static string[] SplitList(string? text)
        => string.IsNullOrWhiteSpace(text)
            ? []
            : text.Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>key=value 形式的节点自定义参数（VariablesEnum）</summary>
    private static Dictionary<string, string> ParseKeyValues(string? text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        foreach (var pair in text.Split([',', '，'], StringSplitOptions.RemoveEmptyEntries
                                                         | StringSplitOptions.TrimEntries))
        {
            var index = pair.IndexOf('=');
            if (index <= 0)
            {
                continue;
            }
            result[pair[..index].Trim()] = pair[(index + 1)..].Trim();
        }
        return result;
    }
}
