using System.Linq.Expressions;

using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 任务 VO 投影唯一实现（任务详情与待办分页共用）：
/// 任务 + 定义 + 实例三表字段一次性下推，避免两处手写投影后新增字段只改一处。
/// 抄送分页在此外再加抄送行字段（CcUserId/ReadStatus）并置空 TaskVersion，属于超集，单独维护。
/// </summary>
internal static class FlowTaskProjection
{
    public static readonly Expression<Func<FlowTask, FlowDefinition, FlowInstance, FlowTaskVo>> ToVo =
        (t, d, i) => new FlowTaskVo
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
        };
}
