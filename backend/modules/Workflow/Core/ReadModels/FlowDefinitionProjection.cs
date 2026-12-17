using System.Globalization;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 流程定义读侧公共构件：分类筛选展开（源 selectCategoryIdsByParentId：自身 + find_in_set 后代）、
/// 已发布/未发布状态过滤（源 queryList / unPublishList）。
/// </summary>
internal static partial class FlowDefinitionProjection
{
    public static FlowDefinitionVo Map(FlowDefinition definition, WorkflowFormBinding defaultBinding = default) => new()
    {
        Id = definition.Id,
        CreateTime = definition.CreateTime,
        UpdateTime = definition.UpdateTime,
        DelFlag = definition.DelFlag,
        FlowCode = definition.FlowCode,
        FlowName = definition.FlowName,
        Category = definition.Category,
        Version = definition.Version,
        IsPublish = definition.IsPublish,
        DesignRevision = definition.DesignRevision,
        FormBinding = defaultBinding,
        FormCustom = defaultBinding.FormCustomText,
        FormPath = defaultBinding.FormPathText,
        ActivityStatus = definition.ActivityStatus,
        ListenerType = definition.ListenerType,
        ListenerPath = definition.ListenerPath,
        Ext = definition.Ext
    };

    /// <summary>
    /// 批量回填定义级默认绑定（开始节点之后申请人节点上的 form_binding）。
    /// 定义表不再存表单列，定义级绑定只是开始节点绑定的视图投影。
    /// 结构不完整的定义降级为未绑定，但必须留痕（<see cref="Log.LogBindingFallback"/> + 遥测计数），
    /// 否则前端表现为"表单绑定凭空消失"且无任何排障线索。
    /// </summary>
    public static async Task<Dictionary<long, WorkflowFormBinding>> LoadDefaultBindingsAsync(IFreeSql fsql,
        IReadOnlyCollection<long> definitionIds, ILogger logger, CancellationToken ct)
    {
        var ids = definitionIds.Distinct().ToArray();
        var result = new Dictionary<long, WorkflowFormBinding>();
        if (ids.Length == 0)
        {
            return result;
        }

        var nodes = await fsql.Select<FlowNode>()
            .Where(a => ids.Contains(a.DefinitionId) && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(ct);
        var skips = await fsql.Select<FlowSkip>()
            .Where(a => ids.Contains(a.DefinitionId) && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

        foreach (var group in nodes.GroupBy(node => node.DefinitionId))
        {
            var definitionSkips = skips.Where(skip => skip.DefinitionId == group.Key).ToList();
            if (!WorkflowFormBinding.TryResolveForStart(group.ToList(), definitionSkips, out var binding,
                    out var reason))
            {
                Log.LogBindingFallback(logger, group.Key, reason);
                WorkflowTelemetry.RecordBindingFallback();
            }
            result[group.Key] = binding;
        }
        return result;
    }

    /// <summary>分类及其全部后代分类 id（字符串形式，用于 flow_definition.category 过滤）</summary>
    public static async Task<IReadOnlyList<string>> ExpandCategoryIdsAsync(IFreeSql fsql, long categoryId,
        CancellationToken ct)
    {
        var token = categoryId.ToString(CultureInfo.CurrentCulture);
        var rows = await fsql.Select<FlowCategory>()
            .Where(a => a.CategoryId == categoryId || a.Ancestors!.Contains(token))
            .ToListAsync(a => new { a.CategoryId, a.Ancestors }, ct);

        var ids = new List<long> { categoryId };
        foreach (var row in rows)
        {
            if (row.CategoryId != categoryId && FlowCategory.ParseAncestors(row.Ancestors).Contains(categoryId))
            {
                ids.Add(row.CategoryId);
            }
        }
        return ids.Distinct().Select(id => id.ToString(CultureInfo.CurrentCulture)).ToList();
    }

    public static ISelect<FlowDefinition> Alive(IFreeSql fsql)
        => fsql.Select<FlowDefinition>().Where(a => a.DelFlag == null || a.DelFlag != "1");

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "流程定义结构不完整，表单绑定降级为未绑定：definitionId={DefinitionId} reason={Reason}")]
        public static partial void LogBindingFallback(ILogger logger, long definitionId, string? reason);
    }
}
