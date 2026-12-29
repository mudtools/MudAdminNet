using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Integration;

/// <summary>流程触发器分页（keyword 匹配编码/名称/事件名；sourceType/enabled/definitionId 精确）</summary>
public sealed record GetFlowTriggerPageQuery(
    PageQuery Page,
    string? Keyword,
    string? SourceType,
    int? Enabled,
    long? DefinitionId) : IQuery<PageResult<FlowTriggerVo>>;

/// <summary>流程触发器详情（密钥不回显）</summary>
public sealed record GetFlowTriggerQuery(long Id) : IQuery<FlowTriggerVo?>;

/// <summary>触发器执行记录分页（按触发器 id 必填过滤；status 精确）</summary>
public sealed record GetFlowTriggerRecordPageQuery(
    PageQuery Page,
    long TriggerId,
    string? Status) : IQuery<PageResult<FlowTriggerRecordVo>>;

/// <summary>流程连接器分页（keyword 匹配编码/名称/基础地址；enabled/credentialType 精确）</summary>
public sealed record GetFlowConnectorPageQuery(
    PageQuery Page,
    string? Keyword,
    int? Enabled,
    string? CredentialType) : IQuery<PageResult<FlowConnectorVo>>;

/// <summary>流程连接器详情（密钥不回显）</summary>
public sealed record GetFlowConnectorQuery(long Id) : IQuery<FlowConnectorVo?>;

/// <summary>启用中的连接器选项（设计器自动化动作按编码引用）</summary>
public sealed record GetFlowConnectorOptionsQuery() : IQuery<IReadOnlyList<FlowConnectorOptionVo>>;
