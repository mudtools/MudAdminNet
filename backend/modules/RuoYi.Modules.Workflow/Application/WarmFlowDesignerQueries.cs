using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.Application;

// 设计器后端（对应源 warm-flow-plugin-ui 的 WarmFlowController）：前端 iframe 走 /warm-flow/**，
// 响应体沿用 ApiResult 的 code/msg/data 形状（与宿主 R<T> 同构，wire 兼容）。

/// <summary>设计器配置（源 GET /warm-flow-ui/config）</summary>
public sealed record GetWarmFlowConfigQuery : IQuery<WarmFlowConfigVo>;

/// <summary>设计器读取流程定义（源 GET /warm-flow/query-def[/{id}]；id 为空返回新建草稿）</summary>
public sealed record GetWarmFlowDesignQuery(long? Id) : IQuery<DefJson>;

/// <summary>流程图（源 GET /warm-flow/query-flow-chart/{instanceId}：用实例快照 def_json 渲染）</summary>
public sealed record GetWarmFlowChartQuery(long InstanceId) : IQuery<DefJson>;

/// <summary>办理人页签（源 GET /warm-flow/handler-type）</summary>
public sealed record GetHandlerTypeQuery : IQuery<IReadOnlyList<string>>;

/// <summary>办理人列表（源 GET /warm-flow/handler-result）</summary>
public sealed record GetHandlerResultQuery(HandlerQueryBo Query) : IQuery<HandlerSelectVo>;

/// <summary>办理人名称回显（源 GET /warm-flow/handler-feedback）</summary>
public sealed record GetHandlerFeedbackQuery(string[] StorageIds) : IQuery<IReadOnlyList<HandlerFeedBackVo>>;

/// <summary>表达式下拉（源 GET /warm-flow/handler-dict）</summary>
public sealed record GetHandlerDictQuery : IQuery<IReadOnlyList<DictVo>>;

/// <summary>节点扩展属性（源 GET /warm-flow/node-ext）</summary>
public sealed record GetNodeExtQuery : IQuery<IReadOnlyList<NodeExtVo>>;

/// <summary>监听器下拉（源 GET /warm-flow/listener-list；本端未接入 Java 监听器体系，返回空）</summary>
public sealed record GetListenerListQuery : IQuery<IReadOnlyList<ListenerVo>>;

/// <summary>已发布表单列表（源 GET /warm-flow/published-form）</summary>
public sealed record GetPublishedFormQuery : IQuery<IReadOnlyList<FlowFormVo>>;

/// <summary>读取表单内容（源 GET /warm-flow/form-content/{id}）</summary>
public sealed record GetFormContentQuery(long Id) : IQuery<string?>;

/// <summary>按待办任务加载表单与数据（源 GET /warm-flow/execute/load/{taskId}）</summary>
public sealed record GetTaskFormQuery(long TaskId) : IQuery<FlowExecuteVo>;

/// <summary>按已办任务加载表单与数据（源 GET /warm-flow/execute/hisLoad/{hisTaskId}）</summary>
public sealed record GetHisTaskFormQuery(long HisTaskId) : IQuery<FlowExecuteVo>;
