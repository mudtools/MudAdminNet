using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.Application.AI;

/// <summary>额度绑定分页（GET /ai/quota/page；支持主体 / 策略 / 模型 / 关键字过滤）</summary>
public sealed record GetAiQuotaPageQuery(AiQuotaQueryFilter Query) : IQuery<PageResult<AiQuotaAssignmentVo>>;

/// <summary>额度绑定详情（GET /ai/quota/{id}）</summary>
public sealed record GetAiQuotaQuery(long Id) : IQuery<AiQuotaAssignmentVo?>;

/// <summary>
/// 当前用户的生效额度与今日已用量（GET /ai/quota/my）：角色与部门取登录态快照，
/// 不查目录，保证与对话链路的解析结果完全一致。
/// </summary>
public sealed record GetMyAiQuotaQuery(
    long UserId,
    long? DeptId,
    IReadOnlyCollection<long>? RoleIds,
    string ModelKey) : IQuery<AiMyQuotaVo>;

/// <summary>
/// 额度试算（GET /ai/quota/effective?userId=&amp;modelKey=）：管理员指定用户，
/// 由目录补齐部门/角色后调用与对话链路同一个解析核心（含 explain 候选链路）。
/// </summary>
public sealed record GetAiQuotaEffectiveQuery(long UserId, string ModelKey) : IQuery<AiQuotaEffectiveVo>;
