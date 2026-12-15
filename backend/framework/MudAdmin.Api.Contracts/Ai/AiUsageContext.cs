namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 一次非对话模型调用的用量归属：<see cref="UserId"/> 为发起用户（无登录用户时为文档归属人或 0），
/// <see cref="Scene"/> 取 <see cref="AiUsageScenes"/>。为空表示该调用不参与用量统计（如连通性测试）。
/// </summary>
public sealed record AiUsageContext(long UserId, string Scene);
