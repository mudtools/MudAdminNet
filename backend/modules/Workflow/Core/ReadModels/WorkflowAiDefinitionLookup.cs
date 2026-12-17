using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// AI 工具复用的定义解析：按流程编码或定义 id 取「已发布且激活」的定义，并解析其发起表单绑定与字段权限。
/// 发现层（T2）与后续提案层（T6）共用同一入口，避免各自拼查询条件导致口径漂移。
/// </summary>
internal static class WorkflowAiDefinitionLookup
{
    /// <summary>解析可发起定义；不存在、未发布或未激活返回 null。</summary>
    public static async Task<FlowDefinition?> ResolveAsync(IFreeSql fsql, string? flowCode, long? definitionId,
        CancellationToken ct)
    {
        var select = fsql.Select<FlowDefinition>()
            .Where(item => item.IsPublish == WorkflowPublishStatus.Published
                           && item.ActivityStatus == WorkflowActivityStatus.Active
                           && (item.DelFlag == null || item.DelFlag != "1"));
        select = definitionId is { } id
            ? select.Where(item => item.Id == id)
            : select.Where(item => item.FlowCode == (flowCode ?? string.Empty));
        return await select.OrderByDescending(item => item.UpdateTime).FirstAsync(ct);
    }

    /// <summary>解析发起节点表单绑定与字段权限字典（键为描述符 Path）。</summary>
    public static async Task<(WorkflowFormBinding Binding, IReadOnlyDictionary<string, string> Permissions)>
        ResolveStartBindingAsync(IFreeSql fsql, long definitionId, CancellationToken ct)
    {
        var nodes = await fsql.Select<FlowNode>()
            .Where(node => node.DefinitionId == definitionId && (node.DelFlag == null || node.DelFlag != "1"))
            .OrderBy(node => node.Id)
            .ToListAsync(ct);
        var skips = await fsql.Select<FlowSkip>()
            .Where(skip => skip.DefinitionId == definitionId && (skip.DelFlag == null || skip.DelFlag != "1"))
            .OrderBy(skip => skip.Id)
            .ToListAsync(ct);
        var (binding, permissions) = WorkflowStartableFormResolver.ResolveStartForm(nodes, skips);
        return (binding, permissions);
    }
}
