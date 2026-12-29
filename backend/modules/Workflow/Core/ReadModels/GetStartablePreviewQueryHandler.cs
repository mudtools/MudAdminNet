using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 发起前流程预览 Handler：复用设计器的 <c>parseDefinition + FlowPreviewList</c>，只读且脱敏。
/// 返回前清空监听器、扩展、表单绑定与审计字段，避免把设计与内部配置细节暴露给发起人；
/// 不创建实例、待办或事件。
/// </summary>
public sealed class GetStartablePreviewQueryHandler(
    IFreeSql fsql,
    IWorkflowStartAuthorizer startAuthorizer)
    : IQueryHandler<GetStartableFlowPreviewQuery, DefJson>
{
    public async ValueTask<DefJson> Handle(GetStartableFlowPreviewQuery query, CancellationToken cancellationToken)
    {
        var definition = await fsql.Select<FlowDefinition>()
                             .Where(item => item.Id == query.DefinitionId
                                            && item.IsPublish == WorkflowPublishStatus.Published
                                            && item.ActivityStatus == WorkflowActivityStatus.Active
                                            && (item.DelFlag == null || item.DelFlag != "1"))
                             .FirstAsync(cancellationToken)
                         ?? throw new DomainException("流程不存在或当前不可发起");
        await startAuthorizer.EnsureCanStartAsync(definition.Id, cancellationToken);

        var nodes = await fsql.Select<FlowNode>()
            .Where(item => item.DefinitionId == definition.Id
                           && (item.DelFlag == null || item.DelFlag != "1"))
            .OrderBy(item => item.Id)
            .ToListAsync(cancellationToken);
        var skips = await fsql.Select<FlowSkip>()
            .Where(item => item.DefinitionId == definition.Id
                           && (item.DelFlag == null || item.DelFlag != "1"))
            .OrderBy(item => item.Id)
            .ToListAsync(cancellationToken);

        var defJson = FlowDefinitionJson.FromEntities(definition, nodes, skips);
        return Sanitize(defJson);
    }

    private static DefJson Sanitize(DefJson defJson)
    {
        defJson.Ext = null;
        defJson.ListenerType = null;
        defJson.ListenerPath = null;
        defJson.FormBinding = null;
        defJson.FormDesign = null;
        defJson.CategoryList = null;
        defJson.FormPathList = null;
        defJson.CreateBy = null;
        defJson.UpdateBy = null;
        defJson.CanEdit = false;
        foreach (var node in defJson.NodeList)
        {
            node.Ext = null;
            node.ListenerType = null;
            node.ListenerPath = null;
            node.FormBinding = null;
            node.CreateBy = null;
            node.UpdateBy = null;
            foreach (var skip in node.SkipList)
            {
                // 跳转条件是分支表达式，属于设计细节，预览不下发
                skip.SkipCondition = null;
                skip.CreateBy = null;
                skip.UpdateBy = null;
            }
        }
        return defJson;
    }
}
