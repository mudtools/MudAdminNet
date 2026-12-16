using Microsoft.Extensions.AI;

using MudAdmin.Ai.Workflow;

namespace MudAdmin.Ai.Tools;

/// <summary>
/// 工作流工具来源：T1-T5 只读发现/查询 + T6 发起提案 + T7 审批提案。
/// 提案工具仅在提案存储可用且当前用户具备对应权限时登记；不进入 MCP 暴露面。
/// </summary>
internal sealed class WorkflowToolSource(IEnumerable<WorkflowAiToolService> workflowToolServices) : IAiToolSource
{
    public string Key => "workflow";

    public Task<IReadOnlyList<AiToolFunction>> GetFunctionsAsync(AiToolSourceContext context,
        CancellationToken ct)
    {
        var service = workflowToolServices.FirstOrDefault();
        if (service is not { Available: true })
        {
            return Task.FromResult<IReadOnlyList<AiToolFunction>>([]);
        }

        var items = new List<AiToolFunction>
        {
            new(AiToolDescriptors.Business(AiToolCatalog.DiscoverStartableProcessesToolName,
                "查询当前用户可发起的流程（已发布、已激活、在发起范围内），返回流程编码、名称、是否需填表单与字段数；"
                + "用于回答“我能发起什么/帮我找 XX 流程”。"),
                AIFunctionFactory.Create((Func<string?, int, CancellationToken, Task<string>>)
                    service.DiscoverStartableProcessesJsonAsync, AiToolCatalog.DiscoverStartableProcessesToolName,
                    "查询当前用户可发起的流程（已发布、已激活、在发起范围内），返回流程编码、名称、是否需填表单与字段数；"
                    + "用于回答“我能发起什么/帮我找 XX 流程”。")),
            new(AiToolDescriptors.Business(AiToolCatalog.GetProcessFormFieldsToolName,
                "获取某流程发起表单的字段结构（名称/标题/类型/必填/选项/只读），供生成填充值使用；"
                + "隐藏字段不会返回。发起类问题先查可发起流程，再取字段结构。"),
                AIFunctionFactory.Create((Func<string?, long?, CancellationToken, Task<string>>)
                    service.GetProcessFormFieldsJsonAsync, AiToolCatalog.GetProcessFormFieldsToolName,
                    "获取某流程发起表单的字段结构（名称/标题/类型/必填/选项/只读），供生成填充值使用；"
                    + "隐藏字段不会返回。发起类问题先查可发起流程，再取字段结构。")),
            new(AiToolDescriptors.Business(AiToolCatalog.QueryPendingTasksToolName,
                "分页查询当前用户待办（流程名、节点、发起人、业务单号、到达时间）；"
                + "待办类问题优先用本工具，需要正文或审批历史时再调 query_task_detail。"),
                AIFunctionFactory.Create((Func<string?, int, int, CancellationToken, Task<string>>)
                    service.QueryPendingTasksJsonAsync, AiToolCatalog.QueryPendingTasksToolName,
                    "分页查询当前用户待办（流程名、节点、发起人、业务单号、到达时间）；"
                    + "待办类问题优先用本工具，需要正文或审批历史时再调 query_task_detail。")),
            new(AiToolDescriptors.Business(AiToolCatalog.QueryTaskDetailToolName,
                "查询单个待办的完整上下文：表单快照、审批历史、候选下一节点；"
                + "taskId 必须是当前用户待办，businessId 命中多条时返回候选让用户选择；"
                + "任何审批动作前必须先调用本工具，其 nextNodes 是退回目标的唯一合法来源。"),
                AIFunctionFactory.Create((Func<long?, string?, CancellationToken, Task<string>>)
                    service.QueryTaskDetailJsonAsync, AiToolCatalog.QueryTaskDetailToolName,
                    "查询单个待办的完整上下文：表单快照、审批历史、候选下一节点；"
                    + "taskId 必须是当前用户待办，businessId 命中多条时返回候选让用户选择；"
                    + "任何审批动作前必须先调用本工具，其 nextNodes 是退回目标的唯一合法来源。")),
            new(AiToolDescriptors.Business(AiToolCatalog.QueryProcessProgressToolName,
                "按业务单号查流程实例进度轨迹：当前节点、状态、各节点办理人与耗时；越权或不存在返回空。"),
                AIFunctionFactory.Create((Func<string, CancellationToken, Task<string>>)
                    service.QueryProcessProgressJsonAsync, AiToolCatalog.QueryProcessProgressToolName,
                    "按业务单号查流程实例进度轨迹：当前节点、状态、各节点办理人与耗时；越权或不存在返回空。")),
        };

        if (service.CanPropose)
        {
            const string startDescription =
                "生成「发起流程」提案：校验流程可发起、必填字段与取值合法性后暂存待确认数据，返回 proposalId 与摘要，"
                + "不会立即创建流程实例，必须由用户在界面上确认后才会发起。"
                + "仅接受模型从用户本轮原话提取的变量值，每个变量必须给出 sourceQuote 原话片段；"
                + "variables 为 JSON 对象（如 {\"amount\":100}），variableSources 为 [{\"field\":\"字段名\",\"quote\":\"原话\"}]；"
                + "相对日期（今天/明天/N 天后）会换算为绝对日期。复杂控件请提示用户前往页面填写。";
            items.Add(new AiToolFunction(
                AiToolDescriptors.Business(AiToolCatalog.StartProcessProposalToolName, startDescription,
                    writesData: true),
                AIFunctionFactory.Create(
                    (Func<string?, string?, string?, string?, string?, CancellationToken, Task<string>>)
                        (async (flowCode, variablesJson, variableSourcesJson, businessCode, businessTitle, callCt) =>
                            context.TurnScope is null
                                ? string.Empty
                                : await service.StartProcessProposalJsonAsync(flowCode, variablesJson,
                                    variableSourcesJson, businessCode, businessTitle, context.TurnScope, callCt)),
                    AiToolCatalog.StartProcessProposalToolName, startDescription)));
        }

        if (service.CanCompleteProposal)
        {
            const string completeDescription =
                "生成「通过/退回」待办提案：校验任务归属、动作与目标节点后暂存待确认数据，返回 proposalId 与摘要，"
                + "不会立即办理，必须由用户在界面上确认后才会提交。"
                + "action 仅支持 approve / reject；reject 必须给出 comment；"
                + "targetNodeCode 必须先查 query_task_detail，且只能取自其 nextNodes。";
            items.Add(new AiToolFunction(
                AiToolDescriptors.Business(AiToolCatalog.CompleteTaskProposalToolName, completeDescription,
                    writesData: true),
                AIFunctionFactory.Create(
                    (Func<long?, string?, string?, string?, string?, CancellationToken, Task<string>>)
                        (async (taskId, businessId, action, comment, targetNodeCode, callCt) =>
                            context.TurnScope is null
                                ? string.Empty
                                : await service.CompleteTaskProposalJsonAsync(taskId, businessId, action, comment,
                                    targetNodeCode, context.TurnScope, callCt)),
                    AiToolCatalog.CompleteTaskProposalToolName, completeDescription)));
        }

        return Task.FromResult<IReadOnlyList<AiToolFunction>>(items
            .Where(item => AiToolSnapshotNames.IsSelected(context.Skills, item.Descriptor.Name))
            .ToList());
    }
}
