using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Application.Ai;

/// <summary>
/// 额度试算（GET /ai/quota/effective?userId=&amp;modelKey=）：管理员指定用户，
/// 由目录补齐部门/角色后调用与对话链路同一个解析核心（含 explain 候选链路）。
/// </summary>
public sealed record GetAiQuotaEffectiveQuery(long UserId, string ModelKey) : IQuery<AiQuotaEffectiveVo>;
