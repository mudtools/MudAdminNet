using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Application.Ai;

/// <summary>额度配置分页（GET /ai/quota/page；支持目标类型 / 目标 ID / 关键字过滤）</summary>
public sealed record GetAiQuotaPageQuery(AiQuotaQueryFilter Query) : IQuery<PageResult<AiQuotaVo>>;

/// <summary>额度配置详情（GET /ai/quota/{id}）</summary>
public sealed record GetAiQuotaQuery(long Id) : IQuery<AiQuotaVo?>;

/// <summary>
/// 当前用户的生效额度与今日已用量（GET /ai/quota/my）：模型由调用方按当前会话绑定模型传入，
/// 部门取登录态快照。P2 业务端「我的额度」唯一入口。
/// </summary>
public sealed record GetMyAiQuotaQuery(long UserId, long? DeptId, string ModelKey) : IQuery<AiMyQuotaVo>;
